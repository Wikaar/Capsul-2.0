using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SynologyPlugin;

public sealed record Volume(string Name, double TotalGb, double UsedGb, string Status)
{
    public double FreeGb => Math.Max(0, TotalGb - UsedGb);
    public double UsedPercent => TotalGb > 0 ? UsedGb / TotalGb * 100 : 0;
}

public sealed record Container(string Name, bool Running, string Status);

public sealed record VpnInfo(bool Available, int Connected, IReadOnlyList<string> Users, string? Note);

/// <summary>Снимок NAS: загрузка, тома, VPN, контейнеры. Каждая часть может не прочитаться — тогда в ней ошибка.</summary>
public sealed class NasSnapshot
{
    public DateTime At { get; init; } = DateTime.Now;
    public string Model { get; set; } = "";
    public int? Cpu { get; set; }
    public int? Ram { get; set; }
    public double? RxMbps { get; set; }
    public double? TxMbps { get; set; }
    public List<Volume> Volumes { get; } = new();
    public VpnInfo? Vpn { get; set; }
    public List<Container>? Containers { get; set; }
    public List<string> Errors { get; } = new();
}

/// <summary>
/// Synology DSM Web API (DSM 7): вход по логину и паролю (сессия CapsulDock), список API через SYNO.API.Info,
/// дальше — SYNO.Core.System.Utilization, SYNO.Storage.CGI.Storage, SYNO.VPNServer.*, SYNO.Docker.Container.
/// Только чтение. Учётной записи нужны права администратора (Container Manager и тома иначе не отдаются)
/// и без двухэтапной проверки — лучше завести отдельного пользователя.
/// </summary>
public sealed class SynologyClient
{
    private readonly NasSettings _s;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Dictionary<string, (string path, int max)>? _apis;
    private string? _sid;

    public SynologyClient(NasSettings settings)
    {
        _s = settings;
        var handler = new HttpClientHandler();
        // свой NAS по адресу в локальной сети часто с самоподписанным сертификатом — по галочке доверяем ему
        if (settings.TrustCertificate) handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
    }

    private string Base => _s.Url.TrimEnd('/');

