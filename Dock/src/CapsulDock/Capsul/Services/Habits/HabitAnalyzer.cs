using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WikarIsland.Services.Habits;

/// <summary>
/// Запись журнала активности. Только имя программы (или короткая голосовая команда) и время — без заголовков окон,
/// их содержимого и буфера обмена.
/// </summary>
/// <param name="Kind">start — программа запущена, close — закрыта, focus — окно было активно дольше 2 минут,
/// dock / launchpad — запуск из дока или Launchpad, voice — голосовая команда, music — включили музыку.</param>
/// <param name="Prev">Программа, которая была активна или запущена перед этой (в пределах 10 минут), или пусто.</param>
public sealed record ActivityEvent(DateTime Time, string Kind, string App, double Seconds = 0, string Prev = "");

/// <summary>
/// Свёрнутая статистика старых записей (старше 90 дней): по дню недели, части суток, виду записи, программе и предыдущей программе.
/// Kind "__day__" с пустой программой — сколько дней в этой ячейке вообще была активность.
/// </summary>
public sealed record StatRow(int Dow, int Slot, string Kind, string App, string Prev, int Days, int Count, double Seconds);

/// <summary>Найденная привычка.</summary>
/// <param name="Key">Постоянный ключ: по нему хранятся отказы и вес.</param>
/// <param name="Type">time — «в это время запускаете …», chain — «после A обычно B», voice — частая голосовая команда.</param>
/// <param name="Day">Для time и voice: 1..7 (пн..вс), 8 — будни, 9 — выходные, 0 — каждый день.</param>
/// <param name="Apps">Что запустить (для voice — сама команда).</param>
/// <param name="After">Для chain — программа A.</param>
public sealed record HabitPattern(string Key, string Type, int Day, int Slot, string After, IReadOnlyList<string> Apps,
    double Confidence, int Support);

/// <summary>Пороги из настроек: минимум повторов и уверенность.</summary>
public sealed record HabitThresholds(int MinRepeats = 3, double MinConfidence = 0.6, int ChainMinutes = 10);

/// <summary>Отказы и согласия по одной привычке.</summary>
public sealed class HabitState
{
    public string Key { get; set; } = "";
    public double Weight { get; set; } = 1.0;
    public int RejectStreak { get; set; }
    public int Accepted { get; set; }
    public int Rejected { get; set; }
    public bool Disabled { get; set; }
    /// <summary>Удалена из списка в настройках: не предлагается и не показывается.</summary>
    public bool Hidden { get; set; }
    public DateTime LastShown { get; set; }

    /// <summary>Отказ снижает вес; три отказа подряд отключают привычку.</summary>
    public void Reject()
    {
        Rejected++;
        RejectStreak++;
        Weight = Math.Max(0.1, Math.Round(Weight - HabitAnalyzer.RejectPenalty, 3));
        if (RejectStreak >= HabitAnalyzer.RejectsToDisable) Disabled = true;
    }

    public void Accept()
    {
        Accepted++;
        RejectStreak = 0;
        Weight = Math.Min(1.0, Math.Round(Weight + HabitAnalyzer.AcceptBonus, 3));
    }
}

/// <summary>
/// Поиск устойчивых привычек в журнале — без ИИ, чистая логика (покрыта тестами).
/// Время суток делится на части: ночь (0–5), утро (5–12), день (12–17), вечер (17–23), поздний вечер (23–24 считается ночью).
/// </summary>
public static class HabitAnalyzer
{
    public const double RejectPenalty = 0.25;
    public const double AcceptBonus = 0.1;
    public const int RejectsToDisable = 3;
    public const int Weekdays = 8, Weekend = 9, EveryDay = 0;

    /// <summary>Виды записей, которые считаются запуском программы.</summary>
    public static bool IsLaunch(string kind) => kind == "start";

    /// <summary>0 — ночь, 1 — утро, 2 — день, 3 — вечер.</summary>
    public static int Slot(DateTime t) => t.Hour switch
    {
        >= 5 and < 12 => 1,
        >= 12 and < 17 => 2,
        >= 17 and < 23 => 3,
        _ => 0,
    };

