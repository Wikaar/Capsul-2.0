using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CapsulDock.Services;

/// <summary>Событие для виджета календаря (из WCalendar или Google).</summary>
public sealed record FeedEvent(string Title, DateTime Start, DateTime End, bool AllDay, string Calendar, string? Location, string? ColorHex)
{
    /// <summary>Событие идёт (или идёт весь день) в этот день.</summary>
    public bool On(DateTime day) => AllDay
        ? day.Date >= Start.Date && day.Date < (End.Date > Start.Date ? End.Date : Start.Date.AddDays(1))
        : Start.Date <= day.Date && End > day.Date;
}

/// <summary>
/// Сервер WCalendar (свой, в Docker на Synology): вход по почте и паролю один раз, дальше — токен обновления
/// (хранится зашифрованным DPAPI). Только чтение: календари и события, повторы разворачиваются как в WCalendar.
/// </summary>
public static class WCalendarClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static string? _access;
    private static DateTime _accessUntil;

    private static string Base => App.Config.WCalendarUrl.TrimEnd('/') + "/api/v1";

    public static bool SignedIn => App.Config.WCalendarRefreshProtected.Length > 0;

    private static string Refresh
    {
        get => WikarIsland.Services.Secrets.Unprotect(App.Config.WCalendarRefreshProtected);
        set => App.Config.WCalendarRefreshProtected = WikarIsland.Services.Secrets.Protect(value);
    }

    /// <summary>Войти. null — получилось, иначе причина по-русски.</summary>
    public static async Task<string?> SignInAsync(string url, string email, string password)
    {
        App.Config.WCalendarUrl = url.Trim().Length > 0 ? url.Trim() : "https://calendar.wikar.org";
        if (!App.Config.WCalendarUrl.Contains("://", StringComparison.Ordinal)) App.Config.WCalendarUrl = "https://" + App.Config.WCalendarUrl;
        try
        {
            using HttpResponseMessage r = await Http.PostAsJsonAsync(Base + "/auth/login",
                new { email = email.Trim(), password, deviceName = "Capsul Dock" });
            string body = await r.Content.ReadAsStringAsync();
            if (!r.IsSuccessStatusCode)
                return (int)r.StatusCode is 400 or 401 or 403 ? "Неверная почта или пароль." : $"Сервер ответил {(int)r.StatusCode}: {Short(body)}";
            Take(JsonNode.Parse(body));
            App.Config.WCalendarEmail = email.Trim();
            App.Config.Save();
            return null;
        }
        catch (Exception ex)
        {
            return "Сервер WCalendar недоступен: " + ex.Message;
        }
    }

    public static void SignOut()
    {
        string refresh = Refresh;
        if (refresh.Length > 0) _ = Http.PostAsJsonAsync(Base + "/auth/logout", new { refreshToken = refresh });
        App.Config.WCalendarRefreshProtected = "";
        App.Config.Save();
        _access = null;
    }

    private static void Take(JsonNode? auth)
    {
        _access = auth?["accessToken"]?.ToString() ?? throw new InvalidOperationException("Сервер не выдал доступ");
        _accessUntil = DateTime.UtcNow.AddMinutes(4); // точный срок есть в ответе, но с запасом надёжнее
        if (auth["accessTokenExpiresAt"]?.ToString() is { } exp && DateTime.TryParse(exp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime until))
            _accessUntil = until.AddSeconds(-60);
        if (auth["refreshToken"]?.ToString() is { Length: > 0 } refresh) Refresh = refresh; // сервер выдаёт новый при каждом обновлении
    }

    private static async Task<string> AccessAsync()
    {
        if (_access != null && DateTime.UtcNow < _accessUntil) return _access;
        string refresh = Refresh;
        if (refresh.Length == 0) throw new InvalidOperationException("Войдите в WCalendar в настройках Дока.");
        using HttpResponseMessage r = await Http.PostAsJsonAsync(Base + "/auth/refresh", new { refreshToken = refresh });
        string body = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode)
        {
            if ((int)r.StatusCode is 400 or 401)
            {
                App.Config.WCalendarRefreshProtected = "";
                App.Config.Save();
                throw new InvalidOperationException("Вход в WCalendar истёк — войдите заново в настройках Дока.");
            }
            throw new InvalidOperationException($"WCalendar ответил {(int)r.StatusCode}");
        }
        Take(JsonNode.Parse(body));
        App.Config.Save();
        return _access!;
    }

    private static async Task<JsonNode?> GetAsync(string path)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Base + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessAsync());
        using HttpResponseMessage r = await Http.SendAsync(req);
        string body = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"WCalendar ответил {(int)r.StatusCode}: {Short(body)}");
        return JsonNode.Parse(body);
    }

    /// <summary>События всех своих и общих календарей за период, с развёрнутыми повторами.</summary>
    public static async Task<List<FeedEvent>> RangeAsync(DateTime from, DateTime to)
    {
        JsonNode? cals = await GetAsync("/calendars");
        var names = new Dictionary<string, (string name, string color)>();
        foreach (JsonNode? c in cals as JsonArray ?? new JsonArray())
        {
            if (c == null || c["isArchived"]?.GetValue<bool>() == true) continue;
            names[c["id"]!.ToString()] = (c["name"]?.ToString() ?? "", c["colorHex"]?.ToString() ?? "");
        }
        if (names.Count == 0) return new List<FeedEvent>();
        DateTime fromUtc = from.ToUniversalTime(), toUtc = to.ToUniversalTime();
        string q = "?calendarIds=" + string.Join(",", names.Keys) +
                   "&from=" + Uri.EscapeDataString(fromUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)) +
                   "&to=" + Uri.EscapeDataString(toUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        JsonNode? range = await GetAsync("/events" + q);
        var events = (range?["events"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var excluded = new HashSet<string>((range?["exclusions"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Select(x => x["seriesEventId"] + "|" + x["originalInstanceKey"]));
        // изменённые повторения — отдельные события со ссылкой на серию: само повторение серии не показываем
        foreach (JsonObject e in events)
            if (e["seriesEventId"]?.ToString() is { Length: > 0 } sid && e["originalInstanceKey"]?.ToString() is { Length: > 0 } key)
                excluded.Add(sid + "|" + key);

        var result = new List<FeedEvent>();
        foreach (JsonObject e in events)
        {
            if (e["status"]?.ToString() is "cancelled" or "Cancelled") continue;
            string id = e["id"]?.ToString() ?? "";
            string cal = e["calendarId"]?.ToString() ?? "";
            (string calName, string calColor) = names.TryGetValue(cal, out var n) ? n : ("", "");
            string title = e["title"]?.ToString() is { Length: > 0 } t ? t : "(занято)";
            string? location = e["location"]?.ToString();
            string? color = e["colorOverrideHex"]?.ToString() ?? e["categoryColorHex"]?.ToString() ?? (calColor.Length > 0 ? calColor : null);
            bool allDay = e["isAllDay"]?.GetValue<bool>() == true;
            Recurrence.Rule? rule = Recurrence.Parse(e["recurrenceRule"]?.ToString());

            if (allDay)
            {
                if (!DateOnly.TryParse(e["startDate"]?.ToString(), CultureInfo.InvariantCulture, out DateOnly sd)) continue;
                DateOnly ed = DateOnly.TryParse(e["endDateExclusive"]?.ToString(), CultureInfo.InvariantCulture, out DateOnly x) ? x : sd.AddDays(1);
                int days = Math.Max(1, ed.DayNumber - sd.DayNumber);
                if (rule == null)
                {
                    result.Add(new FeedEvent(title, sd.ToDateTime(TimeOnly.MinValue), ed.ToDateTime(TimeOnly.MinValue), true, calName, location, color));
                    continue;
                }
                foreach ((DateOnly start, string key) in Recurrence.AllDay(rule, sd, days, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to)))
                    if (!excluded.Contains(id + "|" + key))
                        result.Add(new FeedEvent(title, start.ToDateTime(TimeOnly.MinValue), start.AddDays(days).ToDateTime(TimeOnly.MinValue), true, calName, location, color));
            }
            else
            {
                if (!TryUtc(e["startAt"], out DateTime su)) continue;
                DateTime eu = TryUtc(e["endAt"], out DateTime x) ? x : su.AddHours(1);
                if (rule == null)
                {
                    result.Add(new FeedEvent(title, su.ToLocalTime(), eu.ToLocalTime(), false, calName, location, color));
                    continue;
                }
                TimeZoneInfo zone = Recurrence.Zone(e["timezoneId"]?.ToString());
                foreach ((DateTime startUtc, string key) in Recurrence.Timed(rule, su, zone, fromUtc, toUtc, eu - su))
                    if (!excluded.Contains(id + "|" + key))
                        result.Add(new FeedEvent(title, startUtc.ToLocalTime(), (startUtc + (eu - su)).ToLocalTime(), false, calName, location, color));
            }
        }
        return result;
    }

    private static bool TryUtc(JsonNode? n, out DateTime utc)
    {
        utc = default;
        string? s = n?.ToString();
        if (string.IsNullOrEmpty(s)) return false;
        if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset o)) return false;
        utc = o.UtcDateTime;
        return true;
    }

    private static string Short(string s) => s.Length > 200 ? s[..200] : s;

}