    public async Task<NasSnapshot> ReadAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await EnsureLoginAsync(ct);
            var snap = new NasSnapshot();
            await Part(snap, "система", () => ReadInfoAsync(snap, ct));
            await Part(snap, "загрузка", () => ReadLoadAsync(snap, ct));
            await Part(snap, "тома", () => ReadVolumesAsync(snap, ct));
            await Part(snap, "VPN", () => ReadVpnAsync(snap, ct));
            await Part(snap, "Docker", () => ReadContainersAsync(snap, ct));
            return snap;
        }
        finally
        {
            _lock.Release();
        }
    }

    private static async Task Part(NasSnapshot snap, string name, Func<Task> read)
    {
        try
        {
            await read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            snap.Errors.Add(name + ": " + ex.Message);
        }
    }

    // ---------- вход и вызовы ----------

    private async Task EnsureLoginAsync(CancellationToken ct)
    {
        if (_sid != null) return;
        if (_s.Url.Length == 0 || _s.User.Length == 0) throw new NasException("NAS не настроен — нажмите шестерёнку в виджете Synology.");
        _apis ??= await QueryApisAsync(ct);
        JsonNode? r = await RawAsync("SYNO.API.Auth", 6, "login", new Dictionary<string, string>
        {
            ["account"] = _s.User,
            ["passwd"] = _s.Password,
            ["session"] = "CapsulDock",
            ["format"] = "sid",
        }, ct, withSid: false);
        _sid = r?["sid"]?.ToString() ?? throw new NasException("NAS не выдал сессию");
    }

    private async Task<Dictionary<string, (string, int)>> QueryApisAsync(CancellationToken ct)
    {
        string json = await _http.GetStringAsync(Base + "/webapi/query.cgi?api=SYNO.API.Info&version=1&method=query&query=all", ct);
        JsonNode? root = JsonNode.Parse(json);
        if (root?["success"]?.GetValue<bool>() != true) throw new NasException("Это не похоже на Synology DSM — проверьте адрес");
        var map = new Dictionary<string, (string, int)>();
        foreach ((string name, JsonNode? info) in root["data"] as JsonObject ?? new JsonObject())
            map[name] = (info?["path"]?.ToString() ?? "entry.cgi", (int?)info?["maxVersion"] ?? 1);
        return map;
    }

    /// <summary>Вызов API; версия — не выше той, что знает NAS. Истёкшая сессия — один раз входим заново.</summary>
    private async Task<JsonNode?> CallAsync(string api, int version, string method, Dictionary<string, string>? args, CancellationToken ct)
    {
        try
        {
            return await RawAsync(api, version, method, args, ct, withSid: true);
        }
        catch (NasException ex) when (ex.Code is 106 or 107 or 119)
        {
            _sid = null; // сессия истекла
            await EnsureLoginAsync(ct);
            return await RawAsync(api, version, method, args, ct, withSid: true);
        }
    }

    private async Task<JsonNode?> RawAsync(string api, int version, string method, Dictionary<string, string>? args, CancellationToken ct, bool withSid)
    {
        if (_apis == null || !_apis.TryGetValue(api, out (string path, int max) a)) throw new NasException("нет на этом NAS (" + api + ")", -1);
        var q = new Dictionary<string, string>
        {
            ["api"] = api,
            ["version"] = Math.Min(version, a.max).ToString(CultureInfo.InvariantCulture),
            ["method"] = method,
        };
        if (args != null) foreach ((string k, string v) in args) q[k] = v;
        if (withSid && _sid != null) q["_sid"] = _sid;
        using var form = new FormUrlEncodedContent(q);
        using HttpResponseMessage resp = await _http.PostAsync(Base + "/webapi/" + a.path, form, ct);
        string json = await resp.Content.ReadAsStringAsync(ct);
        JsonNode? root = JsonNode.Parse(json);
        if (root?["success"]?.GetValue<bool>() == true) return root["data"];
        int code = (int?)root?["error"]?["code"] ?? (int)resp.StatusCode;
        throw new NasException(Explain(api, code), code);
    }

    private static string Explain(string api, int code) => (api, code) switch
    {
        ("SYNO.API.Auth", 400) => "неверный логин или пароль",
        ("SYNO.API.Auth", 401) => "учётная запись отключена",
        ("SYNO.API.Auth", 402) => "нет прав",
        ("SYNO.API.Auth", 403 or 404 or 406) => "у учётной записи включена двухэтапная проверка — заведите отдельного пользователя без неё",
        ("SYNO.API.Auth", 407) => "адрес заблокирован после неудачных входов",
        (_, 105) => "у учётной записи нет прав (нужен администратор)",
        (_, 102 or 103) => "этого API нет на NAS",
        _ => $"ошибка DSM {code}",
    };

    // ---------- части ----------

    private async Task ReadInfoAsync(NasSnapshot snap, CancellationToken ct)
    {
        JsonNode? d = await CallAsync("SYNO.Core.System", 1, "info", null, ct);
        snap.Model = d?["model"]?.ToString() ?? "";
    }

    private async Task ReadLoadAsync(NasSnapshot snap, CancellationToken ct)
    {
        JsonNode? d = await CallAsync("SYNO.Core.System.Utilization", 1, "get", null, ct);
        if (d?["cpu"] is JsonObject cpu)
            snap.Cpu = Num(cpu["user_load"]) + Num(cpu["system_load"]) + Num(cpu["other_load"]);
        if (d?["memory"]?["real_usage"] is { } ram) snap.Ram = Num(ram);
        if (d?["network"] is JsonArray net && net.FirstOrDefault(n => n?["device"]?.ToString() == "total") is { } total)
        {
            snap.RxMbps = Num(total["rx"]) * 8 / 1_000_000.0;
            snap.TxMbps = Num(total["tx"]) * 8 / 1_000_000.0;
        }
    }

    private async Task ReadVolumesAsync(NasSnapshot snap, CancellationToken ct)
    {
        JsonNode? d = await CallAsync("SYNO.Storage.CGI.Storage", 1, "load_info", null, ct);
        foreach (JsonNode? v in d?["volumes"] as JsonArray ?? new JsonArray())
        {
            if (v == null) continue;
            string name = v["display_name"]?.ToString() is { Length: > 0 } dn ? dn : v["vol_path"]?.ToString() ?? v["id"]?.ToString() ?? "том";
            double total = Bytes(v["size"]?["total"]) / 1e9, used = Bytes(v["size"]?["used"]) / 1e9;
            snap.Volumes.Add(new Volume(name, total, used, v["status"]?.ToString() ?? ""));
        }
    }

    private async Task ReadVpnAsync(NasSnapshot snap, CancellationToken ct)
    {
        if (_apis == null || !_apis.Keys.Any(k => k.StartsWith("SYNO.VPNServer", StringComparison.Ordinal)))
        {
            snap.Vpn = new VpnInfo(false, 0, Array.Empty<string>(), "VPN Server не установлен");
            return;
        }
        JsonNode? d = await CallAsync("SYNO.VPNServer.Management.Connection", 1, "list",
            new Dictionary<string, string> { ["start"] = "0", ["limit"] = "100" }, ct);
        // список подключений — первый массив в ответе (поля в разных версиях VPN Server называются по-разному)
        JsonArray list = d as JsonArray ?? (d as JsonObject)?.Select(p => p.Value).OfType<JsonArray>().FirstOrDefault() ?? new JsonArray();
        var users = list.Select(c => c?["user"]?.ToString() ?? c?["username"]?.ToString() ?? c?["account"]?.ToString())
            .Where(u => !string.IsNullOrEmpty(u)).Select(u => u!).Distinct().ToList();
        snap.Vpn = new VpnInfo(true, list.Count, users, null);
    }

    private async Task ReadContainersAsync(NasSnapshot snap, CancellationToken ct)
    {
        JsonNode? d = await CallAsync("SYNO.Docker.Container", 1, "list",
            new Dictionary<string, string> { ["limit"] = "-1", ["offset"] = "0", ["type"] = "all" }, ct);
        var list = new List<Container>();
        foreach (JsonNode? c in d?["containers"] as JsonArray ?? new JsonArray())
        {
            if (c == null) continue;
            string name = (c["name"]?.ToString() ?? c["Names"]?[0]?.ToString() ?? "?").TrimStart('/');
            string status = c["status"]?.ToString() ?? c["State"]?["Status"]?.ToString() ?? "";
            bool running = status.Equals("running", StringComparison.OrdinalIgnoreCase) || c["State"]?["Running"]?.GetValue<bool>() == true;
            list.Add(new Container(name, running, status));
        }
        snap.Containers = list.OrderByDescending(x => x.Running).ThenBy(x => x.Name).ToList();
    }

    private static int Num(JsonNode? n) => n == null ? 0 : int.TryParse(n.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out int v) ? v : 0;

    private static double Bytes(JsonNode? n) =>
        n != null && double.TryParse(n.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double v) ? v : 0;
}

public sealed class NasException : Exception
{
    public NasException(string message, int code = 0) : base(message) => Code = code;

    public int Code { get; }
}
