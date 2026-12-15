using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace WikarIsland.Services.Habits;

/// <summary>
/// Привычки: раз в сутки в фоне находит устойчивые шаблоны в журнале и в подходящий момент предлагает их —
/// карточкой над глазами («Пятница, вечер. Запустить Valheim и Discord?») и, если можно, голосом дворецкого
/// с ответом без слова-активатора. Не чаще одной подсказки за интервал из настроек, не в тихие часы.
/// Отказ снижает вес привычки, три отказа подряд отключают её.
/// </summary>
public static class HabitSuggester
{
    private const string PatternsKey = "patterns";
    private const string StatesKey = "states";
    private const string AnalyzedKey = "analyzed";
    private const string ShownKey = "shown"; // какие привычки «время» уже предлагали сегодня в этой части суток
    private static readonly TimeSpan CardLife = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan VoiceAnswerWindow = TimeSpan.FromMinutes(3);

    private static readonly object Lock = new();
    private static Timer? _timer;
    private static int _busy;
    private static List<HabitPattern> _patterns = new();
    private static Dictionary<string, HabitState> _states = new();
    private static Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> _shown = new();
    private static DateTime _lastSuggestion = DateTime.MinValue;
    private static bool _loaded;

    private sealed record Active(HabitPattern Pattern, IReadOnlyList<string> Apps, IReadOnlyList<string> Names, DateTime At);
    private static Active? _active;
    private static (HabitPattern pattern, DateTime at)? _last; // последняя показанная — для «не предлагай мне это больше»

    /// <summary>Капсулка «спит» по просьбе («засыпай») — голосом не предлагаем до этого времени.</summary>
    public static DateTime AsleepUntil { get; set; } = DateTime.MinValue;

    public static event Action? Changed;

    public static HabitThresholds Thresholds => new(
        Math.Clamp(App.Settings.HabitMinRepeats, 2, 20),
        Math.Clamp(App.Settings.HabitMinConfidence, 0.3, 0.95));

    public static void Start()
    {
        _timer ??= new Timer(_ => Tick(), null, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(30));
    }

    private static void EnsureLoaded()
    {
        lock (Lock)
        {
            if (_loaded) return;
            _states = (ActivityLog.Get<List<HabitState>>(StatesKey) ?? new()).ToDictionary(s => s.Key);
            _patterns = Visible(ActivityLog.Get<List<HabitPattern>>(PatternsKey) ?? new());
            _shown = (ActivityLog.Get<List<string>>(ShownKey) ?? new()).ToHashSet();
            _names = ActivityLog.Displays();
            _loaded = true;
        }
    }

    // ---------- что найдено (для настроек и мозга) ----------

    public static IReadOnlyList<HabitPattern> Patterns
    {
        get
        {
            EnsureLoaded();
            lock (Lock) return _patterns.ToList();
        }
    }

    public static HabitState? StateOf(string key)
    {
        EnsureLoaded();
        lock (Lock) return _states.TryGetValue(key, out HabitState? s) ? s : null;
    }

    /// <summary>«valheim» → «Valheim».</summary>
    public static string Display(string app)
    {
        lock (Lock)
            if (_names.TryGetValue(app, out string? d) && d.Length > 0) return d;
        return app.Length > 0 ? char.ToUpper(app[0], CultureInfo.InvariantCulture) + app[1..] : app;
    }

    /// <summary>Описание привычки для списка в настройках.</summary>
    public static string Describe(HabitPattern p) => p.Type switch
    {
        "chain" => $"После {Display(p.After)} обычно {HabitPhrases.JoinApps(p.Apps.Select(Display).ToList())}",
        "voice" => $"{Capital(HabitAnalyzer.DayWhen(p.Day, p.Slot))} часто: «{p.Apps[0]}»",
        _ => $"{Capital(HabitAnalyzer.DayWhen(p.Day, p.Slot))}: {HabitPhrases.JoinApps(p.Apps.Select(Display).ToList())}",
    };

    private static string Capital(string s) => s.Length > 0 ? char.ToUpper(s[0], CultureInfo.GetCultureInfo("ru-RU")) + s[1..] : s;

