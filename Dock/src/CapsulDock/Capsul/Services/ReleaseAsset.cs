using System;

namespace WikarIsland.Services;

internal static class ReleaseAsset
{
    internal static bool Matches(string? tag, string? url) =>
        tag is not null && Version.TryParse(tag.TrimStart('v', 'V'), out var version) &&
        version.Major >= 2 &&
        url == $"https://github.com/Wikaar/Capsul-2.0/releases/download/{tag}/Capsul-2.0-{version}-win-x64.zip";
}
