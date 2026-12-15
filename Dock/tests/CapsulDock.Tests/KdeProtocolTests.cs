using System;
using System.Linq;
using CapsulDock.Services.Phone;
using Xunit;

namespace CapsulDock.Tests;

public class KdeProtocolTests
{
    private const string Me = "0123456789abcdef0123456789abcdef";
    private const string Phone = "_a1b2c3d4_e5f6_7890_abcd_ef1234567890";

    [Fact]
    public void Serialize_and_parse_round_trip()
    {
        string line = KdeProtocol.Serialize(KdeProtocol.IdentityPacket(Me, "Мой ПК", 1716));
        Assert.EndsWith("\n", line);
        Assert.DoesNotContain("\n", line.TrimEnd('\n'));
        KdePacket? p = KdeProtocol.Parse(line);
        Assert.NotNull(p);
        Assert.Equal(KdeProtocol.Identity, p!.Type);
        Assert.Equal(Me, p.Str("deviceId"));
        Assert.Equal("Мой ПК", p.Str("deviceName"));
        Assert.Equal(8, p.Long("protocolVersion"));
        Assert.Equal(1716, p.Long("tcpPort"));
        Assert.Contains("kdeconnect.notification", p.Body["incomingCapabilities"]!.AsArray().Select(x => x!.ToString()));
    }

    [Fact]
    public void Connection_identity_names_target()
    {
        KdePacket p = KdeProtocol.Parse(KdeProtocol.Serialize(KdeProtocol.IdentityPacket(Me, "ПК", targetDeviceId: Phone)))!;
        Assert.Equal(Phone, p.Str("targetDeviceId"));
        Assert.Equal(8, p.Long("targetProtocolVersion"));
        Assert.False(p.Has("tcpPort"));
    }

    [Theory]
    [InlineData("{\"type\":\"\"}")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void Parse_rejects_garbage(string line) => Assert.Null(KdeProtocol.Parse(line));

    [Fact]
    public void Device_ids()
    {
        Assert.True(KdeProtocol.IsValidDeviceId(KdeProtocol.NewDeviceId()));
        Assert.True(KdeProtocol.IsValidDeviceId(Phone));
        Assert.False(KdeProtocol.IsValidDeviceId("short"));
        Assert.False(KdeProtocol.IsValidDeviceId("0123456789abcdef0123456789abcde/"));
    }

    [Fact]
    public void Announcement_checks()
    {
        string json = "{\"id\":1,\"type\":\"kdeconnect.identity\",\"body\":{\"deviceId\":\"" + Phone +
                      "\",\"deviceName\":\"Pixel\",\"protocolVersion\":8,\"tcpPort\":1716}}";
        Assert.True(KdeProtocol.IsUsableAnnouncement(KdeProtocol.Parse(json)!, Me, out string id, out int port));
        Assert.Equal(Phone, id);
        Assert.Equal(1716, port);
        Assert.False(KdeProtocol.IsUsableAnnouncement(KdeProtocol.Parse(json.Replace(":8", ":7"))!, Me, out _, out _));
        Assert.False(KdeProtocol.IsUsableAnnouncement(KdeProtocol.Parse(json.Replace("1716", "80"))!, Me, out _, out _));
        Assert.False(KdeProtocol.IsUsableAnnouncement(KdeProtocol.Parse(json)!, Phone, out _, out _)); // своё объявление
    }

    [Fact]
    public void Pair_requests()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        KdePacket req = KdeProtocol.Parse(KdeProtocol.Serialize(KdeProtocol.PairRequest(now)))!;
        Assert.True(KdeProtocol.IsFreshPairRequest(req, now.AddSeconds(100)));
        Assert.False(KdeProtocol.IsFreshPairRequest(req, now.AddHours(2)));
        KdePacket accept = KdeProtocol.Parse(KdeProtocol.Serialize(KdeProtocol.PairAccept()))!;
        Assert.True(accept.Bool("pair"));
        Assert.False(KdeProtocol.IsFreshPairRequest(accept, now));
        Assert.False(KdeProtocol.Parse(KdeProtocol.Serialize(KdeProtocol.Unpair()))!.Bool("pair", true));
    }

    [Fact]
    public void Notifications()
    {
        KdePacket n = KdeProtocol.Parse("{\"type\":\"kdeconnect.notification\",\"body\":{\"id\":\"0|org.telegram|1\",\"appName\":\"Telegram\",\"title\":\"Мама\",\"text\":\"Позвони\",\"isClearable\":true}}")!;
        Assert.Equal(new PhoneNotification("0|org.telegram|1", "Telegram", "Мама", "Позвони"), KdeProtocol.ParseNotification(n));
        KdePacket ticker = KdeProtocol.Parse("{\"type\":\"kdeconnect.notification\",\"body\":{\"id\":\"2\",\"appName\":\"SMS\",\"ticker\":\"Банк: Код 1234\"}}")!;
        Assert.Equal(("Банк", "Код 1234"), (KdeProtocol.ParseNotification(ticker)!.Title, KdeProtocol.ParseNotification(ticker)!.Text));
        Assert.Null(KdeProtocol.ParseNotification(KdeProtocol.Parse("{\"type\":\"kdeconnect.notification\",\"body\":{\"id\":\"1\",\"isCancel\":true}}")!));
        Assert.Null(KdeProtocol.ParseNotification(KdeProtocol.Parse("{\"type\":\"kdeconnect.notification\",\"body\":{\"id\":\"1\",\"title\":\"a\",\"silent\":true}}")!));
        Assert.True(KdeProtocol.IsMuted(new[] { "telegram " }, "Telegram"));
        Assert.False(KdeProtocol.IsMuted(new[] { "WhatsApp" }, "Telegram"));
    }

    [Fact]
    public void Battery()
    {
        KdePacket b = KdeProtocol.Parse("{\"type\":\"kdeconnect.battery\",\"body\":{\"currentCharge\":76,\"isCharging\":true,\"thresholdEvent\":0}}")!;
        Assert.Equal((76, true), KdeProtocol.ParseBattery(b));
        Assert.Equal("Pixel — 76%, заряжается", KdeProtocol.BatteryText("Pixel", 76, true, true));
        Assert.Equal("Pixel — не на связи", KdeProtocol.BatteryText("Pixel", 76, true, false));
        Assert.Null(KdeProtocol.ParseBattery(KdeProtocol.Parse("{\"type\":\"kdeconnect.battery\",\"body\":{\"currentCharge\":-1}}")!));
    }

    [Fact]
    public void Share_packet_has_payload_info()
    {
        KdePacket p = KdeProtocol.Parse(KdeProtocol.Serialize(KdeProtocol.ShareFile("фото.jpg", 1234, 1739, DateTime.Now, DateTime.Now)))!;
        Assert.Equal("фото.jpg", p.Str("filename"));
        Assert.Equal(1234, p.PayloadSize);
        Assert.Equal(1739, (int)p.PayloadTransferInfo!["port"]!);
    }

    [Fact]
    public void Clean_name() => Assert.Equal("ПК Ильи", KdeProtocol.CleanName("ПК \"Ильи\"!"));
}
