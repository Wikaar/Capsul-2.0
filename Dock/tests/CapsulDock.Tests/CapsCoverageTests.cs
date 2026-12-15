using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class CapsCoverageTests
{
    private static readonly Rect32 Mon = new(0, 0, 1920, 1080);
    private static WinInfo W(Rect32 r, bool visible = true, bool min = false, bool cloaked = false, bool ours = false)
        => new(r, visible, min, cloaked, ours);

    [Fact]
    public void IsCovered_MaximizedOnThisMonitor_True() =>
        // развёрнутое окно Windows вылезает на несколько пикселей за край
        Assert.True(CapsCoverage.IsCovered(Mon, new[] { W(new Rect32(-8, -8, 1928, 1040)) }));

    [Fact]
    public void IsCovered_WindowOnOtherMonitor_False() =>
        Assert.False(CapsCoverage.IsCovered(Mon, new[] { W(new Rect32(1920, 0, 3840, 1080)) }));

    [Fact]
    public void IsCovered_Minimized_False() =>
        Assert.False(CapsCoverage.IsCovered(Mon, new[] { W(new Rect32(0, 0, 1920, 1080), min: true) }));

    [Fact]
    public void IsCovered_Cloaked_False() =>
        Assert.False(CapsCoverage.IsCovered(Mon, new[] { W(new Rect32(0, 0, 1920, 1080), cloaked: true) }));

    [Fact]
    public void IsCovered_Invisible_False() =>
        Assert.False(CapsCoverage.IsCovered(Mon, new[] { W(new Rect32(0, 0, 1920, 1080), visible: false) }));

    [Fact]
    public void IsCovered_OurOwnWindow_False() =>
        Assert.False(CapsCoverage.IsCovered(Mon, new[] { W(new Rect32(0, 0, 1920, 1080), ours: true) }));

    [Fact]
    public void IsCovered_HalfScreenWindow_False() =>
        Assert.False(CapsCoverage.IsCovered(Mon, new[] { W(new Rect32(0, 0, 960, 1080)) }));

    [Fact]
    public void IsCovered_SecondMonitorFullscreen_True() =>
        Assert.True(CapsCoverage.IsCovered(new Rect32(1920, 0, 4480, 1440),
            new[] { W(new Rect32(0, 0, 1920, 1080)), W(new Rect32(1920, 0, 4480, 1440)) }));
}
