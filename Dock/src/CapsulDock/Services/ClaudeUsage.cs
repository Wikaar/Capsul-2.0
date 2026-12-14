using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using WikarIsland.Services;

namespace CapsulDock.Services;

/// <summary>Токены и деньги за период.</summary>
public sealed class ClaudeStats
{
    public long Input { get; set; }       // вход без кэша
    public long Output { get; set; }
    public long CacheRead { get; set; }
    public long CacheWrite { get; set; }
    public double Cost { get; set; }      // $
    public int Calls { get; set; }

    public long Cache => CacheRead + CacheWrite;

    public void Add(ClaudeStats o)
    {
        Input += o.Input;
        Output += o.Output;
        CacheRead += o.CacheRead;
        CacheWrite += o.CacheWrite;
        Cost += o.Cost;
        Calls += o.Calls;
    }
}

/// <summary>Последний ответ Claude.</summary>
public sealed class ClaudeLastCall
{
    public string Model { get; set; } = "";
    public DateTime At { get; set; }
    public ClaudeStats Stats { get; set; } = new();
}

/// <summary>Что храним в %AppData%\CapsulDock\claude-usage.json.</summary>
public sealed class ClaudeUsageData
{
    /// <summary>По дням (локальная дата yyyy-MM-dd).</summary>
    public Dictionary<string, ClaudeStats> Days { get; set; } = new();
    public ClaudeStats Total { get; set; } = new();
    /// <summary>Потрачено с последнего пополнения, $.</summary>
    public double SpentSinceTopUp { get; set; }
    public DateTime? TopUpAt { get; set; }
    /// <summary>Голосом уже предупредили (до следующего пополнения).</summary>
    public bool Warned { get; set; }
    public ClaudeLastCall? Last { get; set; }

    // сверка с Anthropic (Admin-ключ)
    public string? SyncKeyId { get; set; }
    public DateTime? LastSync { get; set; }
    public string? SyncError { get; set; }
    /// <summary>По данным Anthropic за месяц до вчерашнего дня включительно, $.</summary>
    public double ServerMonth { get; set; }
    public string? ServerMonthKey { get; set; }
    /// <summary>Уже внесённая поправка (сервер − локальный счёт) по месяцам, $.</summary>
    public Dictionary<string, double> Corrections { get; set; } = new();
}

/// <summary>
/// Расход Claude API: после каждого ответа берём usage, считаем по цене модели, копим за день / месяц / всего
/// и храним локально. Остаток — от суммы пополнения из настроек. Лимиты в минуту — из заголовков anthropic-ratelimit-*.
/// С Admin-ключом раз в день сверяемся с отчётом Anthropic по ключу «Capsul»; без него всё работает на локальном счёте.
/// </summary>
public static class ClaudeUsage
{
    private static readonly object Gate = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static ClaudeUsageData _data = new();
    private static Timer? _syncTimer;
    private static int _syncing;

