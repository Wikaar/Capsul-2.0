using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CapsulDock.Services.EWeLink;
using Xunit;

namespace CapsulDock.Tests;

public class EWeLinkApiTests
{
    [Theory]
    [InlineData("eu", "https://eu-apia.coolkit.cc")]
    [InlineData("US", "https://us-apia.coolkit.cc")]
    [InlineData("as", "https://as-apia.coolkit.cc")]
    [InlineData("cn", "https://cn-apia.coolkit.cn")]
    [InlineData("", "https://eu-apia.coolkit.cc")]
    [InlineData("evil.example/", "https://eu-apia.coolkit.cc")]
    public void ApiHostByRegion(string region, string host) => Assert.Equal(host, EWeLinkApi.ApiHost(region));

    [Fact]
    public void SignIsHmacSha256Base64()
    {
        // проверено: echo -n '{"a":1}' | openssl dgst -sha256 -hmac secret -binary | base64
        Assert.Equal("qp4uNXX11wmLbKzNeQiIw21f22M0KnO62i1qUXR6hJQ=", EWeLinkApi.Sign("{\"a\":1}", "secret"));
    }

    [Fact]
    public void LoginUrlSignsAppIdAndSeqAndEscapes()
    {
        string url = EWeLinkApi.LoginUrl("myapp", "s3cr3t", "http://127.0.0.1:47811/ewelink", "st+ate", "abcd1234", 1700000000000);
        Assert.StartsWith("https://c2ccdn.coolkit.cc/oauth/index.html?clientId=myapp&", url);
        Assert.Contains("redirectUrl=http%3A%2F%2F127.0.0.1%3A47811%2Fewelink", url);
        Assert.Contains("grantType=authorization_code", url);
        Assert.Contains("state=st%2Bate", url);
        Assert.Contains("nonce=abcd1234", url);
        Assert.Contains("seq=1700000000000", url);
        string sign = Uri.EscapeDataString(EWeLinkApi.Sign("myapp_1700000000000", "s3cr3t"));
        Assert.Contains("authorization=" + sign, url);
        Assert.DoesNotContain("s3cr3t", url); // секрет не уходит в ссылку
    }