    /// <summary>Удалить привычку из списка: больше не предлагается и не показывается (пока не пересчитается с нуля после очистки).</summary>
    public static void Forget(string key)
    {
        EnsureLoaded();
        lock (Lock)
        {
            HabitState s = State(key);
            s.Disabled = true;
            s.Hidden = true;
            _patterns.RemoveAll(p => p.Key == key);
            SaveStates();
        }
        Changed?.Invoke();
    }

    /// <summary>Снова разрешить отключённую привычку.</summary>
    public static void Enable(string key)
    {
        EnsureLoaded();
        lock (Lock)
        {
            HabitState s = State(key);
            s.Disabled = false;
            s.Hidden = false;
            s.RejectStreak = 0;
            s.Weight = 1.0;
            SaveStates();
        }
        Changed?.Invoke();
    }

    /// <summary>Полная очистка журнала и привычек.</summary>
    public static void ClearAll()
    {
        ActivityLog.Clear();
        lock (Lock)
        {
            _patterns = new();
            _states = new();
            _shown = new();
            _names = new(StringComparer.OrdinalIgnoreCase);
            _active = null;
            _last = null;
        }
        App.Pill?.Dispatcher.BeginInvoke(() => App.Pill.RemoveNotifications("wikar.habits"));
        Changed?.Invoke();
    }

    private static List<HabitPattern> Visible(IEnumerable<HabitPattern> found) =>
        found.Where(p => !(_states.TryGetValue(p.Key, out HabitState? s) && s.Hidden)).ToList();

    private static HabitState State(string key)
    {
        if (!_states.TryGetValue(key, out HabitState? s)) _states[key] = s = new HabitState { Key = key };
        return s;
    }

    private static void SaveStates() => ActivityLog.Set(StatesKey, _states.Values.ToList());

    // ---------- анализ раз в сутки ----------

    /// <summary>Пересчитать привычки сейчас (после смены порогов или по кнопке).</summary>
    public static void Analyze()
    {
        EnsureLoaded();
        ActivityLog.RollupOld();
        List<HabitPattern> found = HabitAnalyzer.Analyze(ActivityLog.Recent(), ActivityLog.Stats(), Thresholds);
        lock (Lock)
        {
            // удалённые пользователем не возвращаем
            _patterns = Visible(found);
            _names = ActivityLog.Displays();
        }
        ActivityLog.Set(PatternsKey, found);
        ActivityLog.Set(AnalyzedKey, DateTime.Now);
        App.LogVoice($"  привычки: найдено {found.Count} (время: {found.Count(p => p.Type == "time")}, цепочки: {found.Count(p => p.Type == "chain")}, голос: {found.Count(p => p.Type == "voice")})");
        Changed?.Invoke();
    }

