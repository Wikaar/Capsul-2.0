using System;
using System.IO;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class BrainRimTests
{
    // 2 кадра, 4 угла, 2 кадра/с: центр (0.1, -0.2) и (0.3, 0); радиусы 1,2,3,4 и 2,2,2,2
    private static byte[] Sample()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(2); w.Write(4); w.Write(2f);
        foreach (float v in new[] { 0.1f, -0.2f, 1f, 2f, 3f, 4f, 0.3f, 0f, 2f, 2f, 2f, 2f }) w.Write(v);
        return ms.ToArray();
    }

    [Fact]
    public void Parses_FramesAndDuration()
    {
        var rim = BrainRim.Parse(Sample())!;
        Assert.Equal(2, rim.Frames);
        Assert.Equal(1.0, rim.Duration, 6);
    }

    [Fact]
    public void Radius_InterpolatesBetweenAngles()
    {
        var rim = BrainRim.Parse(Sample())!;
        Assert.Equal(1.0, rim.Radius(0, 0), 6);
        Assert.Equal(1.5, rim.Radius(0, Math.PI / 4), 6);
        Assert.Equal(2.5, rim.Radius(0, -Math.PI / 4), 6); // между углом 3 (4.0) и 0 (1.0)
    }

    [Fact]
    public void Radius_InterpolatesBetweenFramesAndWrapsTime()
    {
        var rim = BrainRim.Parse(Sample())!;
        Assert.Equal(1.5, rim.Radius(0.25, 0), 6);   // середина между кадрами 0 и 1
        Assert.Equal(1.0, rim.Radius(1.0, 0), 6);    // время по кругу
        Assert.Equal(1.5, rim.Radius(0.75, 0), 6);   // последний кадр плавно переходит в первый
    }

    [Fact]
    public void Center_Interpolates()
    {
        var rim = BrainRim.Parse(Sample())!;
        var c = rim.Center(0.25);
        Assert.Equal(0.2, c.X, 6);
        Assert.Equal(-0.1, c.Y, 6);
    }

    [Fact]
    public void BrokenData_GivesNull()
    {
        Assert.Null(BrainRim.Parse(Array.Empty<byte>()));
        Assert.Null(BrainRim.Parse(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }));
        var cut = Sample()[..20];
        Assert.Null(BrainRim.Parse(cut));
    }

    [Fact]
    public void NaNTime_IsSafe()
    {
        var rim = BrainRim.Parse(Sample())!;
        Assert.False(double.IsNaN(rim.Radius(double.NaN, 0)));
    }
}
