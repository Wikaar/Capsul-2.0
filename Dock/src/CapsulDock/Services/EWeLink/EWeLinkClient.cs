using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace CapsulDock.Services.EWeLink;

/// <summary>Вход в eWeLink: регион аккаунта и токены (доступ — 30 дней, обновление — дольше).</summary>
public sealed record EWeLinkSession(string Region, string AccessToken, string RefreshToken, string Account);

/// <summary>Ошибка eWeLink с её кодом (401/402 — вход истёк, 4002 — устройство не в сети).</summary>
public sealed class EWeLinkException : Exception
{
    public int Code { get; }

    public EWeLinkException(int code, string message) : base(message) => Code = code;
}

/// <summary>
/// Запросы к облаку eWeLink v2: обмен кода входа на токены, обновление токена, список устройств, включить/выключить.
/// Без Windows и без хранения — токены отдаёт событием <see cref="SessionChanged"/>, хранит их EWeLinkService (DPAPI).
/// HttpClient подставляется снаружи — в тестах это поддельный обработчик.
/// </summary>
public sealed class EWeLinkClient
{
    private readonly HttpClient _http;
    private readonly string _appId;
    private readonly string _appSecret;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public EWeLinkClient(HttpClient http, string appId, string appSecret, EWeLinkSession? session = null)
    {
        _http = http;
        _appId = appId.Trim();
        _appSecret = appSecret.Trim();
        Session = session;
    }

    public EWeLinkSession? Session { get; private set; }

    /// <summary>Токены обновились (вход, обновление) или вход сброшен (null) — сохранить.</summary>
    public event Action<EWeLinkSession?>? SessionChanged;

    // ---------- вход ----------

    /// <summary>POST /v2/user/oauth/token: код со страницы входа → токены. Тело подписывается секретом приложения.</summary>
    public async Task<EWeLinkSession> ExchangeCodeAsync(string code, string? region, string redirectUrl, CancellationToken ct = default)
    {
        var body = new JsonObject { ["code"] = code, ["redirectUrl"] = redirectUrl, ["grantType"] = "authorization_code" };
        JsonNode data = await SignedPostAsync(EWeLinkApi.NormalizeRegion(region), "/v2/user/oauth/token", body, ct);
        string at = data["accessToken"]?.ToString() ?? data["at"]?.ToString() ?? "";
        string rt = data["refreshToken"]?.ToString() ?? data["rt"]?.ToString() ?? "";
        if (at.Length == 0 || rt.Length == 0) throw new EWeLinkException(0, "eWeLink не выдал токены входа");
        JsonNode? user = data["user"];
        string account = user?["email"]?.ToString() is { Length: > 0 } email ? email : user?["phoneNumber"]?.ToString() ?? "";
        var s = new EWeLinkSession(EWeLinkApi.NormalizeRegion(data["region"]?.ToString() ?? region), at, rt, account);
        SetSession(s);
        return s;
    }