    private static string FilePath => Path.Combine(DockConfig.Folder, "claude-usage.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Что-то изменилось — плитке пора обновиться (всегда в UI-потоке).</summary>
    public static event Action? Changed;

    /// <summary>Последние заголовки anthropic-ratelimit-* (ключ без префикса) и когда пришли.</summary>
    public static IReadOnlyDictionary<string, string> RateLimits { get; private set; } = new Dictionary<string, string>();
    public static DateTime? RateLimitsAt { get; private set; }

    public static void Init()
    {
        try
        {
            if (File.Exists(FilePath))
                _data = JsonSerializer.Deserialize<ClaudeUsageData>(File.ReadAllText(FilePath), Json) ?? new ClaudeUsageData();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        AssistantService.ClaudeUsage += OnCall;
        // сверка: сразу после запуска (через минуту) и потом раз в час проверяем, не наступил ли новый день
        _syncTimer = new Timer(_ => _ = SyncIfDueAsync(), null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(1));
    }

    // ---------- цены ($ за 1 млн токенов) ----------

    /// <summary>(вход, выход, чтение кэша). Запись кэша: 5 мин — 1.25× входа, 1 час — 2× входа.</summary>
    public static (double input, double output, double read) Price(string model, long promptTokens = 0)
    {
        string m = model.ToLowerInvariant();
        if (m.Contains("fable") || m.Contains("mythos")) return (8, 40, 0.20);
        if (m.Contains("opus")) return (4, 20, 0.20);
        if (m.Contains("haiku")) return promptTokens > 100_000 ? (0.50, 2.50, 0.05) : (0.10, 0.50, 0.01);
        return (2, 10, 0.10); // sonnet и неизвестные — по цене Sonnet
    }

    public static double Cost(string model, long input, long output, long read, long w5, long w1)
    {
        var p = Price(model, input + read + w5 + w1);
        return (input * p.input + output * p.output + read * p.read + w5 * p.input * 1.25 + w1 * p.input * 2) / 1_000_000;
    }

    // ---------- учёт ----------

    private static void OnCall(ClaudeCallUsage u)
    {
        var s = new ClaudeStats
        {
            Input = u.Input, Output = u.Output, CacheRead = u.CacheRead, CacheWrite = u.CacheWrite5m + u.CacheWrite1h,
            Cost = Cost(u.Model, u.Input, u.Output, u.CacheRead, u.CacheWrite5m, u.CacheWrite1h) + u.WebSearches * 0.01, Calls = 1, // поиск — $0.01 за запрос
        };
        bool warn;
        double remaining;
        lock (Gate)
        {
            string day = DateTime.Now.ToString("yyyy-MM-dd", Inv);
            if (!_data.Days.TryGetValue(day, out ClaudeStats? d)) _data.Days[day] = d = new ClaudeStats();
            d.Add(s);
            _data.Total.Add(s);
            _data.SpentSinceTopUp += s.Cost;
            _data.Last = new ClaudeLastCall { Model = u.Model, At = DateTime.Now, Stats = s };
            if (u.RateLimits.Count > 0)
            {
                RateLimits = u.RateLimits;
                RateLimitsAt = DateTime.Now;
            }
            remaining = RemainingUnlocked() ?? double.MaxValue;
            warn = !_data.Warned && App.Config.ClaudeTopUp > 0 && remaining < App.Config.ClaudeWarnBelow;
            if (warn) _data.Warned = true;
            Trim();
            SaveUnlocked();
        }
        if (warn) Warn(remaining);
        Notify();
    }

    private static void Warn(double remaining)
    {
        Log.Write($"Claude: остаток ≈ ${remaining:0.00} — предупреждаю голосом");
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (!WikarIsland.App.Started) return;
                string left = Math.Max(0, remaining).ToString("0.00", CultureInfo.GetCultureInfo("ru-RU"));
                // как остальные сообщения «сама»: в игре и «Не беспокоить» подождёт
                WikarIsland.App.Watch.Announce($"Сэр, на балансе Claude осталось примерно {left} доллара. Пора пополнить.", minutes: 240);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }));
    }

    /// <summary>Храним дни за последние 13 месяцев.</summary>
    private static void Trim()
    {
        string cut = DateTime.Now.AddMonths(-13).ToString("yyyy-MM-dd", Inv);
        foreach (string k in _data.Days.Keys.Where(k => string.CompareOrdinal(k, cut) < 0).ToList()) _data.Days.Remove(k);
    }

    private static void SaveUnlocked()
    {
        try
        {
            Directory.CreateDirectory(DockConfig.Folder);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_data, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private static void Notify() => Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke()));

    // ---------- что показывать ----------

    /// <summary>Claude — мозг Капсулы или уже отвечал (для переноса плитки в виджет).</summary>
    public static bool InUse
    {
        get
        {
            lock (Gate)
                if (_data.Total.Calls > 0) return true;
            try
            {
                return WikarIsland.App.Settings?.AiPreset == "claude";
            }
            catch
            {
                return false;
            }
        }
    }

    public static ClaudeStats Today
    {
        get
        {
            lock (Gate)
                return _data.Days.TryGetValue(DateTime.Now.ToString("yyyy-MM-dd", Inv), out ClaudeStats? d) ? Copy(d) : new ClaudeStats();
        }
    }

    /// <summary>За текущий месяц, с поправкой по сверке (если была).</summary>
    public static ClaudeStats Month
    {
        get
        {
            lock (Gate)
            {
                string prefix = DateTime.Now.ToString("yyyy-MM-", Inv);
                var m = new ClaudeStats();
                foreach (var (k, v) in _data.Days)
                    if (k.StartsWith(prefix, StringComparison.Ordinal)) m.Add(v);
                if (_data.Corrections.TryGetValue(prefix.TrimEnd('-'), out double c)) m.Cost += c;
                return m;
            }
        }
    }

    public static ClaudeStats Total
    {
        get
        {
            lock (Gate) return Copy(_data.Total);
        }
    }

    public static ClaudeLastCall? Last
    {
        get
        {
            lock (Gate) return _data.Last;
        }
    }

    /// <summary>Осталось ≈ $ (null — сумма пополнения не указана).</summary>
    public static double? Remaining
    {
        get
        {
            lock (Gate) return RemainingUnlocked();
        }
    }

    private static double? RemainingUnlocked() => App.Config.ClaudeTopUp > 0 ? App.Config.ClaudeTopUp - _data.SpentSinceTopUp : null;

    public static (DateTime? at, string? error, double serverMonth, bool configured) SyncState
    {
        get
        {
            lock (Gate)
                return (_data.LastSync, _data.SyncError,
                    _data.ServerMonthKey == DateTime.Now.ToString("yyyy-MM", Inv) ? _data.ServerMonth : 0,
                    App.Config.ClaudeAdminKey.Length > 0);
        }
    }

    private static ClaudeStats Copy(ClaudeStats s) => new()
    {
        Input = s.Input, Output = s.Output, CacheRead = s.CacheRead, CacheWrite = s.CacheWrite, Cost = s.Cost, Calls = s.Calls,
    };

    /// <summary>Новое пополнение: остаток считаем заново от этой суммы, предупреждение снова взводится.</summary>
    public static void SetTopUp(double amount)
    {
        lock (Gate)
        {
            App.Config.ClaudeTopUp = Math.Max(0, amount);
            _data.SpentSinceTopUp = 0;
            _data.TopUpAt = DateTime.Now;
            _data.Warned = false;
            SaveUnlocked();
        }
        App.Config.Save();
        Notify();
    }

    /// <summary>Порог поменяли — если остаток уже выше, предупреждение снова взводится.</summary>
    public static void ThresholdChanged()
    {
        lock (Gate)
        {
            if (RemainingUnlocked() is double r && r >= App.Config.ClaudeWarnBelow) _data.Warned = false;
            SaveUnlocked();
        }
        Notify();
    }

    public static void ResetCounters()
    {
        lock (Gate)
        {
            double spent = _data.SpentSinceTopUp;
            DateTime? at = _data.TopUpAt;
            _data = new ClaudeUsageData { SpentSinceTopUp = spent, TopUpAt = at };
            SaveUnlocked();
        }
        Notify();
    }

    // ---------- сверка с Anthropic ----------

    private static async Task SyncIfDueAsync()
    {
        DateTime? last;
        lock (Gate) last = _data.LastSync;
        if (last?.Date == DateTime.Now.Date) return;
        await SyncAsync();
    }

    /// <summary>
    /// Сверка по Admin-ключу: находим ключ «Capsul» по имени и берём его токены за месяц из usage_report
    /// (отчёт cost_report по отдельному ключу не делится). Данные за день появляются только после его конца (UTC),
    /// поэтому сверяем месяц до вчерашнего дня, а сегодня — по локальному счёту.
    /// </summary>
    public static async Task<string> SyncAsync()
    {
        string admin = App.Config.ClaudeAdminKey;
        if (admin.Length == 0) return "Admin-ключ не указан — считаю только локально.";
        if (Interlocked.Exchange(ref _syncing, 1) == 1) return "Сверка уже идёт…";
        try
        {
            string keyName = App.Config.ClaudeKeyName.Trim();
            string? keyId;
            lock (Gate) keyId = _data.SyncKeyId;
            keyId ??= await FindKeyIdAsync(admin, keyName);
            if (keyId == null) throw new InvalidOperationException($"Ключ с именем «{keyName}» не найден в организации.");

            DateTime nowUtc = DateTime.UtcNow;
            var monthStart = new DateTime(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime todayStart = nowUtc.Date;
            double server = 0;
            if (todayStart > monthStart)
            {
                string url = "https://api.anthropic.com/v1/organizations/usage_report/messages"
                             + $"?starting_at={monthStart:yyyy-MM-dd}T00:00:00Z&ending_at={todayStart:yyyy-MM-dd}T00:00:00Z"
                             + $"&bucket_width=1d&limit=31&group_by[]=model&api_key_ids[]={Uri.EscapeDataString(keyId)}";
                string? page = null;
                do
                {
                    JsonNode root = await AdminGetAsync(admin, url + (page != null ? "&page=" + Uri.EscapeDataString(page) : ""));
                    foreach (JsonNode? bucket in root["data"] as JsonArray ?? new JsonArray())
                    foreach (JsonNode? r in bucket?["results"] as JsonArray ?? new JsonArray())
                    {
                        if (r == null) continue;
                        server += Cost(r["model"]?.ToString() ?? "", N(r["uncached_input_tokens"]), N(r["output_tokens"]),
                            N(r["cache_read_input_tokens"]), N(r["cache_creation"]?["ephemeral_5m_input_tokens"]),
                            N(r["cache_creation"]?["ephemeral_1h_input_tokens"]));
                    }
                    page = root["has_more"]?.GetValue<bool>() == true ? root["next_page"]?.ToString() : null;
                } while (page != null);
            }

            lock (Gate)
            {
                string monthKey = DateTime.Now.ToString("yyyy-MM", Inv);
                string today = DateTime.Now.ToString("yyyy-MM-dd", Inv);
                double localPrev = _data.Days.Where(d => d.Key.StartsWith(monthKey + "-", StringComparison.Ordinal)
                                                         && string.CompareOrdinal(d.Key, today) < 0).Sum(d => d.Value.Cost);
                double correction = todayStart > monthStart ? server - localPrev : 0;
                double applied = _data.Corrections.TryGetValue(monthKey, out double a) ? a : 0;
                double delta = correction - applied;
                _data.Corrections[monthKey] = correction;
                _data.Total.Cost += delta;
                // поправка к остатку — только если пополнение было до начала месяца (иначе в отчёт попали траты до него)
                if (_data.TopUpAt == null || _data.TopUpAt < new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1))
                    _data.SpentSinceTopUp += delta;
                _data.SyncKeyId = keyId;
                _data.ServerMonth = server;
                _data.ServerMonthKey = monthKey;
                _data.LastSync = DateTime.Now;
                _data.SyncError = null;
                SaveUnlocked();
            }
            Notify();
            return $"Сверено: по ключу «{keyName}» за месяц до вчера ${server:0.00}.";
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            lock (Gate)
            {
                _data.SyncError = ex.Message;
                _data.LastSync = DateTime.Now; // повторим завтра или по кнопке
                if (ex is HttpRequestException) _data.SyncKeyId = null;
                SaveUnlocked();
            }
            Notify();
            return "Сверка не удалась: " + ex.Message;
        }
        finally
        {
            Interlocked.Exchange(ref _syncing, 0);
        }
    }

    private static long N(JsonNode? n) => n is JsonValue v && v.TryGetValue(out long x) ? x : 0;

    private static async Task<string?> FindKeyIdAsync(string admin, string name)
    {
        string? after = null;
        for (int i = 0; i < 20; i++)
        {
            JsonNode root = await AdminGetAsync(admin, "https://api.anthropic.com/v1/organizations/api_keys?limit=100"
                                                       + (after != null ? "&after_id=" + Uri.EscapeDataString(after) : ""));
            foreach (JsonNode? k in root["data"] as JsonArray ?? new JsonArray())
                if (string.Equals(k?["name"]?.ToString(), name, StringComparison.OrdinalIgnoreCase))
                    return k!["id"]?.ToString();
            if (root["has_more"]?.GetValue<bool>() != true) break;
            after = root["last_id"]?.ToString();
        }
        return null;
    }

    private static async Task<JsonNode> AdminGetAsync(string admin, string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("x-api-key", admin);
        request.Headers.Add("anthropic-version", "2026-10-21");
        request.Headers.Add("User-Agent", "CapsulDock (https://github.com/Wikaar/Capsul-Dock)");
        using HttpResponseMessage response = await Http.SendAsync(request);
        string json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            string msg = json;
            try { msg = JsonNode.Parse(json)?["error"]?["message"]?.ToString() ?? json; } catch { }
            throw new HttpRequestException($"{(int)response.StatusCode}: {(msg.Length > 160 ? msg[..160] + "…" : msg)}", null, response.StatusCode);
        }
        return JsonNode.Parse(json) ?? new JsonObject();
    }

    // ---------- формат ----------

    public static string Tokens(long n) => n switch
    {
        >= 1_000_000 => (n / 1_000_000.0).ToString("0.0", Inv) + "M",
        >= 1_000 => (n / 1_000.0).ToString("0.0", Inv) + "k",
        _ => n.ToString(Inv),
    };

    public static string Money(double v) => "$" + v.ToString(v < 0.1 && v > 0 ? "0.000" : "0.00", Inv);

    public static string TokenLine(ClaudeStats s) => $"вход {Tokens(s.Input)} · выход {Tokens(s.Output)} · кэш {Tokens(s.Cache)}";
}