/// <summary>
/// Что показывает виджет календаря: события за видимый месяц из выбранного источника — сервер WCalendar
/// или Google (те же календари, что в WCalendar со входом через Google). Только просмотр, без правки из Дока.
/// Обновляется раз в 5 минут и при перелистывании месяца.
/// </summary>
public static class CalendarFeed
{
    private static List<FeedEvent> _events = new();
    private static DateTime _from, _to;
    private static DispatcherTimer? _timer;
    private static int _loading;

    public static event Action? Changed;

    public static IReadOnlyList<FeedEvent> Events => _events;
    public static string? Error { get; private set; }
    public static DateTime LastUpdate { get; private set; }

    public static bool UsesWCalendar => App.Config.CalendarSource == "wcalendar";

    /// <summary>Подписано, откуда события — для подписи в виджете.</summary>
    public static string SourceName => UsesWCalendar ? "WCalendar" : "Google";

    /// <summary>Источник готов (вошли).</summary>
    public static bool Ready => UsesWCalendar ? WCalendarClient.SignedIn : WikarIsland.App.Started && WikarIsland.App.Google.IsSignedIn;

    /// <summary>Виджет показывает этот месяц — подгрузить его (с неделей по краям), если ещё не загружен.</summary>
    public static void Ensure(DateTime month)
    {
        DateTime from = new DateTime(month.Year, month.Month, 1).AddDays(-7);
        DateTime to = new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(14);
        StartTimer();
        if (from >= _from && to <= _to && (DateTime.Now - LastUpdate).TotalMinutes < 5) return;
        _ = LoadAsync(from, to);
    }

