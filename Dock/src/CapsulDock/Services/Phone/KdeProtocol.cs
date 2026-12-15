using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CapsulDock.Services.Phone;

/// <summary>Пакет KDE Connect: одна строка JSON, в конце — перевод строки.</summary>
public sealed record KdePacket(string Type, JsonObject Body, long PayloadSize = 0, JsonObject? PayloadTransferInfo = null)
{
    public string? Str(string key) => Body[key] is JsonValue v && v.TryGetValue(out string? s) ? s : Body[key]?.ToString();

    public bool Bool(string key, bool fallback = false) =>
        Body[key] is JsonValue v && v.TryGetValue(out bool b) ? b : fallback;

    public long Long(string key, long fallback = 0)
    {
        if (Body[key] is not JsonValue v) return fallback;
        if (v.TryGetValue(out long l)) return l;
        if (v.TryGetValue(out double d)) return (long)d;
        if (v.TryGetValue(out string? s) && long.TryParse(s, out l)) return l;
        return fallback;
    }

    public bool Has(string key) => Body.ContainsKey(key);
}

/// <summary>
/// Протокол KDE Connect (версия 8): пакеты, личность устройства, сопряжение, уведомления, батарея.
/// Чистая логика без сети и шифрования — проверяется тестами.
/// </summary>
public static class KdeProtocol
{
    public const int ProtocolVersion = 8;
    public const int UdpPort = 1716;
    public const int MinTcpPort = 1716, MaxTcpPort = 1764;
    public const int MinPayloadPort = 1739, MaxPayloadPort = 1764;
    /// <summary>Столько секунд ждём ответа на запрос сопряжения (как в KDE Connect).</summary>
    public const int PairTimeoutSeconds = 30;
    /// <summary>Разница часов, при которой запрос сопряжения ещё принимаем.</summary>
    public const int AllowedClockSkewSeconds = 1800;

    public const string Identity = "kdeconnect.identity";
    public const string Pair = "kdeconnect.pair";
    public const string Ping = "kdeconnect.ping";
    public const string Notification = "kdeconnect.notification";
    public const string NotificationRequest = "kdeconnect.notification.request";
    public const string Battery = "kdeconnect.battery";
    public const string BatteryRequest = "kdeconnect.battery.request";
    public const string FindMyPhone = "kdeconnect.findmyphone.request";
    public const string Share = "kdeconnect.share.request";

    /// <summary>Что мы принимаем от телефона.</summary>
    public static readonly string[] Incoming = { Ping, Notification, Battery };
    /// <summary>Что мы умеем посылать телефону.</summary>
    public static readonly string[] Outgoing = { Ping, NotificationRequest, BatteryRequest, FindMyPhone, Share };

    private static readonly Regex DeviceIdRegex = new("^[a-zA-Z0-9_-]{32,38}$", RegexOptions.Compiled);

    public static bool IsValidDeviceId(string? id) => id != null && DeviceIdRegex.IsMatch(id);

    /// <summary>Новый id компьютера: 32 шестнадцатеричных символа (как у KDE Connect 8).</summary>
    public static string NewDeviceId() => Guid.NewGuid().ToString("N");