    [Fact]
    public void NonceIsEightAlnum()
    {
        string n = EWeLinkApi.Nonce();
        Assert.Equal(8, n.Length);
        Assert.All(n, c => Assert.True(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)));
    }

    [Fact]
    public void ParseCallback()
    {
        EWeLinkApi.Callback? c = EWeLinkApi.ParseCallback("/ewelink?code=AB%2BC&region=eu&state=xyz", "/ewelink");
        Assert.NotNull(c);
        Assert.Equal("AB+C", c!.Code);
        Assert.Equal("eu", c.Region);
        Assert.Equal("xyz", c.State);
        Assert.Null(c.Error);
        Assert.Null(EWeLinkApi.ParseCallback("/favicon.ico", "/ewelink"));
        Assert.NotNull(EWeLinkApi.ParseCallback("/ewelink/?error=denied", "/ewelink"));
    }

    [Fact]
    public void StateCompare()
    {
        Assert.True(EWeLinkApi.StateMatches("abc", "abc"));
        Assert.False(EWeLinkApi.StateMatches("abd", "abc"));
        Assert.False(EWeLinkApi.StateMatches(null, "abc"));
    }

    internal static JsonNode Things() => JsonNode.Parse("""
    {
      "thingList": [
        { "itemType": 1, "index": 1, "itemData": { "name": "Свет кухня", "deviceid": "1000a", "online": true,
          "extra": { "uiid": 1 }, "params": { "switch": "on" } } },
        { "itemType": 1, "index": 2, "itemData": { "name": "Спальня", "deviceid": "1000b", "online": true,
          "params": { "switches": [ { "switch": "off", "outlet": 0 }, { "switch": "on", "outlet": 1 },
                                    { "switch": "off", "outlet": 2 }, { "switch": "off", "outlet": 3 } ] },
          "tags": { "ck_channel_name": { "0": "Люстра", "1": "Бра" } } } },
        { "itemType": 2, "index": 3, "itemData": { "name": "Чайник", "deviceid": "1000c", "online": false,
          "params": { "switch": "off" } } },
        { "itemType": 1, "index": 4, "itemData": { "name": "Датчик зал", "deviceid": "1000d", "online": true,
          "params": { "currentTemperature": "22.5", "currentHumidity": "41" } } },
        { "itemType": 1, "index": 5, "itemData": { "name": "Lamp", "deviceid": "1000e", "online": true,
          "params": { "state": "off" } } },
        { "itemType": 3, "index": 6, "itemData": { "name": "Весь свет", "id": "g1", "params": { "switch": "off" } } }
      ]
    }
    """)!;

    [Fact]
    public void ParseThingsBuildsTargets()
    {
        List<EWeLinkTarget> t = EWeLinkApi.ParseThings(Things());
        EWeLinkTarget kitchen = t.Single(x => x.Name == "Свет кухня");
        Assert.True(kitchen.On);
        Assert.Equal("switch", kitchen.Kind);

        // двухканальное (по подписям) — само устройство и два канала
        EWeLinkTarget bedroom = t.Single(x => x.Name == "Спальня");
        Assert.Equal(2, bedroom.ChannelCount);
        Assert.True(bedroom.On); // хоть один канал включён
        EWeLinkTarget lustre = t.Single(x => x.Name == "Спальня Люстра");
        Assert.Equal(0, lustre.Channel);
        Assert.False(lustre.On);
        Assert.True(t.Single(x => x.Name == "Спальня Бра").On);
        Assert.DoesNotContain(t, x => x.Name.Contains("канал 3"));

        Assert.False(t.Single(x => x.Name == "Чайник").Online);
        EWeLinkTarget sensor = t.Single(x => x.Name == "Датчик зал");
        Assert.False(sensor.Switchable);
        Assert.Equal("22,5°, влажность 41%", sensor.Reading);
        Assert.Equal("state", t.Single(x => x.Name == "Lamp").Kind);
        EWeLinkTarget group = t.Single(x => x.IsGroup);
        Assert.Equal("g1", group.DeviceId);
    }

    [Fact]
    public void PowerParams()
    {
        List<EWeLinkTarget> t = EWeLinkApi.ParseThings(Things());
        Assert.Equal("""{"type":1,"id":"1000a","params":{"switch":"off"}}""",
            EWeLinkApi.StatusBody(t.Single(x => x.Name == "Свет кухня"), false).ToJsonString());
        Assert.Equal("""{"type":1,"id":"1000b","params":{"switches":[{"switch":"on","outlet":1}]}}""",
            EWeLinkApi.StatusBody(t.Single(x => x.Name == "Спальня Бра"), true).ToJsonString());
        Assert.Equal("""{"type":1,"id":"1000b","params":{"switches":[{"switch":"off","outlet":0},{"switch":"off","outlet":1}]}}""",
            EWeLinkApi.StatusBody(t.Single(x => x.Name == "Спальня"), false).ToJsonString());
        Assert.Equal("""{"type":1,"id":"1000e","params":{"state":"on"}}""",
            EWeLinkApi.StatusBody(t.Single(x => x.Name == "Lamp"), true).ToJsonString());
        Assert.Equal("""{"type":2,"id":"g1","params":{"switch":"on"}}""",
            EWeLinkApi.StatusBody(t.Single(x => x.IsGroup), true).ToJsonString());
    }

    [Fact]
    public void ApplyUpdatesChannelsAndDevice()
    {
        List<EWeLinkTarget> t = EWeLinkApi.ParseThings(Things());
        List<EWeLinkTarget> off = EWeLinkApi.Apply(t, t.Single(x => x.Name == "Спальня Бра"), false);
        Assert.False(off.Single(x => x.Name == "Спальня Бра").On);
        Assert.False(off.Single(x => x.Name == "Спальня").On); // больше ничего не горит
        List<EWeLinkTarget> on = EWeLinkApi.Apply(t, t.Single(x => x.Name == "Спальня"), true);
        Assert.True(on.Single(x => x.Name == "Спальня Люстра").On);
        Assert.True(on.Single(x => x.Name == "Спальня Бра").On);
        Assert.True(on.Single(x => x.Name == "Свет кухня").On); // чужое не трогаем
    }
}

