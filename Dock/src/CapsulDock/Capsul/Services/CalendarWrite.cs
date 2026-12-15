using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WikarIsland.Services;

/// <summary>Событие, которое Капс собирается записать в календарь.</summary>
public sealed record CalendarDraft(string Title, DateTime Start, DateTime End, bool AllDay);

/// <summary>
/// Чистая логика записи в календарь голосом (без WPF и сети, покрыта тестами):
/// разбор аргументов от мозга, выбор календаря по имени, текст ответа.
/// </summary>
public static class CalendarWrite
{
    public const string WriteScope = "https://www.googleapis.com/auth/calendar";
    public const int DefaultMinutes = 60;

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>
    /// <paramref name="start"/> вида «yyyy-MM-dd» — событие на весь день; с временем — по времени
    /// (смещение пояса, если есть, переводится в местное время). Конец: <paramref name="end"/> позже начала,
    /// иначе начало + <paramref name="durationMinutes"/> (если больше нуля), иначе + 60 минут.
    /// Пустое название или неразборная дата — null.
    /// </summary>
    public static CalendarDraft? Parse(string? title, string? start, string? end, int? durationMinutes)
    {
        title = title?.Trim();
        if (string.IsNullOrEmpty(title) || string.IsNullOrWhiteSpace(start)) return null;
        start = start.Trim();

        if (DateTime.TryParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day))
            return new CalendarDraft(title, day.Date, day.Date.AddDays(1), true);

        if (!TryParseTime(start, out DateTime from)) return null;
        DateTime to = end != null && TryParseTime(end.Trim(), out DateTime e) && e > from
            ? e
            : from.AddMinutes(durationMinutes is > 0 ? durationMinutes.Value : DefaultMinutes);
        return new CalendarDraft(title, from, to, false);
    }

    private static bool TryParseTime(string s, out DateTime local)
    {
        local = default;
        if (!s.Contains('T') && !s.Contains(' ')) return false;
        if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset dto))
            return false;
        local = dto.LocalDateTime;
        return true;
    }

    /// <summary>Id календаря с именем <paramref name="wanted"/> (без учёта регистра), в который можно писать.</summary>
    public static string? MatchCalendar(IEnumerable<(string Id, string Name, string Role)> calendars, string wanted)
    {
        string w = wanted.Trim();
        foreach ((string id, string name, string role) in calendars)
            if (string.Equals(name.Trim(), w, StringComparison.OrdinalIgnoreCase) && (role == "writer" || role == "owner"))
                return id;
        return null;
    }

    /// <summary>«Записал в FAM.ZA: стоматолог, завтра в 10:00» / «…, 7 декабря, на весь день».</summary>
    public static string Confirmation(string calendarName, CalendarDraft d, DateTime today)
    {
        int days = (d.Start.Date - today.Date).Days;
        string when = days switch
        {
            0 => "сегодня",
            1 => "завтра",
            _ => d.Start.ToString("d MMMM", Ru),
        };
        when += d.AllDay ? ", на весь день" : " в " + d.Start.ToString("HH:mm", Ru);
        return $"Записал в {calendarName}: {d.Title}, {when}";
    }

    /// <summary>Есть ли у входа Google право записи в календарь (а не только чтения).</summary>
    public static bool HasWriteScope(string? scopes) =>
        (scopes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(WriteScope);

    /// <summary>«запиши в календарь …» — просьба записать (её разбирает мозг), а не прочитать расписание.</summary>
    public static bool IsWriteRequest(string t) => WriteRequest.IsMatch(SleepPhrases.Normalize(t));

    private static readonly System.Text.RegularExpressions.Regex WriteRequest =
        new(@"^(?:запиши|добавь|внеси|поставь|создай)(?: (?:мне|пожалуйста))* в календар", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>«отмени последнюю запись» — удалить только что созданное событие.</summary>
    public static bool IsUndo(string t) => Undo.IsMatch(SleepPhrases.Normalize(t));

    private static readonly System.Text.RegularExpressions.Regex Undo =
        new(@"^(?:отмени|удали|убери) (?:последнюю )?запись(?: (?:из|в) календар\w*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}