    /// <summary>1 = понедельник … 7 = воскресенье.</summary>
    public static int Dow(DateTime t) => t.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)t.DayOfWeek;

    public static bool DayMatches(int day, int dow) =>
        day == EveryDay || day == dow || (day == Weekdays && dow <= 5) || (day == Weekend && dow >= 6);

    public static string SlotName(int slot) => slot switch { 1 => "утро", 2 => "день", 3 => "вечер", _ => "ночь" };

    /// <summary>«утром», «днём», «вечером», «ночью».</summary>
    public static string SlotWhen(int slot) => slot switch { 1 => "утром", 2 => "днём", 3 => "вечером", _ => "ночью" };

    private static readonly string[] DayNames = { "", "понедельник", "вторник", "среда", "четверг", "пятница", "суббота", "воскресенье" };
    private static readonly string[] DayOn = { "", "в понедельник", "во вторник", "в среду", "в четверг", "в пятницу", "в субботу", "в воскресенье" };

    /// <summary>«Пятница, вечер» / «Будни, утро» / «Вечер».</summary>
    public static string DayTitle(int day, int slot)
    {
        string s = SlotName(slot);
        string d = day switch
        {
            >= 1 and <= 7 => DayNames[day],
            Weekdays => "будни",
            Weekend => "выходные",
            _ => "",
        };
        string title = d.Length > 0 ? $"{d}, {s}" : s;
        return char.ToUpper(title[0], CultureInfo.InvariantCulture) + title[1..];
    }

    /// <summary>«в пятницу вечером», «по будням утром», «вечером».</summary>
    public static string DayWhen(int day, int slot)
    {
        string d = day switch
        {
            >= 1 and <= 7 => DayOn[day] + " ",
            Weekdays => "по будням ",
            Weekend => "по выходным ",
            _ => "",
        };
        return d + SlotWhen(slot);
    }

    private static string Norm(string app) => app.Trim().ToLowerInvariant();

    /// <summary>
    /// Свернуть записи в статистику. Дни (Days) считаются по датам, поэтому сворачивать надо целыми днями —
    /// тогда строки разных порций просто складываются (<see cref="Merge"/>).
    /// </summary>
    public static List<StatRow> Rollup(IEnumerable<ActivityEvent> events)
    {
        var list = events.ToList();
        var rows = new List<StatRow>();
        // сколько дат в каждой ячейке (день недели, часть суток) вообще было активности
        foreach (var g in list.GroupBy(e => (Dow(e.Time), Slot(e.Time))))
            rows.Add(new StatRow(g.Key.Item1, g.Key.Item2, "__day__", "", "", g.Select(e => e.Time.Date).Distinct().Count(), g.Count(), 0));
        foreach (var g in list.GroupBy(e => (Dow(e.Time), Slot(e.Time), e.Kind, Norm(e.App), Norm(e.Prev))))
            rows.Add(new StatRow(g.Key.Item1, g.Key.Item2, g.Key.Kind, g.Key.Item4, g.Key.Item5,
                g.Select(e => e.Time.Date).Distinct().Count(), g.Count(), g.Sum(e => e.Seconds)));
        // по запускам и голосовым командам — ещё и без учёта предыдущей программы: в скольких разных датах это было
        foreach (var g in list.Where(e => e.Kind is "start" or "voice").GroupBy(e => (Dow(e.Time), Slot(e.Time), e.Kind, Norm(e.App))))
            rows.Add(new StatRow(g.Key.Item1, g.Key.Item2, "#" + g.Key.Kind, g.Key.Item4, "",
                g.Select(e => e.Time.Date).Distinct().Count(), g.Count(), g.Sum(e => e.Seconds)));
        return rows;
    }

    /// <summary>Сложить две порции статистики.</summary>
    public static List<StatRow> Merge(IEnumerable<StatRow> a, IEnumerable<StatRow> b) =>
        a.Concat(b)
            .GroupBy(r => (r.Dow, r.Slot, r.Kind, r.App, r.Prev))
            .Select(g => new StatRow(g.Key.Dow, g.Key.Slot, g.Key.Kind, g.Key.App, g.Key.Prev,
                g.Sum(r => r.Days), g.Sum(r => r.Count), g.Sum(r => r.Seconds)))
            .ToList();

    /// <summary>
    /// Найти устойчивые привычки в свежем журнале и свёрнутой статистике.
    /// Привычка «время» — программа запускалась в эту ячейку (день, часть суток) не меньше MinRepeats разных дней,
    /// и доля таких дней среди всех дней с активностью в этой ячейке не меньше MinConfidence.
    /// Сначала смотрим конкретный день недели, потом будни/выходные, потом «каждый день» — программа попадает
    /// в самую узкую подходящую привычку.
    /// </summary>
    public static List<HabitPattern> Analyze(IEnumerable<ActivityEvent> events, IEnumerable<StatRow> stats, HabitThresholds th)
    {
        List<StatRow> all = Merge(Rollup(events), stats);
        var result = new List<HabitPattern>();
        result.AddRange(TimePatterns(all, th, "start", "time"));
        result.AddRange(ChainPatterns(all, th));
        result.AddRange(TimePatterns(all, th, "voice", "voice"));
        return result;
    }

    private static IEnumerable<HabitPattern> TimePatterns(List<StatRow> all, HabitThresholds th, string kind, string type)
    {
        var days = all.Where(r => r.Kind == "__day__").ToList();
        // дни с запуском программы (строки «#start» / «#voice» — без учёта предыдущей программы)
        var launches = all.Where(r => r.Kind == "#" + kind && r.App.Length > 0).ToList();
        var taken = new HashSet<(int slot, string app, int day)>(); // программа уже в более узкой привычке
        var result = new List<HabitPattern>();

        var levels = new List<(int day, int[] dows)>();
        for (int d = 1; d <= 7; d++) levels.Add((d, new[] { d }));
        levels.Add((Weekdays, new[] { 1, 2, 3, 4, 5 }));
        levels.Add((Weekend, new[] { 6, 7 }));
        levels.Add((EveryDay, new[] { 1, 2, 3, 4, 5, 6, 7 }));

        foreach ((int day, int[] dows) in levels)
            for (int slot = 0; slot <= 3; slot++)
            {
                int observed = days.Where(r => r.Slot == slot && dows.Contains(r.Dow)).Sum(r => r.Days);
                if (observed < th.MinRepeats) continue;
                var apps = new List<(string app, double conf, int support)>();
                foreach (var g in launches.Where(r => r.Slot == slot && dows.Contains(r.Dow)).GroupBy(r => r.App))
                {
                    int support = Math.Min(observed, g.Sum(r => r.Days));
                    double conf = (double)support / observed;
                    if (support < th.MinRepeats || conf < th.MinConfidence) continue;
                    if (IsTaken(taken, slot, g.Key, day)) continue;
                    apps.Add((g.Key, conf, support));
                }
                if (apps.Count == 0) continue;
                apps = apps.OrderByDescending(a => a.conf).ThenBy(a => a.app, StringComparer.Ordinal).Take(3).ToList();
                foreach (var a in apps) taken.Add((slot, a.app, day));
                if (type == "voice")
                {
                    foreach (var a in apps)
                        result.Add(new HabitPattern($"voice|{day}|{slot}|{a.app}", "voice", day, slot, "", new[] { a.app }, Math.Round(a.conf, 3), a.support));
                }
                else
                {
                    var names = apps.Select(a => a.app).ToList();
                    result.Add(new HabitPattern($"time|{day}|{slot}", "time", day, slot, "", names,
                        Math.Round(apps.Min(a => a.conf), 3), apps.Min(a => a.support)));
                }
            }
        return result;
    }

    /// <summary>Программа уже есть в привычке на конкретный день, а мы смотрим на группу дней, которая его включает.</summary>
    private static bool IsTaken(HashSet<(int slot, string app, int day)> taken, int slot, string app, int day)
    {
        foreach ((int s, string a, int d) in taken)
        {
            if (s != slot || a != app) continue;
            if (d == day) return true;
            // уже нашли на конкретный день или группу — шире не повторяем
            if (day == EveryDay) return true;
            if (day == Weekdays && d is >= 1 and <= 5) return true;
            if (day == Weekend && d is 6 or 7) return true;
        }
        return false;
    }

    /// <summary>
    /// «После A обычно запускается B»: B запускалась сразу после A (A было активно или запущено не раньше чем за ChainMinutes)
    /// не меньше MinRepeats раз, и это не меньше MinConfidence от всех запусков A.
    /// </summary>
    private static IEnumerable<HabitPattern> ChainPatterns(List<StatRow> all, HabitThresholds th)
    {
        var launches = all.Where(r => r.Kind == "start" && r.App.Length > 0).ToList();
        var totals = launches.GroupBy(r => r.App).ToDictionary(g => g.Key, g => g.Sum(r => r.Count));
        foreach (var g in launches.Where(r => r.Prev.Length > 0 && r.Prev != r.App).GroupBy(r => (r.Prev, r.App)))
        {
            int pairs = g.Sum(r => r.Count);
            int aTotal = totals.TryGetValue(g.Key.Prev, out int t) ? t : 0;
            // A само по себе могло ни разу не «запуститься» в журнале (было открыто до старта Дока) — тогда делим на число пар
            int baseCount = Math.Max(aTotal, pairs);
            double conf = (double)pairs / baseCount;
            if (pairs < th.MinRepeats || conf < th.MinConfidence) continue;
            yield return new HabitPattern($"chain|{g.Key.Prev}|{g.Key.App}", "chain", EveryDay, -1, g.Key.Prev, new[] { g.Key.App },
                Math.Round(conf, 3), pairs);
        }
    }

    /// <summary>Уверенность с учётом отказов: её и сравниваем с порогом, прежде чем предлагать.</summary>
    public static double Score(HabitPattern p, HabitState? state) => p.Confidence * (state?.Weight ?? 1.0);

    /// <summary>Можно ли предлагать эту привычку: не отключена и уверенность с учётом отказов не ниже порога.</summary>
    public static bool CanSuggest(HabitPattern p, HabitState? state, HabitThresholds th) =>
        p.Type is "time" or "chain" && state?.Disabled != true && Score(p, state) >= th.MinConfidence;

    /// <summary>Привычки «время» на этот момент: самая узкая подходящая (конкретный день важнее будней, будни — «каждого дня»).</summary>
    public static List<HabitPattern> ForNow(IEnumerable<HabitPattern> patterns, DateTime now, string type = "time")
    {
        int dow = Dow(now), slot = Slot(now);
        return patterns.Where(p => p.Type == type && p.Slot == slot && DayMatches(p.Day, dow))
            .OrderBy(p => p.Day is >= 1 and <= 7 ? 0 : p.Day is Weekdays or Weekend ? 1 : 2)
            .ThenByDescending(p => p.Confidence)
            .ToList();
    }
}
