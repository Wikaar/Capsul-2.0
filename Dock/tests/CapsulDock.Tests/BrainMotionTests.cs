using System;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class BrainMotionTests
{
    private const double Frame = 0.016;

    private static void Run(BrainMotion m, double seconds, BrainPhase phase, double audio = 0, double bass = 0, double high = 0)
    {
        for (double t = 0; t < seconds; t += Frame) m.Step(Frame, phase, audio, bass, high);
    }

    [Fact]
    public void Listening_FreezesWithinFourTenths()
    {
        var m = new BrainMotion();
        Run(m, 1, BrainPhase.Idle);
        Run(m, 0.4, BrainPhase.Listening);
        Assert.True(m.Mobility <= 0.05, $"mobility {m.Mobility}");
        double before = m.Time;
        Run(m, 0.2, BrainPhase.Listening);
        Assert.True(m.Time - before < 0.002, $"time moved {m.Time - before}");
    }

    [Fact]
    public void Speaking_LouderMeansWiderAndFaster()
    {
        var loud = new BrainMotion();
        var quiet = new BrainMotion();
        Run(loud, 1, BrainPhase.Speaking, audio: 1);
        Run(quiet, 1, BrainPhase.Speaking, audio: 0);
        Assert.True(loud.Amplitude > quiet.Amplitude * 3, $"{loud.Amplitude} vs {quiet.Amplitude}");
        Assert.True(loud.Speed > 2 && quiet.Speed > 2);
    }

    [Fact]
    public void Speaking_SilenceStillMoves()
    {
        var m = new BrainMotion();
        Run(m, 1, BrainPhase.Speaking, audio: 0);
        Assert.True(m.Amplitude >= 0.025);
        Assert.True(m.Mobility > 0.9);
    }

    [Fact]
    public void Idle_IsSlow()
    {
        var m = new BrainMotion();
        Run(m, 2, BrainPhase.Idle);
        Assert.True(m.Speed < 0.4);
        Assert.True(m.Amplitude < 0.08);
    }

    [Fact]
    public void Step_ClampsHugeDt()
    {
        var m = new BrainMotion();
        m.Step(600, BrainPhase.Idle, 0, 0, 0);
        Assert.True(m.Time < 0.1);
        Assert.False(double.IsNaN(m.Amplitude) || double.IsNaN(m.Glow) || double.IsNaN(m.Time));
    }

    [Fact]
    public void PhaseSwitch_IsSmooth()
    {
        var m = new BrainMotion();
        Run(m, 2, BrainPhase.Idle);
        double before = m.Amplitude;
        m.Step(Frame, BrainPhase.Speaking, 1, 1, 1);
        Assert.True(Math.Abs(m.Amplitude - before) <= 0.02);
    }

    [Fact]
    public void Offset_StaysInRangeAndIsContinuous()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var prev = BrainMotion.Offset(seed, 0);
            for (double t = 0.01; t <= 50; t += 0.01)
            {
                var o = BrainMotion.Offset(seed, t);
                Assert.InRange(o.X, -1, 1);
                Assert.InRange(o.Y, -1, 1);
                Assert.True(Math.Abs(o.X - prev.X) < 0.05 && Math.Abs(o.Y - prev.Y) < 0.05);
                prev = o;
            }
        }
    }

    [Fact]
    public void CometDelay_Between20And60()
    {
        var rng = new Random(1);
        for (int i = 0; i < 1000; i++) Assert.InRange(BrainMotion.NextCometDelay(rng), 20, 60);
    }

    [Fact]
    public void Flashes_OnlyWhileSpeakingWithVoice()
    {
        var f = new BrainFlashes(150, new Random(3));
        for (int i = 0; i < 120; i++) f.Step(Frame, speaking: false, audio: 1);
        for (int i = 0; i < 150; i++) Assert.Equal(0, f[i]);
        for (int i = 0; i < 120; i++) f.Step(Frame, speaking: true, audio: 0);
        for (int i = 0; i < 150; i++) Assert.Equal(0, f[i]);
        int lit = 0;
        for (int i = 0; i < 60; i++) f.Step(Frame, speaking: true, audio: 1);
        for (int i = 0; i < 150; i++) if (f[i] > 0.1) lit++;
        Assert.InRange(lit, 5, 140);
    }

    [Fact]
    public void Flashes_FadeWithinHalfSecond()
    {
        var f = new BrainFlashes(150, new Random(3));
        for (int i = 0; i < 60; i++) f.Step(Frame, speaking: true, audio: 1);
        for (int i = 0; i < 40; i++) f.Step(Frame, speaking: false, audio: 0);
        for (int i = 0; i < 150; i++) Assert.True(f[i] < 0.1, $"{i}: {f[i]}");
    }
}