    /// <summary>POST /v2/user/refresh: новый токен доступа по токену обновления.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        EWeLinkSession s = Session ?? throw new EWeLinkException(401, "Вход в eWeLink не выполнен");
        JsonNode data;
        try
        {
            data = await SignedPostAsync(s.Region, "/v2/user/refresh", new JsonObject { ["rt"] = s.RefreshToken }, ct);
        }
        catch (EWeLinkException ex) when (ex.Code is 401 or 402 or 403 or 10001)
        {
            SetSession(null); // обновление не приняли — нужен новый вход
            throw new EWeLinkException(401, EWeLinkApi.ErrorText(401, null));
        }
        string at = data["at"]?.ToString() ?? data["accessToken"]?.ToString() ?? "";
        string rt = data["rt"]?.ToString() ?? data["refreshToken"]?.ToString() ?? s.RefreshToken;
        if (at.Length == 0) throw new EWeLinkException(0, "eWeLink не обновил вход");
        SetSession(s with { AccessToken = at, RefreshToken = rt });
    }

    // ---------- устройства ----------

    /// <summary>Все устройства, их каналы и группы (GET /v2/device/thing, по страницам).</summary>
    public async Task<List<EWeLinkTarget>> GetTargetsAsync(CancellationToken ct = default)
    {
        var all = new JsonArray();
        long begin = -9999999;
        for (int page = 0; page < 20; page++)
        {
            string path = "/v2/device/thing?num=30&beginIndex=" + begin.ToString(CultureInfo.InvariantCulture);
            JsonNode data = await AuthorizedAsync(HttpMethod.Get, path, null, ct);
            if (data["thingList"] is not JsonArray chunk || chunk.Count == 0) break;
            JsonNode? last = null;
            foreach (JsonNode? t in chunk)
            {
                last = t;
                all.Add(t?.DeepClone());
            }
            int total = int.TryParse(data["total"]?.ToString(), out int tt) ? tt : 0;
            if (all.Count >= total || !long.TryParse(last?["index"]?.ToString(), out long idx) || idx == begin) break;
            begin = idx;
        }
        return EWeLinkApi.ParseThings(new JsonObject { ["thingList"] = all });
    }

    /// <summary>Включить или выключить устройство, его канал или группу (POST /v2/device/thing/status).</summary>
    public async Task SetPowerAsync(EWeLinkTarget target, bool on, CancellationToken ct = default)
    {
        if (!target.Switchable) throw new EWeLinkException(0, $"«{target.Name}» нельзя включить или выключить");
        await AuthorizedAsync(HttpMethod.Post, "/v2/device/thing/status", EWeLinkApi.StatusBody(target, on), ct);
    }

    // ---------- запросы ----------

    private async Task<JsonNode> AuthorizedAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            EWeLinkSession s = Session ?? throw new EWeLinkException(401, "Вход в eWeLink не выполнен — настройки дока → eWeLink");
            using var req = new HttpRequestMessage(method, EWeLinkApi.ApiHost(s.Region) + path);
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + s.AccessToken);
            req.Headers.TryAddWithoutValidation("X-CK-Appid", _appId);
            req.Headers.TryAddWithoutValidation("X-CK-Nonce", EWeLinkApi.Nonce());
            if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            try
            {
                return await SendAsync(req, ct);
            }
            catch (EWeLinkException ex) when (ex.Code is 401 or 402 && attempt == 0)
            {
                // токен доступа истёк — обновить и повторить один раз
                await RefreshOnceAsync(s, ct);
            }
        }
    }

    private async Task RefreshOnceAsync(EWeLinkSession stale, CancellationToken ct)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            if (Session is { } now && now.AccessToken != stale.AccessToken) return; // уже обновил другой запрос
            await RefreshAsync(ct);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<JsonNode> SignedPostAsync(string region, string path, JsonObject body, CancellationToken ct)
    {
        string json = body.ToJsonString();
        using var req = new HttpRequestMessage(HttpMethod.Post, EWeLinkApi.ApiHost(region) + path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("Authorization", "Sign " + EWeLinkApi.Sign(json, _appSecret));
        req.Headers.TryAddWithoutValidation("X-CK-Appid", _appId);
        req.Headers.TryAddWithoutValidation("X-CK-Nonce", EWeLinkApi.Nonce());
        return await SendAsync(req, ct);
    }

    /// <summary>Ответ eWeLink: {"error":0,"msg":"","data":{…}}. Ошибка — исключение с кодом (тело ответа в текст не попадает).</summary>
    private async Task<JsonNode> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using HttpResponseMessage res = await _http.SendAsync(req, ct);
        string text = await res.Content.ReadAsStringAsync(ct);
        JsonNode? j;
        try
        {
            j = JsonNode.Parse(text);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new EWeLinkException((int)res.StatusCode, $"eWeLink ответил не JSON (HTTP {(int)res.StatusCode})");
        }
        int code = int.TryParse(j?["error"]?.ToString(), out int e) ? e : (res.IsSuccessStatusCode ? 0 : (int)res.StatusCode);
        if (code != 0) throw new EWeLinkException(code, EWeLinkApi.ErrorText(code, j?["msg"]?.ToString()));
        return j?["data"] ?? new JsonObject();
    }

    private void SetSession(EWeLinkSession? s)
    {
        Session = s;
        SessionChanged?.Invoke(s);
    }
}
