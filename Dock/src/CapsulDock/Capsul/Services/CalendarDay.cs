using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace WikarIsland.Services;

/// <summary>Событие календаря для ответа «что у меня в такой-то день» (из Google или WCalendar).</summary>
public sealed record CalendarDayItem(string Title, DateTime Start, DateTime End, bool AllDay)
{
    /// <summary>Событие идёт (или идёт весь день) в этот день.</summary>
    public bool On(DateTime day) => AllDay
        ? day.Date >= Start.Date && day.Date < (End.Date > Start.Date ? End.Date : Start.Date.AddDays(1))
        : Start.Date <= day.Date && End > day.Date;
}

/// <summary>
/// Чистая логика чтения календаря голосом (без WPF и сети, покрыта тестами):
/// какой день назвали («в пятницу», «15 декабря», «через неделю»), просьба ли это прочитать календарь,
/// и фраза-ответ со списком событий дня.
/// </summary>
public static class CalendarDay
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly string[] Months =
        { "январ", "феврал", "март", "апрел", "ма[йя]", "июн", "июл", "август", "сентябр", "октябр", "ноябр", "декабр" };

    private static readonly (string stem, DayOfWeek day)[] Weekdays =
    {
        ("понедельник", DayOfWeek.Monday), ("вторник", DayOfWeek.Tuesday), ("сред[уа]", DayOfWeek.Wednesday),
        ("четверг", DayOfWeek.Thursday), ("пятниц[уа]", DayOfWeek.Friday), ("суббот[уа]", DayOfWeek.Saturday),
        ("воскресенье", DayOfWeek.Sunday),
    };

    // порядковые числительные, как их пишет офлайн-распознавание: «пятнадцатого декабря», «двадцать первое»
    private static readonly (string stem, int n)[] Ordinals =
    {
        ("перв", 1), ("втор", 2), ("трет", 3), ("четверт", 4), ("пят", 5), ("шест", 6), ("седьм", 7), ("восьм", 8),
        ("девят", 9), ("десят", 10), ("одиннадцат", 11), ("двенадцат", 12), ("тринадцат", 13), ("четырнадцат", 14),
        ("пятнадцат", 15), ("шестнадцат", 16), ("семнадцат", 17), ("восемнадцат", 18), ("девятнадцат", 19),
        ("двадцат", 20), ("тридцат", 30),
    };

    private static readonly Dictionary<string, int> Counts = new()
    {
        ["один"] = 1, ["одну"] = 1, ["два"] = 2, ["две"] = 2, ["три"] = 3, ["четыре"] = 4, ["пять"] = 5,
        ["шесть"] = 6, ["семь"] = 7, ["восемь"] = 8, ["девять"] = 9, ["десять"] = 10,
    };

    private const string MonthGroup = "(?<month>январ|феврал|март|апрел|ма[йя]|июн|июл|август|сентябр|октябр|ноябр|декабр)\\w*";
    private const string OrdinalEnding = "(?:ое|ого|ье|ьего|ым|ом|е|го)";

    private static string Norm(string text) =>
        Regex.Replace(text.ToLowerInvariant().Replace('ё', 'е'), @"\s+", " ").Trim().TrimEnd('.', '!', '?');

    /// <summary>Какой день назван во фразе. null — день не назван.</summary>
    public static DateTime? Parse(string text, DateTime today)
    {
        string t = Norm(text);
        today = today.Date;
        Match m;

        // «15 декабря», «15-го декабря 2027», «пятнадцатого декабря», «двадцать первое января»
        if ((m = Regex.Match(t, @"\b(?<d>\d{1,2})(?:-?(?:го|е|ое|ого))?\s+" + MonthGroup + @"(?:\s+(?<y>\d{4}))?")).Success
            || (m = Regex.Match(t, @"\b(?:(?<tens>двадцать|тридцать)\s+)?(?<ord>[а-я]+?)" + OrdinalEnding + @"\s+" + MonthGroup + @"(?:\s+(?<y>\d{4}))?")).Success)
        {
            int day = m.Groups["d"].Success ? int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture) : OrdinalValue(m);
            int month = MonthNumber(m.Groups["month"].Value);
            if (day > 0 && month > 0)
            {
                if (m.Groups["y"].Success) return Safe(int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture), month, day);
                return Nearest(today, new[] { -1, 0, 1 }.Select(dy => Safe(today.Year + dy, month, day)));
            }
        }

        // «15.12», «15/12/2027»
        if ((m = Regex.Match(t, @"\b(?<d>\d{1,2})[./](?<m>\d{1,2})(?:[./](?<y>\d{2,4}))?\b")).Success)
        {
            int day = int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
            int month = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
            if (m.Groups["y"].Success)
            {
                int y = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture);
                return Safe(y < 100 ? 2000 + y : y, month, day);
            }
            return Nearest(today, new[] { -1, 0, 1 }.Select(dy => Safe(today.Year + dy, month, day)));
        }

        // «15-го числа», «на двадцатое число»
        if ((m = Regex.Match(t, @"\b(?<d>\d{1,2})(?:-?(?:го|е|ое|ого))?\s+числ")).Success
            || (m = Regex.Match(t, @"\b(?:(?<tens>двадцать|тридцать)\s+)?(?<ord>[а-я]+?)" + OrdinalEnding + @"\s+числ")).Success)
        {
            int day = m.Groups["d"].Success ? int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture) : OrdinalValue(m);
            if (day > 0)
                return Nearest(today, new[] { -1, 0, 1 }.Select(dm =>
                {
                    DateTime first = new DateTime(today.Year, today.Month, 1).AddMonths(dm);
                    return Safe(first.Year, first.Month, day);
                }));
        }

        // «через 3 дня», «через неделю», «через две недели»
        if ((m = Regex.Match(t, @"\bчерез\s+(?:(?<n>\d{1,3}|[а-я]+)\s+)?(?<unit>дн|день|недел)")).Success)
        {
            int n = 1;
            if (m.Groups["n"].Success)
            {
                string w = m.Groups["n"].Value;
                if (!int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out n) && !Counts.TryGetValue(w, out n)) n = -1;
            }
            if (n > 0) return today.AddDays(m.Groups["unit"].Value == "недел" ? 7 * n : n);
        }

        // «в пятницу», «в следующий вторник», «в прошлую среду»
        foreach ((string stem, DayOfWeek dow) in Weekdays)
        {
            m = Regex.Match(t, @"\b(?:(?<rel>следующ|будущ|прошл|прошедш)\w*\s+)?" + stem + @"\b");
            if (!m.Success) continue;
            int ahead = ((int)dow - (int)today.DayOfWeek + 7) % 7;
            string rel = m.Groups["rel"].Value;
            if (rel is "прошл" or "прошедш") return today.AddDays(ahead == 0 ? -7 : ahead - 7);
            if (rel is "следующ" or "будущ" && ahead == 0) ahead = 7;
            return today.AddDays(ahead);
        }

        // слова — в конце: «послезавтра» раньше «завтра», «позавчера» раньше «вчера»
        if (Regex.IsMatch(t, @"\bпослезавтра\b")) return today.AddDays(2);
        if (Regex.IsMatch(t, @"\bзавтра\b")) return today.AddDays(1);
        if (Regex.IsMatch(t, @"\bпозавчера\b")) return today.AddDays(-2);
        if (Regex.IsMatch(t, @"\bвчера\b")) return today.AddDays(-1);
        if (Regex.IsMatch(t, @"\bсегодня\b")) return today;
        return null;
    }

    /// <summary>Дата из аргумента инструмента мозга: today, tomorrow, yyyy-MM-dd или фраза («в пятницу»).</summary>
    public static DateTime? FromArgument(string? value, DateTime today)
    {
        string v = (value ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0 || v == "today") return today.Date;
        if (v == "tomorrow") return today.Date.AddDays(1);
        if (v == "yesterday") return today.Date.AddDays(-1);
        if (DateTime.TryParseExact(v.Length >= 10 ? v[..10] : v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d))
            return d.Date;
        return Parse(v, today);
    }

    /// <summary>
    /// Просьба прочитать календарь: «что у меня в пятницу», «что записано на 15 декабря», «какие планы на завтра»,
    /// «что в календаре через неделю». Запись («запиши в календарь …») сюда не попадает — её проверяют раньше.
    /// </summary>
    public static bool IsReadRequest(string text, DateTime today)
    {
        string t = Norm(text);
        if (Regex.IsMatch(t, @"^(открой|запусти|закрой|включи|покажи виджет)\s")) return false;
        if (Regex.IsMatch(t, @"^(запиши|добавь|внеси|занеси|поставь|создай)\b")) return false;
        if (Regex.IsMatch(t, @"(календар|запланирован|расписани|(какие|что за) (у меня )?(планы|встречи|события))")) return true;
        // «что у меня в пятницу», «что записано на 15 декабря», «что у меня было вчера» — только с названным днём
        return Regex.IsMatch(t, @"^(а\s+)?(что|чего)\s+(у меня\s+)?(записано|намечено)\b|^(а\s+)?что у меня\b")
               && Parse(t, today) != null;
    }

    /// <summary>События, которые идут в этот день, по порядку: сначала «весь день», потом по времени.</summary>
    public static List<CalendarDayItem> ForDay(IEnumerable<CalendarDayItem> events, DateTime day) =>
        events.Where(e => e.On(day.Date))
            .OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ThenBy(e => e.Title, StringComparer.CurrentCulture)
            .ToList();

    /// <summary>Как назвать день голосом: «Сегодня», «Завтра», «В пятницу, 18 декабря», «3 января 2028».</summary>
    public static string DayName(DateTime day, DateTime today)
    {
        int diff = (day.Date - today.Date).Days;
        switch (diff)
        {
            case 0: return "Сегодня";
            case 1: return "Завтра";
            case 2: return "Послезавтра";
            case -1: return "Вчера";
            case -2: return "Позавчера";
        }
        string date = day.ToString(day.Year == today.Year ? "d MMMM" : "d MMMM yyyy", Ru);
        if (Math.Abs(diff) > 7) return date;
        string weekday = day.ToString("dddd", Ru);
        string prep = day.DayOfWeek == DayOfWeek.Tuesday ? "Во" : "В";
        return $"{prep} {Accusative(weekday)}, {date}";
    }

    /// <summary>Ответ голосом: что в этот день в календаре.</summary>
    public static string Describe(DateTime day, IEnumerable<CalendarDayItem> events, DateTime now, int max = 8)
    {
        List<CalendarDayItem> items = ForDay(events, day);
        string when = DayName(day, now.Date);
        if (day.Date == now.Date)
        {
            int before = items.Count;
            items = items.Where(e => e.AllDay || e.End > now).ToList();
            if (items.Count == 0)
                return before > 0 ? "Сегодня в календаре больше ничего нет, сэр." : "Сегодня в календаре ничего нет, сэр.";
        }
        if (items.Count == 0) return $"{when} в календаре ничего нет, сэр.";
        string list = string.Join("; ", items.Take(max).Select(e => e.AllDay ? e.Title + " — весь день" : $"в {e.Start:HH:mm} {e.Title}"));
        string more = items.Count > max ? $" И ещё {items.Count - max}." : "";
        return $"{when}: {list}.{more}";
    }

    private static int OrdinalValue(Match m)
    {
        string ord = m.Groups["ord"].Value;
        int unit = Ordinals.Where(o => o.stem == ord).Select(o => o.n).FirstOrDefault();
        if (unit == 0) return 0;
        if (!m.Groups["tens"].Success) return unit;
        if (unit > 9) return 0; // «двадцать десятое» — не дата
        return (m.Groups["tens"].Value == "двадцать" ? 20 : 30) + unit;
    }

    private static int MonthNumber(string stem)
    {
        for (int i = 0; i < Months.Length; i++)
            if (Regex.IsMatch(stem, "^" + Months[i] + "$")) return i + 1;
        return 0;
    }

    private static DateTime? Safe(int year, int month, int day) =>
        year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? new DateTime(year, month, day) : null;

    /// <summary>Из кандидатов — ближайший к сегодня (без года «3 января» в декабре — это следующий январь).</summary>
    private static DateTime? Nearest(DateTime today, IEnumerable<DateTime?> candidates) =>
        candidates.Where(c => c != null).Select(c => c!.Value)
            .OrderBy(c => Math.Abs((c - today).TotalDays)).ThenByDescending(c => c)
            .Cast<DateTime?>().FirstOrDefault();

    private static string Accusative(string weekday) => weekday switch
    {
        "среда" => "среду",
        "пятница" => "пятницу",
        "суббота" => "субботу",
        _ => weekday,
    };
}
