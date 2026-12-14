using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CapsulDock.Services.EWeLink;

/// <summary>
/// Что можно включать: устройство eWeLink (Sonoff и т. п.) или один его канал. Каналы многоканального реле
/// с подписями из приложения eWeLink («Люстра», «Бра») — отдельные цели, чтобы их можно было назвать голосом.
/// </summary>
public sealed record EWeLinkTarget(
    string DeviceId,
    string Name,
    bool Online,
    bool IsGroup,
    /// <summary>Номер канала (outlet) для многоканальных; null — всё устройство.</summary>
    int? Channel,
    /// <summary>Включено ли сейчас; null — у устройства нет вкл/выкл (датчик) или состояние неизвестно.</summary>
    bool? On,
    /// <summary>Как устройство включается: "switch", "switches", "state" или "" (не включается).</summary>
    string Kind,
    /// <summary>Сколько каналов у устройства (для «switches»).</summary>
    int ChannelCount,
    /// <summary>Показания датчика, если есть: «22,5°, влажность 40%».</summary>
    string? Reading)
{
    public bool Switchable => Kind.Length > 0;
}

/// <summary>
/// Облачный API eWeLink v2 (CoolKit): подпись запросов, адреса регионов, ссылка на вход OAuth 2.0, разбор ответов.
/// Чистая логика без сети и без Windows — проверяется тестами. Приложение разработчика (APPID и секрет) создаётся
/// на dev.ewelink.cc; бесплатная роль Standard умеет только вход через страницу eWeLink (OAuth), без пароля в Доке.
/// </summary>
public static class EWeLinkApi
{
    public static readonly string[] Regions = { "eu", "us", "as", "cn" };

    /// <summary>Страница входа eWeLink (общая для всех регионов).</summary>
    public const string AuthPage = "https://c2ccdn.coolkit.cc/oauth/index.html";

    public static string NormalizeRegion(string? region)
    {
        string r = (region ?? "").Trim().ToLowerInvariant();
        return Regions.Contains(r) ? r : "eu";
    }

    /// <summary>Сервер API региона: https://eu-apia.coolkit.cc, для Китая — .cn.</summary>
    public static string ApiHost(string? region)
    {
        string r = NormalizeRegion(region);
        return $"https://{r}-apia.coolkit.{(r == "cn" ? "cn" : "cc")}";
    }