    /// <summary>
    /// События одного дня из выбранного источника — для вопроса Капсулке «что у меня в пятницу».
    /// Если день уже загружен для виджета и данные свежие — без запроса в сеть.
    /// Не вошли в источник — InvalidOperationException с причиной по-русски.
    /// </summary>
    public static async Task<List<FeedEvent>> DayAsync(DateTime day)
    {
        day = day.Date;
        if (!Ready)
            throw new InvalidOperationException(UsesWCalendar
                ? "Календарь WCalendar не подключён, сэр. Войдите в него в настройках Дока, раздел «Календарь»."
                : "Google Календарь не подключён, сэр. Войдите в Google в настройках, раздел «Google».");
        if (day >= _from && day.AddDays(1) <= _to && (DateTime.Now - LastUpdate).TotalMinutes < 5)
            return _events.Where(e => e.On(day)).ToList();
        return UsesWCalendar
            ? await WCalendarClient.RangeAsync(day, day.AddDays(1))
            : (await WikarIsland.App.Google.RangeAsync(day, day.AddDays(1)))
                .Select(e => new FeedEvent(e.Title, e.Start, e.End, e.AllDay, e.Calendar, e.Location, null)).ToList();
    }

    /// <summary>Сменили источник или вошли — перечитать.</summary>
    public static void Reload()
    {
        _from = _to = default;
        LastUpdate = default;
        Ensure(DateTime.Today);
    }

    private static void StartTimer()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _timer.Tick += (_, _) =>
        {
            if (_from != default) _ = LoadAsync(_from, _to);
        };
        _timer.Start();
    }

    private static async Task LoadAsync(DateTime from, DateTime to)
    {
        if (Interlocked.Exchange(ref _loading, 1) == 1) return;
        try
        {
            if (!Ready)
            {
                Error = UsesWCalendar ? "Войдите в WCalendar: Центр Капсулы → «Календарь»." : "Войдите в Google: Центр Капсулы → «Календарь» → Google.";
                _events = new List<FeedEvent>();
                return;
            }
            List<FeedEvent> list = UsesWCalendar
                ? await WCalendarClient.RangeAsync(from, to)
                : (await WikarIsland.App.Google.RangeAsync(from, to))
                    .Select(e => new FeedEvent(e.Title, e.Start, e.End, e.AllDay, e.Calendar, e.Location, null)).ToList();
            _events = list.OrderBy(e => e.AllDay ? e.Start.Date : e.Start).ThenBy(e => e.AllDay ? 0 : 1).ToList();
            _from = from;
            _to = to;
            Error = null;
            LastUpdate = DateTime.Now;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            if (ex is not InvalidOperationException) Log.Error(ex);
        }
        finally
        {
            Interlocked.Exchange(ref _loading, 0);
            Changed?.Invoke();
        }
    }
}
