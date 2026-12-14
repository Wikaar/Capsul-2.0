using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using WikarIsland.Services.Habits;

namespace WikarIsland.Services.Learning;

/// <summary>
/// Обучение в общении поверх долгой памяти:
/// поправки («нет, я имел в виду…», «делай по-другому») — правила в «Память/Правила.md», мозг получает подходящие к команде;
/// «не понял» → переформулировка сработала — своя команда «мои слова → действие» (с пометкой «выучено»);
/// «короче» / «подробнее» — стиль ответов; короткая сводка контекста (что открыто, что обычно в это время).
/// Разбор поправок — через Groq, как разбор долгой памяти. Всё хранится только на этом компьютере.
/// </summary>
public static class LearningService
{
    private const int MaxRules = 200;
    private static readonly object Lock = new();
    private static (string text, string reply, DateTime at)? _last;
    private static int _depth;
    private static int _working;
    private static readonly Queue<Func<Task>> _jobs = new();

    private static string RulesFile => Path.Combine(LongMemory.Folder, "Правила.md");

    private const string RulesHeader =
        "# Правила Капсулки\n\nКапсулка выучила это из ваших поправок. Одна строка «- …» — одно правило; правьте и удаляйте как угодно.\n\n";

    public static bool Enabled => App.Settings.LearningEnabled;

    public static event Action? Changed;

    /// <summary>Что сейчас сказал пользователь — для выбора подходящих правил в подсказке мозгу.</summary>
    public static string CurrentUtterance { get; set; } = "";

    // ---------- наблюдение за командами ----------

    /// <summary>Начало обработки команды (вложенные команды — фразы своих команд — не наблюдаем).</summary>
    public static bool Enter() => Interlocked.Increment(ref _depth) == 1;

    public static void Exit() => Interlocked.Decrement(ref _depth);

    /// <summary>Команда выполнена: стиль, поправка, переформулировка.</summary>
    public static void Observe(string spoken, string reply)
    {
        if (!Enabled) return;
        spoken = spoken.Trim();
        if (spoken.Length == 0) return;
        try
        {
            int vote = LearningRules.StyleVote(spoken);
            if (vote != 0)
            {
                App.Settings.LearningStyle = LearningRules.AddVote(App.Settings.LearningStyle, vote);
                App.Settings.Save();
                App.LogVoice($"  обучение: стиль ответов {App.Settings.LearningStyle:+0;-0;0}");
                Changed?.Invoke();
            }

            (string text, string reply, DateTime at)? last;
            lock (Lock)
            {
                last = _last;
                _last = (spoken, reply, DateTime.Now);
            }
            if (last is not { } l || LongMemory.IsSecret(spoken) || LongMemory.IsSecret(l.text)) return;
            TimeSpan gap = DateTime.Now - l.at;

            if (LearningRules.IsCorrection(spoken) && gap < TimeSpan.FromMinutes(2))
                Queue(() => CorrectionAsync(l.text, l.reply, spoken));
            else if (App.Settings.LearningPhrases && LearningRules.IsRephraseCandidate(l.text, l.reply, spoken, reply, gap))
                Queue(() => RephraseAsync(l.text, spoken));
        }
        catch (Exception ex)
        {
            App.LogError(ex);
        }
    }