    /// <summary>Подпись eWeLink: HMAC-SHA256 секретом приложения, в Base64.</summary>
    public static string Sign(string message, string appSecret) =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), Encoding.UTF8.GetBytes(message)));

    /// <summary>Случайная строка из 8 латинских букв и цифр — для заголовка X-CK-Nonce и ссылки входа.</summary>
    public static string Nonce()
    {
        const string abc = "abcdefghijklmnopqrstuvwxyz0123456789";
        return new string(RandomNumberGenerator.GetItems<char>(abc, 8));
    }

    /// <summary>
    /// Ссылка на страницу входа eWeLink. После входа браузер вернётся на redirectUrl с ?code=…&amp;region=…&amp;state=….
    /// authorization — подпись строки «APPID_seq».
    /// </summary>
    public static string LoginUrl(string appId, string appSecret, string redirectUrl, string state, string nonce, long seq)
    {
        string s = seq.ToString(CultureInfo.InvariantCulture);
        var q = new (string, string)[]
        {
            ("clientId", appId),
            ("redirectUrl", redirectUrl),
            ("grantType", "authorization_code"),
            ("state", state),
            ("nonce", nonce),
            ("seq", s),
            ("authorization", Sign(appId + "_" + s, appSecret)),
        };
        return AuthPage + "?" + string.Join("&", q.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2)));
    }

    /// <summary>Что пришло на адрес возврата после входа.</summary>
    public sealed record Callback(string? Code, string? Region, string? State, string? Error);

    /// <summary>Разобрать «/ewelink?code=…&amp;region=eu&amp;state=…». null — запрос не на путь возврата (favicon и т. п.).</summary>
    public static Callback? ParseCallback(string pathAndQuery, string expectedPath)
    {
        int qi = pathAndQuery.IndexOf('?');
        string path = qi < 0 ? pathAndQuery : pathAndQuery[..qi];
        if (!string.Equals(path.TrimEnd('/'), expectedPath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) return null;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (qi >= 0)
            foreach (string pair in pathAndQuery[(qi + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                string k = Uri.UnescapeDataString((eq < 0 ? pair : pair[..eq]).Replace('+', ' '));
                string v = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
                values.TryAdd(k, v);
            }
        string? Get(string k) => values.TryGetValue(k, out string? v) && v.Length > 0 ? v : null;
        return new Callback(Get("code"), Get("region"), Get("state"), Get("error") ?? Get("errorMsg"));
    }

    /// <summary>Сравнение state без утечки по времени.</summary>
    public static bool StateMatches(string? got, string expected) =>
        got != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(got), Encoding.UTF8.GetBytes(expected));

    /// <summary>Понятное объяснение кода ошибки eWeLink.</summary>
    public static string ErrorText(int code, string? msg) => code switch
    {
        400 => "eWeLink: неверный запрос (" + msg + ")",
        401 or 402 => "eWeLink: вход истёк — войдите заново в настройках дока",
        403 => "eWeLink: нет доступа к этому устройству",
        405 => "eWeLink: код входа не подошёл — войдите ещё раз",
        406 => "eWeLink: подпись не прошла — проверьте APPID и секрет приложения",
        407 => "eWeLink: приложению разработчика это не разрешено (роль приложения на dev.ewelink.cc)",
        412 => "eWeLink: слишком много запросов, подождите пять минут",
        4002 => "устройство не в сети или не поняло команду",
        _ => $"eWeLink: ошибка {code}" + (string.IsNullOrWhiteSpace(msg) ? "" : " (" + msg + ")"),
    };

    // ---------- устройства ----------

    /// <summary>Цели из ответа GET /v2/device/thing (data.thingList): устройства, их каналы и группы.</summary>
    public static List<EWeLinkTarget> ParseThings(JsonNode? data)
    {
        var list = new List<EWeLinkTarget>();
        if (data?["thingList"] is not JsonArray things) return list;
        foreach (JsonNode? thing in things)
        {
            if (thing == null) continue;
            int type = Int(thing["itemType"]) ?? 1;
            JsonNode? item = thing["itemData"];
            if (item == null) continue;
            if (type == 3) // группа
            {
                string gid = Str(item["id"]);
                if (gid.Length == 0) continue;
                bool? gon = OnOff(item["params"]?["switch"]);
                list.Add(new EWeLinkTarget(gid, Clean(Str(item["name"]), "Группа"), true, true, null, gon, "switch", 1, null));
                continue;
            }
            string id = Str(item["deviceid"]);
            if (id.Length == 0) continue;
            string name = Clean(Str(item["name"]), id);
            bool online = item["online"]?.GetValueKind() == System.Text.Json.JsonValueKind.True;
            JsonNode? p = item["params"];
            string? reading = Reading(p);

            if (p?["switches"] is JsonArray sw && sw.Count > 0)
            {
                var states = new SortedDictionary<int, bool?>();
                foreach (JsonNode? s in sw)
                {
                    int? outlet = Int(s?["outlet"]);
                    if (outlet != null) states[outlet.Value] = OnOff(s?["switch"]);
                }
                // сколько каналов реально у устройства — по подписям, иначе по числу «switches»
                JsonObject? names = item["tags"]?["ck_channel_name"] as JsonObject;
                int count = names is { Count: > 0 } ? Math.Min(names.Count, states.Count) : states.Count;
                // всё устройство целиком — «включено», если включён хоть один канал
                bool anyOn = states.Values.Take(count).Any(v => v == true);
                list.Add(new EWeLinkTarget(id, name, online, false, null, count == 1 ? states.Values.First() : anyOn, "switches", count, reading));
                if (count > 1)
                    foreach ((int outlet, bool? on) in states.Take(count))
                    {
                        string? chName = names?[outlet.ToString(CultureInfo.InvariantCulture)]?.ToString();
                        string full = string.IsNullOrWhiteSpace(chName) ? $"{name} канал {outlet + 1}" : $"{name} {chName.Trim()}";
                        list.Add(new EWeLinkTarget(id, full, online, false, outlet, on, "switches", count, null));
                    }
            }
            else if (p?["switch"] is { } single && OnOff(single) is { } on1)
                list.Add(new EWeLinkTarget(id, name, online, false, null, on1, "switch", 1, reading));
            else if (p?["state"] is { } st && OnOff(st) is { } on2)
                list.Add(new EWeLinkTarget(id, name, online, false, null, on2, "state", 1, reading));
            else
                list.Add(new EWeLinkTarget(id, name, online, false, null, null, "", 0, reading));
        }
        return list;
    }

    /// <summary>
    /// params для POST /v2/device/thing/status. Многоканальное: один канал или все каналы сразу.
    /// </summary>
    public static JsonObject PowerParams(EWeLinkTarget t, bool on)
    {
        string v = on ? "on" : "off";
        switch (t.Kind)
        {
            case "switches":
            {
                var arr = new JsonArray();
                IEnumerable<int> outlets = t.Channel is { } ch ? new[] { ch } : Enumerable.Range(0, Math.Max(1, t.ChannelCount));
                foreach (int o in outlets) arr.Add(new JsonObject { ["switch"] = v, ["outlet"] = o });
                return new JsonObject { ["switches"] = arr };
            }
            case "state":
                return new JsonObject { ["state"] = v };
            default:
                return new JsonObject { ["switch"] = v };
        }
    }

    /// <summary>Тело запроса на включение/выключение: type 1 — устройство, 2 — группа.</summary>
    public static JsonObject StatusBody(EWeLinkTarget t, bool on) => new()
    {
        ["type"] = t.IsGroup ? 2 : 1,
        ["id"] = t.DeviceId,
        ["params"] = PowerParams(t, on),
    };

    /// <summary>Новое состояние целей после успешной команды (без повторного запроса списка).</summary>
    public static List<EWeLinkTarget> Apply(IReadOnlyList<EWeLinkTarget> all, EWeLinkTarget changed, bool on)
    {
        var result = new List<EWeLinkTarget>(all.Count);
        foreach (EWeLinkTarget t in all)
        {
            if (t.DeviceId != changed.DeviceId || !t.Switchable) { result.Add(t); continue; }
            bool affected = changed.Channel == null || t.Channel == changed.Channel || t.Channel == null;
            if (!affected) { result.Add(t); continue; }
            if (t.Channel == null && changed.Channel != null && t.ChannelCount > 1)
            {
                // всё устройство: включено, если включён хоть один канал
                bool anyOn = on || all.Any(x => x.DeviceId == t.DeviceId && x.Channel != null && x.Channel != changed.Channel && x.On == true);
                result.Add(t with { On = anyOn });
            }
            else result.Add(t with { On = on });
        }
        return result;
    }

    private static string? Reading(JsonNode? p)
    {
        if (p == null) return null;
        var parts = new List<string>();
        double? temp = Num(p["currentTemperature"]) ?? Num(p["temperature"]);
        double? hum = Num(p["currentHumidity"]) ?? Num(p["humidity"]);
        if (temp != null) parts.Add(temp.Value.ToString("0.#", CultureInfo.GetCultureInfo("ru-RU")) + "°");
        if (hum != null) parts.Add("влажность " + hum.Value.ToString("0", CultureInfo.InvariantCulture) + "%");
        return parts.Count > 0 ? string.Join(", ", parts) : null;
    }

    private static string Clean(string name, string fallback)
    {
        string n = Regex.Replace(name ?? "", @"\s+", " ").Trim();
        return n.Length > 0 ? n : fallback;
    }

    private static bool? OnOff(JsonNode? n) => n?.ToString().Trim().ToLowerInvariant() switch
    {
        "on" => true,
        "off" => false,
        _ => null,
    };

    private static string Str(JsonNode? n) => n?.ToString() ?? "";

    private static int? Int(JsonNode? n) =>
        n != null && int.TryParse(n.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;

    private static double? Num(JsonNode? n)
    {
        if (n == null) return null;
        string s = n.ToString();
        if (s is "unavailable" or "") return null;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }
}
