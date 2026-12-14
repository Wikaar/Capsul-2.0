using System.Collections.Generic;
using System.Linq;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class OverviewLayoutTests
{
    private static readonly Box Area = new(0, 0, 1920, 1080);

    [Fact]
    public void Empty() => Assert.Empty(OverviewLayout.Arrange(new List<double>(), Area));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(12)]
    public void Tiles_InsideArea_NoOverlap_KeepAspect(int n)
    {
        var aspects = Enumerable.Range(0, n).Select(i => i % 2 == 0 ? 16 / 9.0 : 4 / 3.0).ToList();
        List<Box> boxes = OverviewLayout.Arrange(aspects, Area);
        Assert.Equal(n, boxes.Count);
        for (int i = 0; i < n; i++)
        {
            Box b = boxes[i];
            Assert.True(b.X >= 0 && b.Y >= 0 && b.X + b.W <= 1920.001 && b.Y + b.H <= 1080.001, $"box {i} outside");
            Assert.Equal(aspects[i], b.W / b.H, 3);
            for (int j = i + 1; j < n; j++)
            {
                Box c = boxes[j];
                bool overlap = b.X < c.X + c.W && c.X < b.X + b.W && b.Y < c.Y + c.H && c.Y < b.Y + b.H;
                Assert.False(overlap, $"{i} and {j} overlap");
            }
        }
    }

    [Fact]
    public void TwoWide_SideBySide()
    {
        List<Box> b = OverviewLayout.Arrange(new[] { 16 / 9.0, 16 / 9.0 }, Area);
        Assert.Equal(b[0].Y, b[1].Y, 3);
        Assert.True(b[1].X > b[0].X);
    }

    [Theory]
    [InlineData(0, 0, "tl")]
    [InlineData(1919, 0, "tr")]
    [InlineData(0, 1079, "bl")]
    [InlineData(1919, 1079, "br")]
    [InlineData(2, 2, "tl")]
    [InlineData(960, 0, null)]
    [InlineData(10, 10, null)]
    [InlineData(-1, 0, null)]
    public void CornerAt(int x, int y, string? corner) => Assert.Equal(corner, OverviewLayout.CornerAt(x, y, 0, 0, 1920, 1080));

    [Fact]
    public void CornerAt_SecondMonitor() => Assert.Equal("tl", OverviewLayout.CornerAt(1920, -200, 1920, -200, 4480, 1240));
}
