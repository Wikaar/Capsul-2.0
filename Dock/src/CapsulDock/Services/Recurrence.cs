using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CapsulDock.Services;

/// <summary>
/// Повторы событий WCalendar — то же подмножество RRULE, что у сервера и приложения WCalendar
/// (apps/server/src/WCalendar.Api/Events/Recurrence.cs): FREQ DAILY/WEEKLY/MONTHLY/YEARLY, INTERVAL,
/// BYDAY (только для WEEKLY), COUNT или UNTIL. Месяцы и годы без дня начала пропускаются; первое повторение — само начало.
/// Чистая логика без WPF — проверяется тестами.
/// </summary>
public static class Recurrence
{
    private static readonly string[] DayCodes = { "MO", "TU", "WE", "TH", "FR", "SA", "SU" };
    private const int MaxSteps = 20_000;

    public sealed record Rule(string Freq, int Interval, IReadOnlyList<int> Weekdays, int? Count, DateTime? Until, bool UntilIsDate);

    /// <summary>Разобрать правило. null — правило не из поддерживаемого набора (тогда показываем только первое событие).</summary>
    public static Rule? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string text = value.Trim();
        if (text.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase)) text = text[6..];
        string? freq = null;
        int interval = 1;
        var days = new SortedSet<int>();
        int? count = null;
        DateTime? until = null;
        bool untilIsDate = false;
        foreach (string part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) return null;
            string key = part[..eq].ToUpperInvariant();
            string val = part[(eq + 1)..].ToUpperInvariant();
            switch (key)
            {
                case "FREQ":
                    if (val is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) return null;
                    freq = val;
                    break;
                case "INTERVAL":
                    if (!int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out interval) || interval < 1) return null;
                    break;
                case "BYDAY":
                    foreach (string code in val.Split(','))
                    {
                        int idx = Array.IndexOf(DayCodes, code);
                        if (idx < 0) return null;
                        days.Add(idx + 1);
                    }
                    break;
                case "COUNT":
                    if (!int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out int c) || c < 1) return null;
                    count = c;
                    break;
                case "UNTIL":
                {
                    Match m = Regex.Match(val, @"^(\d{4})(\d{2})(\d{2})(?:T(\d{2})(\d{2})(\d{2})Z)?$");
                    if (!m.Success) return null;
                    int[] g = Enumerable.Range(1, 6).Select(n => m.Groups[n].Success ? int.Parse(m.Groups[n].Value, CultureInfo.InvariantCulture) : 0).ToArray();
                    untilIsDate = !m.Groups[4].Success;
                    until = untilIsDate
                        ? new DateTime(g[0], g[1], g[2])
                        : new DateTime(g[0], g[1], g[2], g[3], g[4], g[5], DateTimeKind.Utc);
                    break;
                }
                case "WKST":
                    break;
                default:
                    return null;
            }
        }
        if (freq == null || (days.Count > 0 && freq != "WEEKLY")) return null;
        return new Rule(freq, interval, days.ToList(), count, until, untilIsDate);
    }

    /// <summary>Начала повторений в «настенном» времени события, по порядку (с учётом COUNT; UNTIL проверяет вызывающий).</summary>
    public static IEnumerable<DateTime> WallStarts(Rule r, DateTime start)
    {
        int emitted = 0;
        bool More() => r.Count == null || emitted < r.Count;
        DateTime At(DateTime day) => day.Date + start.TimeOfDay;
        switch (r.Freq)
        {
            case "DAILY":
                for (int k = 0; k < MaxSteps && More(); k++)
                {
                    emitted++;
                    yield return At(start.Date.AddDays((long)k * r.Interval));
                }
                break;
            case "WEEKLY":
                List<int> days = r.Weekdays.Count == 0 ? new List<int> { IsoDay(start) } : r.Weekdays.OrderBy(d => d).ToList();
                DateTime weekStart = start.Date.AddDays(1 - IsoDay(start));
                if (!days.Contains(IsoDay(start)))
                {
                    emitted++;
                    yield return start;
                }
                for (int w = 0; w < MaxSteps && More(); w++)
                    foreach (int day in days)
                    {
                        DateTime candidate = At(weekStart.AddDays((long)w * 7 * r.Interval + (day - 1)));
                        if (candidate < start) continue;
                        if (!More()) yield break;
                        emitted++;
                        yield return candidate;
                    }
                break;
            case "MONTHLY":
                for (int k = 0; k < MaxSteps && More(); k++)
                {
                    DateTime month = new DateTime(start.Year, start.Month, 1).AddMonths(k * r.Interval);
                    if (start.Day > DateTime.DaysInMonth(month.Year, month.Month)) continue;
                    emitted++;
                    yield return At(new DateTime(month.Year, month.Month, start.Day));
                }
                break;
            case "YEARLY":
                for (int k = 0; k < MaxSteps && More(); k++)
                {
                    int year = start.Year + k * r.Interval;
                    if (year > 9999) yield break;
                    if (start.Day > DateTime.DaysInMonth(year, start.Month)) continue;
                    emitted++;
                    yield return At(new DateTime(year, start.Month, start.Day));
                }
                break;
        }
    }

    private static int IsoDay(DateTime d) => d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek;

    /// <summary>Ключ повторения, как у сервера: время начала в UTC с миллисекундами или дата для событий на весь день.</summary>
    public static string KeyOf(DateTime instantUtc) =>
        instantUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string KeyOf(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// Повторения события со временем, попадающие в [fromUtc, toUtc): (начало UTC, ключ). zone — часовой пояс события.
    /// </summary>
    public static IEnumerable<(DateTime startUtc, string key)> Timed(Rule r, DateTime startUtc, TimeZoneInfo zone, DateTime fromUtc, DateTime toUtc, TimeSpan duration)
    {
        DateTime wallStart = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), zone);
        foreach (DateTime wall in WallStarts(r, wallStart))
        {
            DateTime instant = ToUtc(wall, zone);
            if (r.Until != null && (r.UntilIsDate ? wall.Date > r.Until.Value.Date : instant > r.Until.Value)) yield break;
            if (instant >= toUtc) yield break;
            if (instant + duration > fromUtc) yield return (instant, KeyOf(instant));
        }
    }

    /// <summary>Повторения события на весь день в диапазоне дат [from, to).</summary>
    public static IEnumerable<(DateOnly start, string key)> AllDay(Rule r, DateOnly start, int days, DateOnly from, DateOnly to)
    {
        foreach (DateTime wall in WallStarts(r, start.ToDateTime(TimeOnly.MinValue)))
        {
            DateOnly date = DateOnly.FromDateTime(wall);
            if (r.Until != null && wall.Date > r.Until.Value.Date) yield break;
            if (date >= to) yield break;
            if (date.AddDays(Math.Max(1, days)) > from) yield return (date, KeyOf(date));
        }
    }

    /// <summary>Настенное время пояса → UTC (несуществующее время при переводе часов — сдвигаем на час вперёд).</summary>
    private static DateTime ToUtc(DateTime wall, TimeZoneInfo zone)
    {
        DateTime w = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(w)) w = w.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(w, zone);
    }

    /// <summary>Часовой пояс по имени IANA («Europe/Berlin») или Windows; не нашёлся — местный.</summary>
    public static TimeZoneInfo Zone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Local;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out string? win))
                try { return TimeZoneInfo.FindSystemTimeZoneById(win); } catch { /* ниже — местный */ }
            return TimeZoneInfo.Local;
        }
    }
}
