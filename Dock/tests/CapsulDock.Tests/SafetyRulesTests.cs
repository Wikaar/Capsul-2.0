using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

public class SafetyRulesTests
{
    [Theory]
    [InlineData("https://example.com/page?q=1")]
    [InlineData("http://ya.ru")]
    [InlineData("mailto:me@example.com")]
    [InlineData("ms-settings:display")]
    [InlineData("steam://run/570")]
    [InlineData("spotify:track:123")]
    [InlineData("tg://resolve?domain=x")]
    public void OpensSitesAndAppLinks(string uri) => Assert.True(SafetyRules.IsSafeToOpen(uri));

    [Theory]
    [InlineData("C:\\Users\\me\\Downloads\\evil.exe")]
    [InlineData("c:evil.bat")]
    [InlineData("\\\\server\\share\\evil.exe")]
    [InlineData("//server/share/evil.exe")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("FILE://server/share/x.lnk")]
    [InlineData("ms-msdt:/id PCWDiagnostic")]
    [InlineData("search-ms:query=x&crumb=location:\\\\evil\\share")]
    [InlineData("ms-officecmd:{}")]
    [InlineData("ms-appinstaller:?source=https://evil/x.appx")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-word:ofe|u|https://evil/x.docx")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("example.com")]
    public void BlocksFilesAndDangerousSchemes(string uri) => Assert.False(SafetyRules.IsSafeToOpen(uri));

    [Fact]
    public void ParsesGitHubDigest()
    {
        string hex = new string('a', 64);
        Assert.Equal(hex, SafetyRules.ParseSha256("sha256:" + hex.ToUpperInvariant()));
        Assert.Equal(hex, SafetyRules.ParseSha256(hex));
        Assert.Null(SafetyRules.ParseSha256(null));
        Assert.Null(SafetyRules.ParseSha256("sha512:" + hex));
        Assert.Null(SafetyRules.ParseSha256("sha256:xyz"));
    }

    [Fact]
    public void ChecksFileHash()
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "capsul");
            string good = "sha256:" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
            Assert.True(SafetyRules.FileMatches(file, good));
            Assert.False(SafetyRules.FileMatches(file, "sha256:" + new string('0', 64)));
            Assert.False(SafetyRules.FileMatches(file, null)); // нет суммы — не доверяем
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void RecognizesOwnMcpElicitation()
    {
        var p = JsonNode.Parse("""{"serverName":"capsul","message":"Разрешить инструмент?"}""")!.AsObject();
        Assert.True(SafetyRules.IsOwnMcpRequest("mcpServer/elicitation/request", p, "capsul"));
        var nested = JsonNode.Parse("""{"server":{"name":"capsul"},"tool":"radio"}""")!.AsObject();
        Assert.True(SafetyRules.IsOwnMcpRequest("item/mcpToolCall/requestApproval", nested, "capsul"));
    }

    [Fact]
    public void CommandMentioningCapsulIsNotOurs()
    {
        // раньше хватало подстроки "capsul" в любом месте JSON — её могла содержать и сама команда
        var cmd = JsonNode.Parse("""{"command":["powershell","-c","capsul"],"reason":"capsul","cwd":"C:\\capsul"}""")!.AsObject();
        Assert.False(SafetyRules.IsOwnMcpRequest("item/commandExecution/requestApproval", cmd, "capsul"));
        var tricky = JsonNode.Parse("""{"command":"x","serverName":"capsul"}""")!.AsObject();
        Assert.False(SafetyRules.IsOwnMcpRequest("item/commandExecution/requestApproval", tricky, "capsul"));
        var other = JsonNode.Parse("""{"serverName":"other","message":"capsul"}""")!.AsObject();
        Assert.False(SafetyRules.IsOwnMcpRequest("mcpServer/elicitation/request", other, "capsul"));
    }

    [Fact]
    public void ComparesSecrets()
    {
        Assert.True(SafetyRules.SecretEquals("Bearer abc", "Bearer abc"));
        Assert.False(SafetyRules.SecretEquals("Bearer abd", "Bearer abc"));
        Assert.False(SafetyRules.SecretEquals(null, "Bearer abc"));
    }
}