    private static void Queue(Func<Task> job)
    {
        lock (Lock)
        {
            if (_jobs.Count > 10) return;
            _jobs.Enqueue(job);
        }
        if (Interlocked.Exchange(ref _working, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    Func<Task>? next;
                    lock (Lock) next = _jobs.Count > 0 ? _jobs.Dequeue() : null;
                    if (next == null) break;
                    try { await next(); }
                    catch (Exception ex) { App.LogError(ex); }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _working, 0);
            }
        });
    }

    // ---------- поправки → правила ----------

    private static async Task CorrectionAsync(string command, string reply, string correction)
    {
        string? content = await LongMemory.AskGroqAsync(
            "Ты помогаешь голосовому помощнику Капсулке учиться на поправках пользователя. Тебе дают команду пользователя, " +
            "ответ помощника и поправку. Сформулируй ОДНО устойчивое правило на будущее: when — короткая фраза-команда, к которой оно относится " +
            "(2–5 слов, как говорит пользователь, например «включи музыку»), do — что делать иначе, повелительно и коротко " +
            "(«включай Яндекс Музыку, а не Spotify»). Если поправка разовая (уточнение одного случая, а не привычка), верни rule=null. " +
            "phrase — если поправка просто говорит, какую ДРУГУЮ команду надо было выполнить на эти же слова, — эта команда целиком, как её сказать " +
            "помощнику («включи музыку на яндексе»); иначе пустая строка. Никогда не включай пароли, ключи, номера карт. " +
            "Ответь ТОЛЬКО JSON: {\"rule\":{\"when\":\"…\",\"do\":\"…\",\"phrase\":\"…\"}} или {\"rule\":null}.",
            $"Команда: {command}\nОтвет помощника: {Short(reply)}\nПоправка: {correction}");
        if (content == null)
        {
            App.LogVoice("  обучение: Groq недоступен — поправку не разобрал");
            return;
        }
        JsonNode? rule = ParseJson(content)?["rule"];
        string when = Clean(rule?["when"]?.ToString() ?? "");
        string what = Clean(rule?["do"]?.ToString() ?? "");
        string phrase = Clean(rule?["phrase"]?.ToString() ?? "");
        if (what.Length < 3 || LongMemory.IsSecret(when + " " + what)) return;
        var learned = new LearnedRule(when, what);
        if (AddRule(learned)) App.LogVoice($"  обучение: правило «{learned.Line}»");
        if (App.Settings.LearningPhrases && phrase.Length > 2 && when.Length > 2 && !LongMemory.IsSecret(phrase)
            && CommandMatcher.Normalize(phrase) != CommandMatcher.Normalize(command))
            AddLearnedCommand(command, phrase);
    }

    // ---------- «не понял» → переформулировка → своя команда ----------

    private static async Task RephraseAsync(string failed, string worked)
    {
        string? content = await LongMemory.AskGroqAsync(
            "Пользователь голосового помощника сказал команду A, помощник её не понял, и пользователь сразу сказал команду B, которая сработала. " +
            "Реши, означает ли A то же самое, что B (B — переформулировка A, а не новая просьба). Распознавание речи может искажать слова. " +
            "Ответь ТОЛЬКО JSON: {\"same\":true} или {\"same\":false}.",
            $"A: {failed}\nB: {worked}", maxTokens: 60);
        if (content == null) return;
        if (ParseJson(content)?["same"]?.ToString().Equals("true", StringComparison.OrdinalIgnoreCase) != true)
        {
            App.LogVoice($"  обучение: «{failed}» и «{worked}» — разные просьбы");
            return;
        }
        AddLearnedCommand(failed, worked);
    }

    /// <summary>Своя команда «мои слова → действие»: фраза A выполняет B, как будто её сказали.</summary>
    private static void AddLearnedCommand(string words, string action)
    {
        string phrase = CommandMatcher.Normalize(words);
        if (phrase.Length < 3 || phrase.Contains('*')) return;
        if (CommandMatcher.Find(CustomCommands.Commands, phrase) != null) return; // уже есть своя команда на эти слова
        CustomCommands.Upsert(new UserCommand
        {
            Name = $"Выучено: «{Short(words, 40)}»",
            Phrases = new List<string> { phrase },
            Action = "phrase",
            Value = action.Trim(),
            Learned = true,
        });
        App.LogVoice($"  обучение: «{phrase}» → «{action}» (своя команда)");
        Changed?.Invoke();
    }

    public static IReadOnlyList<UserCommand> LearnedCommands => CustomCommands.Commands.Where(c => c.Learned).ToList();

    // ---------- файл правил ----------

    public static List<LearnedRule> Rules()
    {
        lock (Lock)
        {
            try
            {
                if (!File.Exists(RulesFile)) return new List<LearnedRule>();
                return File.ReadAllLines(RulesFile)
                    .Where(l => l.TrimStart().StartsWith("- ", StringComparison.Ordinal) || l.TrimStart().StartsWith("* ", StringComparison.Ordinal))
                    .Select(LearningRules.ParseLine)
                    .Where(r => r != null)
                    .Select(r => r!)
                    .ToList();
            }
            catch (Exception ex)
            {
                App.LogError(ex);
                return new List<LearnedRule>();
            }
        }
    }

    /// <summary>Добавить правило (похожее уже есть — заменить на новое).</summary>
    public static bool AddRule(LearnedRule rule)
    {
        lock (Lock)
        {
            List<LearnedRule> rules = Rules();
            rules.RemoveAll(r => LearningRules.SameRule(r, rule) || (r.When.Length > 0 && r.When.Equals(rule.When, StringComparison.OrdinalIgnoreCase)));
            rules.Add(rule);
            while (rules.Count > MaxRules) rules.RemoveAt(0);
            WriteRules(rules);
        }
        Changed?.Invoke();
        return true;
    }

    public static void RemoveRule(LearnedRule rule)
    {
        lock (Lock)
        {
            List<LearnedRule> rules = Rules();
            if (rules.RemoveAll(r => r == rule) == 0) return;
            WriteRules(rules);
        }
        Changed?.Invoke();
    }

    private static void WriteRules(List<LearnedRule> rules)
    {
        Directory.CreateDirectory(LongMemory.Folder);
        var sb = new StringBuilder(RulesHeader);
        foreach (LearnedRule r in rules) sb.Append("- ").Append(r.Line).Append('\n');
        File.WriteAllText(RulesFile, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>Полная очистка выученного: правила, выученные команды, стиль ответов.</summary>
    public static void ClearAll()
    {
        lock (Lock)
        {
            try { if (File.Exists(RulesFile)) File.Delete(RulesFile); }
            catch (Exception ex) { App.LogError(ex); }
            _last = null;
        }
        foreach (UserCommand c in LearnedCommands) CustomCommands.Remove(c.Id);
        App.Settings.LearningStyle = 0;
        App.Settings.Save();
        Changed?.Invoke();
    }

    // ---------- для мозга ----------

    /// <summary>Кусок подсказки мозгу: стиль, подходящие правила, короткая сводка контекста. Пусто, если нечего сказать.</summary>
    public static string PromptBlock()
    {
        if (!Enabled) return "";
        try
        {
            var sb = new StringBuilder();
            sb.Append(LearningRules.StyleRule(App.Settings.LearningStyle));
            List<LearnedRule> rules = LearningRules.Relevant(Rules(), CurrentUtterance, max: 5);
            if (rules.Count > 0)
            {
                string list = string.Join("; ", rules.Select(r => r.Line.TrimEnd('.')));
                if (list.Length > 600) list = list[..600];
                sb.Append($"Правила, которым пользователь тебя научил (важнее общих указаний): {list}. ");
            }
            if (App.Settings.LearningContext) sb.Append(ContextLine()).Append(' ');
            return sb.ToString().Trim();
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            return "";
        }
    }

    /// <summary>«Сейчас открыто: Chrome, Discord. Обычно в это время пользователь запускает: Valheim.»</summary>
    public static string ContextLine()
    {
        List<string> open = ActivityTracker.Running.Select(HabitSuggester.Display).Distinct().ToList();
        // активная программа — первой
        string focused = ActivityTracker.Focused;
        if (focused.Length > 0)
        {
            string f = HabitSuggester.Display(focused);
            open.Remove(f);
            open.Insert(0, f);
        }
        (List<string> apps, List<string> voice) = App.Settings.HabitsLog ? HabitSuggester.UsualNow() : (new List<string>(), new List<string>());
        return LearningRules.ContextLine(open, apps.Where(a => !open.Contains(a)).ToList(), voice);
    }

    // ---------- мелочи ----------

    private static JsonNode? ParseJson(string content)
    {
        Match m = Regex.Match(content, @"\{[\s\S]*\}");
        if (!m.Success) return null;
        try
        {
            return JsonNode.Parse(m.Value);
        }
        catch
        {
            return null;
        }
    }

    private static string Clean(string s) => Regex.Replace(s.Trim(), @"\s+", " ").Trim(' ', '.', '«', '»', '"');

    private static string Short(string s, int max = 200) => s.Length > max ? s[..max] + "…" : s;
}