    private static void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (!App.Started) return;
            EnsureLoaded();
            if (App.Settings.HabitsLog && ActivityLog.Get<DateTime>(AnalyzedKey) is var at && DateTime.Now - at > TimeSpan.FromHours(24))
                Analyze();
            ExpireActive();
            TrySuggest();
        }
        catch (Exception ex)
        {
            App.LogError(ex);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    // ---------- когда предлагать ----------

    /// <summary>Сейчас тихие часы (по умолчанию 23:00–08:00).</summary>
    public static bool QuietNow(DateTime now)
    {
        if (!TimeSpan.TryParse(App.Settings.HabitQuietFrom, CultureInfo.InvariantCulture, out TimeSpan from) ||
            !TimeSpan.TryParse(App.Settings.HabitQuietTo, CultureInfo.InvariantCulture, out TimeSpan to) || from == to) return false;
        TimeSpan t = now.TimeOfDay;
        return from < to ? t >= from && t < to : t >= from || t < to;
    }

    private static void TrySuggest()
    {
        AppSettings s = App.Settings;
        if (!s.HabitCards && !s.HabitVoice) return;
        DateTime now = DateTime.Now;
        if (QuietNow(now) || FocusService.Active || App.Game.Active || FocusService.FullscreenAppActive()) return;
        if (Initiative.IdleTime() > TimeSpan.FromMinutes(2)) return; // никого нет за компьютером
        lock (Lock)
            if (_active != null || now - _lastSuggestion < TimeSpan.FromMinutes(Math.Max(5, s.HabitIntervalMinutes))) return;

        (HabitPattern pattern, List<string> apps)? pick = PickNow(now);
        if (pick == null) return;
        Suggest(pick.Value.pattern, pick.Value.apps);
    }

    /// <summary>Что предложить сейчас: сперва цепочка от только что запущенной программы, потом привычка на это время.</summary>
    private static (HabitPattern, List<string>)? PickNow(DateTime now)
    {
        HabitThresholds th = Thresholds;
        var running = ActivityTracker.Running.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<HabitPattern> patterns;
        lock (Lock) patterns = _patterns.ToList();

        (string last, DateTime lastAt) = ActivityTracker.LastStart;
        if (last.Length > 0 && now - lastAt < TimeSpan.FromMinutes(3))
            foreach (HabitPattern p in patterns.Where(p => p.Type == "chain" && p.After.Equals(last, StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.Confidence))
            {
                string shownKey = $"{p.Key}|{lastAt:yyyyMMddHHmm}";
                if (!HabitAnalyzer.CanSuggest(p, StateOf(p.Key), th) || Shown(shownKey)) continue;
                List<string> apps = p.Apps.Where(a => !running.Contains(a)).ToList();
                if (apps.Count == 0) continue;
                MarkShown(shownKey);
                return (p, apps);
            }

        foreach (HabitPattern p in HabitAnalyzer.ForNow(patterns, now))
        {
            string shownKey = $"{p.Key}|{now:yyyyMMdd}";
            if (!HabitAnalyzer.CanSuggest(p, StateOf(p.Key), th) || Shown(shownKey)) continue;
            List<string> apps = p.Apps.Where(a => !running.Contains(a)).ToList();
            // всё уже открыто — и так всё по привычке, не мешаем
            if (apps.Count == 0) continue;
            MarkShown(shownKey);
            return (p, apps);
        }
        return null;
    }

    private static bool Shown(string key)
    {
        lock (Lock) return _shown.Contains(key);
    }

    private static void MarkShown(string key)
    {
        lock (Lock)
        {
            _shown.Add(key);
            // храним только сегодняшние отметки
            string today = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            _shown.RemoveWhere(k => !k.Contains("|" + today, StringComparison.Ordinal));
            ActivityLog.Set(ShownKey, _shown.ToList());
        }
    }

    private static void Suggest(HabitPattern p, List<string> apps)
    {
        List<string> names = apps.Select(Display).ToList();
        (string title, string question) = HabitPhrases.Card(p with { After = Display(p.After) }, names);
        lock (Lock)
        {
            _active = new Active(p, apps, names, DateTime.Now);
            _last = (p, DateTime.Now);
            _lastSuggestion = DateTime.Now;
            State(p.Key).LastShown = DateTime.Now;
            SaveStates();
        }
        App.LogVoice($"  привычки: предлагаю «{title}. {question}» ({p.Key})");
        App.Pill.Dispatcher.BeginInvoke(() =>
        {
            if (App.Settings.HabitCards)
                App.Pill.ShowNotification(new NotificationItem
                {
                    AppId = "wikar.habits",
                    AppName = "Привычки",
                    Title = title,
                    Body = question + " Нажмите, чтобы запустить",
                    Time = DateTime.Now,
                    Seconds = (int)CardLife.TotalSeconds,
                    Click = () => Answer(new HabitAnswer(HabitAnswerKind.Accept, apps)),
                    Dismissed = () => Answer(new HabitAnswer(HabitAnswerKind.Decline, Array.Empty<string>())),
                });
            if (App.Settings.HabitVoice && CanSpeak())
                App.Voice.AskOpen(HabitPhrases.Spoken(p with { After = Display(p.After) }, names));
        });
    }

    /// <summary>
    /// Можно говорить: помощник ждёт слово-активатор и молчит, микрофон включён, не игра и не полный экран,
    /// не звонок в Discord, не «Не беспокоить», помощник не уснул по просьбе.
    /// </summary>
    private static bool CanSpeak() =>
        App.Voice.State == VoiceState.Waiting && !App.Speech.IsSpeaking && !App.Settings.MicMuted
        && !App.Game.Active && !FocusService.FullscreenAppActive() && !FocusService.Active
        && DateTime.Now >= AsleepUntil && !DiscordCall();

    /// <summary>
    /// Звонок в Discord: Discord сейчас занимает микрофон. Windows отмечает это в реестре (Параметры → Конфиденциальность → Микрофон):
    /// у программы, которая пишет звук прямо сейчас, LastUsedTimeStop = 0.
    /// </summary>
    public static bool DiscordCall()
    {
        try
        {
            using RegistryKey? root = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\NonPackaged");
            if (root == null) return false;
            foreach (string name in root.GetSubKeyNames())
            {
                if (!name.Contains("discord", StringComparison.OrdinalIgnoreCase)) continue;
                using RegistryKey? k = root.OpenSubKey(name);
                if (k?.GetValue("LastUsedTimeStart") is long start && start > 0 && k.GetValue("LastUsedTimeStop") is long stop && stop == 0)
                    return true;
            }
        }
        catch
        {
            // нет доступа к реестру — считаем, что звонка нет
        }
        return false;
    }

    private static void ExpireActive()
    {
        lock (Lock)
            if (_active != null && DateTime.Now - _active.At > CardLife) _active = null; // без ответа — не отказ, просто прошло
    }

    // ---------- ответы ----------

    /// <summary>Есть активная подсказка (карточка над глазами).</summary>
    public static bool HasActive
    {
        get
        {
            lock (Lock) return _active != null && DateTime.Now - _active.At <= CardLife;
        }
    }

    /// <summary>Фраза пользователя — ответ на активную подсказку? Тогда выполнить и вернуть, что сказать. Иначе null.</summary>
    public static string? TryAnswer(string text)
    {
        // голосом отвечают сразу; позже «да» или «нет» скорее про другое — тогда только клик по карточке или «не предлагай больше»
        Active? a;
        lock (Lock) a = _active != null && DateTime.Now - _active.At <= CardLife ? _active : null;
        if (a == null) return null;
        bool fresh = DateTime.Now - a.At <= VoiceAnswerWindow;
        if (!fresh && !HabitPhrases.IsStopSuggesting(text)) return null;
        HabitAnswer? answer = HabitPhrases.ParseAnswer(text, a.Names);
        if (answer == null) return null;
        // названия из ответа (отображаемые) → имена процессов
        if (answer.Kind is HabitAnswerKind.Accept or HabitAnswerKind.Partial)
            answer = answer with { Apps = answer.Apps.Select(n => a.Apps[Math.Max(0, IndexOf(a.Names, n))]).ToList() };
        return Answer(answer);
    }

    private static int IndexOf(IReadOnlyList<string> list, string item)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].Equals(item, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>Применить ответ: запуск, отказ (вес ниже) или «не предлагай больше».</summary>
    private static string Answer(HabitAnswer answer)
    {
        Active? a;
        lock (Lock)
        {
            a = _active;
            _active = null;
        }
        if (a == null) return "";
        App.Pill.Dispatcher.BeginInvoke(() => App.Pill.RemoveNotifications("wikar.habits"));
        string reply;
        lock (Lock)
        {
            HabitState s = State(a.Pattern.Key);
            switch (answer.Kind)
            {
                case HabitAnswerKind.Accept:
                case HabitAnswerKind.Partial:
                    s.Accept();
                    break;
                case HabitAnswerKind.Disable:
                    s.Disabled = true;
                    break;
                default:
                    s.Reject();
                    break;
            }
            SaveStates();
        }
        switch (answer.Kind)
        {
            case HabitAnswerKind.Accept:
            case HabitAnswerKind.Partial:
                reply = Launch(answer.Apps.Count > 0 ? answer.Apps : a.Apps);
                break;
            case HabitAnswerKind.Disable:
                reply = "Хорошо, больше не предлагаю, сэр.";
                break;
            default:
                reply = StateOf(a.Pattern.Key)?.Disabled == true ? "Понял, больше не предлагаю, сэр." : "Хорошо, сэр.";
                break;
        }
        App.LogVoice($"  привычки: ответ {answer.Kind} на {a.Pattern.Key}");
        Changed?.Invoke();
        return reply;
    }

    /// <summary>Запустить программы через тот же поиск, что и голосовое «запусти …».</summary>
    private static string Launch(IReadOnlyList<string> apps)
    {
        var done = new List<string>();
        var missing = new List<string>();
        foreach (string app in apps)
        {
            string name = Display(app);
            AppEntry? e = AppIndex.FindConfident(name) ?? AppIndex.FindConfident(app);
            if (e == null)
            {
                missing.Add(name);
                continue;
            }
            try
            {
                App.Pill.Dispatcher.Invoke(e.Launch);
                done.Add(name);
            }
            catch (Exception ex)
            {
                App.LogError(ex);
                missing.Add(name);
            }
        }
        if (done.Count == 0) return $"Не нашёл, как запустить {HabitPhrases.JoinApps(missing)}, сэр.";
        string r = $"Запускаю {HabitPhrases.JoinApps(done)}, сэр.";
        return missing.Count > 0 ? r + $" {HabitPhrases.JoinApps(missing)} не нашёл." : r;
    }

    // ---------- голосом в любой момент ----------

    /// <summary>«Что я обычно делаю в это время?»</summary>
    public static string Usual()
    {
        EnsureLoaded();
        List<HabitPattern> patterns;
        lock (Lock) patterns = _patterns.ToList();
        DateTime now = DateTime.Now;
        List<HabitPattern> time = HabitAnalyzer.ForNow(patterns, now);
        List<HabitPattern> voice = HabitAnalyzer.ForNow(patterns, now, "voice");
        return HabitPhrases.Usual(time, voice, Display);
    }

    /// <summary>«Не предлагай мне это больше»: отключить активную или последнюю (за час) подсказку.</summary>
    public static string StopLast()
    {
        if (HasActive) return Answer(new HabitAnswer(HabitAnswerKind.Disable, Array.Empty<string>()));
        HabitPattern? p;
        lock (Lock) p = _last is { } l && DateTime.Now - l.at < TimeSpan.FromHours(1) ? l.pattern : null;
        if (p == null) return "Я пока ничего не предлагал, сэр.";
        lock (Lock)
        {
            State(p.Key).Disabled = true;
            SaveStates();
        }
        Changed?.Invoke();
        return "Хорошо, больше не предлагаю, сэр.";
    }

    // ---------- для Launchpad и мозга ----------

    /// <summary>Что вы скорее всего откроете сейчас (имена процессов, без уже открытых): привычки на это время и цепочка от последней запущенной.</summary>
    public static List<string> LikelyNow(int max = 6)
    {
        if (!App.Settings.HabitsLog) return new List<string>();
        EnsureLoaded();
        DateTime now = DateTime.Now;
        var running = ActivityTracker.Running.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<HabitPattern> patterns;
        lock (Lock) patterns = _patterns.ToList();
        var result = new List<string>();
        (string last, DateTime at) = ActivityTracker.LastStart;
        if (last.Length > 0 && now - at < TimeSpan.FromMinutes(10))
            result.AddRange(patterns.Where(p => p.Type == "chain" && p.After.Equals(last, StringComparison.OrdinalIgnoreCase) && StateOf(p.Key)?.Disabled != true)
                .OrderByDescending(p => p.Confidence).SelectMany(p => p.Apps));
        result.AddRange(HabitAnalyzer.ForNow(patterns, now).Where(p => StateOf(p.Key)?.Disabled != true).SelectMany(p => p.Apps));
        return result.Where(a => !running.Contains(a)).Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();
    }

    /// <summary>Привычки на это время: программы и голосовые команды (для сводки мозгу).</summary>
    public static (List<string> apps, List<string> voice) UsualNow()
    {
        EnsureLoaded();
        List<HabitPattern> patterns;
        lock (Lock) patterns = _patterns.ToList();
        DateTime now = DateTime.Now;
        return (HabitAnalyzer.ForNow(patterns, now).SelectMany(p => p.Apps).Select(Display).Distinct().ToList(),
            HabitAnalyzer.ForNow(patterns, now, "voice").Select(p => p.Apps[0]).ToList());
    }
}