/// <summary>Клиент eWeLink с поддельным сервером: заголовки, подпись, обновление токена.</summary>
public class EWeLinkClientTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        public readonly List<(HttpRequestMessage req, string? body)> Seen = new();
        public Func<HttpRequestMessage, string?, string> Reply = (_, _) => """{"error":0,"data":{}}""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string? body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request, body));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Reply(request, body)) };
        }
    }

    private static string Header(HttpRequestMessage r, string name) => string.Join(",", r.Headers.GetValues(name));

    [Fact]
    public async Task ExchangeCodeSignsBodyAndStoresSession()
    {
        var h = new FakeHandler
        {
            Reply = (_, _) => """{"error":0,"data":{"accessToken":"AT1","refreshToken":"RT1","region":"eu","user":{"email":"me@example.com"}}}""",
        };
        var c = new EWeLinkClient(new HttpClient(h), "app", "secret");
        EWeLinkSession? saved = null;
        c.SessionChanged += s => saved = s;
        EWeLinkSession s = await c.ExchangeCodeAsync("CODE", "eu", "http://127.0.0.1:47811/ewelink");

        Assert.Equal(new EWeLinkSession("eu", "AT1", "RT1", "me@example.com"), s);
        Assert.Equal(s, saved);
        (HttpRequestMessage req, string? body) = h.Seen.Single();
        Assert.Equal("https://eu-apia.coolkit.cc/v2/user/oauth/token", req.RequestUri!.ToString());
        Assert.Equal("Sign " + EWeLinkApi.Sign(body!, "secret"), Header(req, "Authorization"));
        Assert.Equal("app", Header(req, "X-CK-Appid"));
        Assert.Contains("\"code\":\"CODE\"", body);
    }

    [Fact]
    public async Task ExpiredTokenIsRefreshedOnce()
    {
        int listCalls = 0;
        var h = new FakeHandler();
        h.Reply = (req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/v2/user/refresh") return """{"error":0,"data":{"at":"AT2","rt":"RT2"}}""";
            listCalls++;
            if (Header(req, "Authorization") == "Bearer AT1") return """{"error":402,"msg":"token expired"}""";
            return """{"error":0,"data":{"total":1,"thingList":[{"itemType":1,"index":1,"itemData":{"name":"Свет","deviceid":"d1","online":true,"params":{"switch":"on"}}}]}}""";
        };
        var c = new EWeLinkClient(new HttpClient(h), "app", "secret", new EWeLinkSession("us", "AT1", "RT1", ""));
        var saved = new List<EWeLinkSession?>();
        c.SessionChanged += saved.Add;

        List<EWeLinkTarget> list = await c.GetTargetsAsync();
        Assert.Equal("Свет", list.Single().Name);
        Assert.Equal(2, listCalls);
        Assert.Equal("AT2", c.Session!.AccessToken);
        Assert.Equal("RT2", saved.Single()!.RefreshToken);
        Assert.StartsWith("https://us-apia.coolkit.cc/", h.Seen[0].req.RequestUri!.ToString());
    }

    [Fact]
    public async Task RejectedRefreshSignsOut()
    {
        var h = new FakeHandler { Reply = (_, _) => """{"error":401,"msg":"bad"}""" };
        var c = new EWeLinkClient(new HttpClient(h), "app", "secret", new EWeLinkSession("eu", "AT1", "RT1", ""));
        var ex = await Assert.ThrowsAsync<EWeLinkException>(() => c.GetTargetsAsync());
        Assert.Equal(401, ex.Code);
        Assert.Null(c.Session);
    }

    [Fact]
    public async Task SetPowerPostsStatus()
    {
        var h = new FakeHandler();
        var c = new EWeLinkClient(new HttpClient(h), "app", "secret", new EWeLinkSession("eu", "AT1", "RT1", ""));
        var t = new EWeLinkTarget("d1", "Свет", true, false, null, false, "switch", 1, null);
        await c.SetPowerAsync(t, true);
        (HttpRequestMessage req, string? body) = h.Seen.Single();
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("https://eu-apia.coolkit.cc/v2/device/thing/status", req.RequestUri!.ToString());
        Assert.Equal("Bearer AT1", Header(req, "Authorization"));
        Assert.Equal("""{"type":1,"id":"d1","params":{"switch":"on"}}""", body);
    }

    [Fact]
    public async Task OfflineDeviceError()
    {
        var h = new FakeHandler { Reply = (_, _) => """{"error":4002,"msg":"offline"}""" };
        var c = new EWeLinkClient(new HttpClient(h), "app", "secret", new EWeLinkSession("eu", "AT1", "RT1", ""));
        var t = new EWeLinkTarget("d1", "Свет", true, false, null, false, "switch", 1, null);
        var ex = await Assert.ThrowsAsync<EWeLinkException>(() => c.SetPowerAsync(t, true));
        Assert.Equal(4002, ex.Code);
        Assert.Contains("не в сети", ex.Message);
    }
}
