using Xunit;
using WikarIsland.Services;

namespace CapsulDock.Tests;

public class ReleaseAssetTests
{
    [Theory]
    [InlineData("2.1.0", "Capsul-2.0", true)]
    [InlineData("2.1.0", "Capsul-Dock", false)]
    [InlineData("2.2.0", "Capsul-2.0", false)]
    [InlineData(null, "Capsul-2.0", false)]
    public void SelectsUnifiedPackage(string? tag, string repo, bool matches)
    {
        var url = $"https://github.com/Wikaar/{repo}/releases/download/2.1.0/Capsul-2.0-2.1.0-win-x64.zip";
        Assert.Equal(matches, ReleaseAsset.Matches(tag, url));
    }
}
