using System;
using System.Threading;
using System.Threading.Tasks;
using Capsule.Core;
using Xunit;

namespace CapsulDock.Tests;

public sealed class MicrophoneCoordinatorTests
{
    [Fact]
    public void StaleReleaseCannotInterruptAnotherMode()
    {
        var mic = new MicrophoneCoordinator();
        var original = mic.Acquire("Dock");
        Assert.Throws<MicrophoneBusyException>(() => mic.Acquire("Dock"));
        original.Dispose();
        using var next = mic.Acquire("Desktop");
        original.Dispose();
        var error = Assert.Throws<MicrophoneBusyException>(() => mic.Acquire("Gemini"));
        Assert.Equal("Desktop", error.Owner);
    }

    [Fact]
    public void CompetingStartsHaveExactlyOneOwner()
    {
        var mic = new MicrophoneCoordinator();
        IDisposable? winner = null;
        int started = 0;
        Parallel.For(0, 64, i =>
        {
            try
            {
                winner = mic.Acquire(i.ToString());
                Interlocked.Increment(ref started);
            }
            catch (MicrophoneBusyException) { }
        });
        Assert.Equal(1, started);
        winner!.Dispose();
        using var next = mic.Acquire("Dock");
    }

    [Fact]
    public void FailedStartAllowsRetry()
    {
        var mic = new MicrophoneCoordinator();
        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using var attempt = mic.Acquire("Recorder");
            throw new InvalidOperationException();
        }));
        using var retry = mic.Acquire("Gemini");
    }
}
