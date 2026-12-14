using System.Linq;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class CapsLayoutTests
{
    [Fact]
    public void Default_HasWeatherSystemMusicClaude()
    {
        var d = CapsLayout.Default();
        Assert.Equal(new[] { "weather", "system", "music", "claude" }, d.Select(p => p.Kind).ToArray());
        Assert.Equal((0.03, 0.06), (d[0].X, d[0].Y));
        Assert.Equal((0.78, 0.06), (d[1].X, d[1].Y));
        Assert.Equal((0.40, 0.78), (d[2].X, d[2].Y));
        Assert.Equal((CapsLayout.ClaudeX, CapsLayout.ClaudeY), (d[3].X, d[3].Y));
    }

    [Fact]
    public void Claude_DefaultsToBottomRight()
    {
        Assert.True(CapsLayout.ClaudeX > 0.7);
        Assert.True(CapsLayout.ClaudeY > 0.7);
    }

    [Fact]
    public void Migrate_OldLayout_AddsClaudeBottomRightOnce()
    {
        var cfg = new CapsScreenConfig();
        cfg.Widgets.Clear();
        cfg.Widgets.Add(new CapsWidgetPlacement { Kind = "weather", X = 0.01, Y = 0.02 });
        Assert.True(CapsLayout.Migrate(cfg));
        var c = Assert.Single(cfg.Widgets, w => w.Kind == "claude");
        Assert.Equal((CapsLayout.ClaudeX, CapsLayout.ClaudeY), (c.X, c.Y));
        Assert.Equal((0.01, 0.02), (cfg.Widgets[0].X, cfg.Widgets[0].Y));
        Assert.Equal(CapsLayout.LayoutVersion, cfg.LayoutVersion);
        Assert.False(CapsLayout.Migrate(cfg));
    }

    [Fact]
    public void Migrate_ClaudeAlreadyPlaced_KeepsItsPlace()
    {
        var cfg = new CapsScreenConfig();
        cfg.Widgets.Clear();
        cfg.Widgets.Add(new CapsWidgetPlacement { Kind = "claude", X = 0.1, Y = 0.1 });
        Assert.True(CapsLayout.Migrate(cfg));
        var c = Assert.Single(cfg.Widgets);
        Assert.Equal((0.1, 0.1), (c.X, c.Y));
    }

    [Fact]
    public void Migrate_AfterUserRemovedClaude_DoesNotReturnIt()
    {
        var cfg = new CapsScreenConfig();
        CapsLayout.Migrate(cfg);
        CapsLayout.Remove(cfg.Widgets, "claude");
        Assert.False(CapsLayout.Migrate(cfg));
        Assert.DoesNotContain(cfg.Widgets, w => w.Kind == "claude");
    }

    [Fact]
    public void TryAdd_Duplicate_ReturnsFalse()
    {
        var d = CapsLayout.Default();
        Assert.False(CapsLayout.TryAdd(d, "music", out _));
        Assert.Equal(4, d.Count);
    }

    [Fact]
    public void TryAdd_New_PlacesInCenter()
    {
        var d = CapsLayout.Default();
        Assert.True(CapsLayout.TryAdd(d, "clock", out var p));
        Assert.Equal("clock", p.Kind);
        Assert.Equal((0.42, 0.40), (p.X, p.Y));
        Assert.Equal(5, d.Count);
    }

    [Fact]
    public void Remove_Existing_ReturnsTrue()
    {
        var d = CapsLayout.Default();
        Assert.True(CapsLayout.Remove(d, "weather"));
        Assert.DoesNotContain(d, p => p.Kind == "weather");
    }

    [Fact]
    public void Remove_Missing_ReturnsFalse()
    {
        var d = CapsLayout.Default();
        Assert.False(CapsLayout.Remove(d, "clock"));
        Assert.Equal(4, d.Count);
    }

    [Fact]
    public void Clamp_KeepsWidgetInside()
    {
        var (x, y) = CapsLayout.Clamp(0.95, -0.1, 0.2, 0.3);
        Assert.Equal(0.8, x, 9);
        Assert.Equal(0.0, y, 9);
    }

    [Fact]
    public void Clamp_WidgetLargerThanScreen_PinsToZero()
    {
        var (x, y) = CapsLayout.Clamp(0.5, 0.5, 1.4, 1.2);
        Assert.Equal(0.0, x, 9);
        Assert.Equal(0.0, y, 9);
    }
}

public class CapsDesktopWidgetsTests
{
    [Fact]
    public void ShouldHide_ModeOff_Shows() =>
        Assert.False(CapsDesktopWidgets.ShouldHide(enabled: false, monitorPresent: false, onCapsMonitor: false));

    [Fact]
    public void ShouldHide_OnCapsMonitor_Hides() =>
        Assert.True(CapsDesktopWidgets.ShouldHide(enabled: true, monitorPresent: true, onCapsMonitor: true));

    [Fact]
    public void ShouldHide_OtherMonitor_Shows() =>
        Assert.False(CapsDesktopWidgets.ShouldHide(enabled: true, monitorPresent: true, onCapsMonitor: false));

    // монитор Капс-экрана отключили или он уснул: виджеты не трогаем — иначе их перенесёт на рабочий монитор
    [Fact]
    public void ShouldHide_CapsMonitorMissing_LeavesAsIs() =>
        Assert.Null(CapsDesktopWidgets.ShouldHide(enabled: true, monitorPresent: false, onCapsMonitor: false));
}

public class CapsMonitorMatchTests
{
    private static readonly (string Device, string? Id)[] Two =
    {
        (@"\\.\DISPLAY1", "MON#GSM5B7F#A"),
        (@"\\.\DISPLAY2", "MON#DEL4321#B"),
    };

    [Fact]
    public void Find_ById_EvenIfRenumbered() =>
        // Windows перенумеровал выходы: нужный монитор теперь DISPLAY1
        Assert.Equal(@"\\.\DISPLAY1", CapsMonitorMatch.Find(Two, @"\\.\DISPLAY2", "MON#GSM5B7F#A"));

    [Fact]
    public void Find_IdMissing_ReturnsNullNotOtherMonitor() =>
        // наш монитор отключён, а его старое имя досталось рабочему — на рабочий не переезжаем
        Assert.Null(CapsMonitorMatch.Find(Two, @"\\.\DISPLAY2", "MON#ACR0001#C"));

    [Fact]
    public void Find_NoStoredId_FallsBackToDevice() =>
        Assert.Equal(@"\\.\DISPLAY2", CapsMonitorMatch.Find(Two, @"\\.\DISPLAY2", null));

    [Fact]
    public void Find_IdsUnavailable_FallsBackToDevice() =>
        Assert.Equal(@"\\.\DISPLAY2", CapsMonitorMatch.Find(new (string, string?)[] { (@"\\.\DISPLAY1", null), (@"\\.\DISPLAY2", null) },
            @"\\.\DISPLAY2", "MON#DEL4321#B"));

    [Fact]
    public void Find_NoDevice_ReturnsNull() =>
        Assert.Null(CapsMonitorMatch.Find(Two, null, null));

    [Fact]
    public void OldConfigWithCyberStyle_Loads()
    {
        var cfg = System.Text.Json.JsonSerializer.Deserialize<CapsScreenConfig>("{\"Enabled\":true,\"Style\":\"cyber\"}");
        Assert.NotNull(cfg);
        Assert.True(cfg!.Enabled);
    }
}