    public static string Serialize(KdePacket p)
    {
        var o = new JsonObject
        {
            ["id"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["type"] = p.Type,
            ["body"] = p.Body.DeepClone(),
        };
        if (p.PayloadTransferInfo != null)
        {
            o["payloadSize"] = p.PayloadSize;
            o["payloadTransferInfo"] = p.PayloadTransferInfo.DeepClone();
        }
        return o.ToJsonString() + "\n";
    }

    /// <summary>Разобрать строку пакета. null — не JSON или нет типа.</summary>
    public static KdePacket? Parse(string line)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject o) return null;
            string type = o["type"]?.ToString() ?? "";
            if (type.Length == 0) return null;
            var body = o["body"] as JsonObject ?? new JsonObject();
            long size = o["payloadSize"] is JsonValue v && v.TryGetValue(out long s) ? s : 0;
            return new KdePacket(type, (JsonObject)body.DeepClone(), size, o["payloadTransferInfo"]?.DeepClone() as JsonObject);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Полная личность (по шифрованному каналу и в UDP-объявлении: лишние поля старым версиям не мешают).</summary>
    public static KdePacket IdentityPacket(string deviceId, string name, int? tcpPort = null, string? targetDeviceId = null)
    {
        var body = new JsonObject
        {
            ["deviceId"] = deviceId,
            ["deviceName"] = CleanName(name),
            ["deviceType"] = "desktop",
            ["protocolVersion"] = ProtocolVersion,
            ["incomingCapabilities"] = new JsonArray(Incoming.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
            ["outgoingCapabilities"] = new JsonArray(Outgoing.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
        };
        if (tcpPort != null) body["tcpPort"] = tcpPort.Value;
        if (targetDeviceId != null)
        {
            body["targetDeviceId"] = targetDeviceId;
            body["targetProtocolVersion"] = ProtocolVersion;
        }
        return new KdePacket(Identity, body);
    }

    /// <summary>Имя без символов, которые KDE Connect вырезает (кавычки, знаки препинания, скобки).</summary>
    public static string CleanName(string name)
    {
        string n = Regex.Replace(name ?? "", "[\"',;:.!?()\\[\\]<>]", "").Trim();
        if (n.Length > 32) n = n[..32].Trim();
        return n.Length > 0 ? n : "Capsul Dock";
    }

    /// <summary>Объявление устройства в сети годится: личность, правильный id, версия 8+, порт в диапазоне.</summary>
    public static bool IsUsableAnnouncement(KdePacket p, string myId, out string deviceId, out int port)
    {
        deviceId = p.Str("deviceId") ?? "";
        port = (int)p.Long("tcpPort");
        return p.Type == Identity && IsValidDeviceId(deviceId) && deviceId != myId
               && p.Long("protocolVersion") >= ProtocolVersion && port >= MinTcpPort && port <= MaxTcpPort;
    }

    public static KdePacket PairRequest(DateTimeOffset now) =>
        new(Pair, new JsonObject { ["pair"] = true, ["timestamp"] = now.ToUnixTimeSeconds() });

    public static KdePacket PairAccept() => new(Pair, new JsonObject { ["pair"] = true });

    public static KdePacket Unpair() => new(Pair, new JsonObject { ["pair"] = false });

    /// <summary>Входящий запрос сопряжения (с отметкой времени) и часы не слишком расходятся.</summary>
    public static bool IsFreshPairRequest(KdePacket p, DateTimeOffset now) =>
        p.Type == Pair && p.Bool("pair") && p.Has("timestamp")
        && Math.Abs(p.Long("timestamp", long.MinValue / 2) - now.ToUnixTimeSeconds()) <= AllowedClockSkewSeconds;

    public static KdePacket Request(string type) => new(type, new JsonObject { ["request"] = true });

    public static KdePacket FindPhone() => new(FindMyPhone, new JsonObject());

    public static KdePacket ShareFile(string fileName, long size, int port, DateTime created, DateTime modified) =>
        new(Share, new JsonObject
        {
            ["filename"] = fileName,
            ["creationTime"] = new DateTimeOffset(created).ToUnixTimeMilliseconds(),
            ["lastModified"] = new DateTimeOffset(modified).ToUnixTimeMilliseconds(),
            ["open"] = false,
            ["numberOfFiles"] = 1,
            ["totalPayloadSize"] = size,
        }, size, new JsonObject { ["port"] = port });

    /// <summary>Уведомление телефона для показа. null — удаление, «тихое» старое или пустое.</summary>
    public static PhoneNotification? ParseNotification(KdePacket p)
    {
        if (p.Type != Notification || p.Bool("isCancel") || p.Bool("silent")) return null;
        string app = (p.Str("appName") ?? "").Trim();
        string title = (p.Str("title") ?? "").Trim();
        string text = (p.Str("text") ?? "").Trim();
        if (title.Length == 0 && text.Length == 0)
        {
            // старые версии присылают только ticker: «Заголовок: текст»
            string ticker = (p.Str("ticker") ?? "").Trim();
            int colon = ticker.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0)
            {
                title = ticker[..colon];
                text = ticker[(colon + 2)..];
            }
            else text = ticker;
        }
        if (title.Length == 0 && text.Length == 0) return null;
        return new PhoneNotification(p.Str("id") ?? "", app.Length > 0 ? app : "Телефон", title, text);
    }

    /// <summary>Заряд телефона: (проценты, заряжается). null — не пакет батареи.</summary>
    public static (int Charge, bool Charging)? ParseBattery(KdePacket p)
    {
        if (p.Type != Battery) return null;
        int charge = (int)p.Long("currentCharge", -1);
        if (charge < 0 || charge > 100) return null;
        return (charge, p.Bool("isCharging"));
    }

    /// <summary>Подсказка для значка телефона: «Pixel 8 — 76%, заряжается».</summary>
    public static string BatteryText(string phone, int? charge, bool charging, bool connected)
    {
        if (!connected) return $"{phone} — не на связи";
        if (charge == null) return phone;
        return $"{phone} — {charge}%" + (charging ? ", заряжается" : "");
    }

    /// <summary>Приложение в списке выключенных (сравнение без регистра).</summary>
    public static bool IsMuted(IEnumerable<string> muted, string app) =>
        muted.Any(m => string.Equals(m.Trim(), app.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Уведомление с телефона.</summary>
public sealed record PhoneNotification(string Id, string App, string Title, string Text);
