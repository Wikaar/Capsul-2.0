using System;
using System.Threading;
using System.Threading.Tasks;
using Capsule.Monitor;
using Xunit;

namespace CapsulDock.Tests;

public sealed class SharedMonitorTests
{
    [Fact]
    public async Task CompleteHostSampleSkipsDriver()
    {
        var host = new SystemSnapshot(DateTimeOffset.UtcNow, 0, 100, 200, 0, 40, 0, 1024);
        var monitor = new SharedSystemMonitor(() => host, _ => throw new InvalidOperationException());
        Assert.Same(host, await monitor.CaptureAsync());
    }

    [Fact]
    public async Task ConcurrentReadersShareOneDriverQueryAndRefreshCpu()
    {
        var pending = new TaskCompletionSource<SystemSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0, cpu = 10;
        var monitor = new SharedSystemMonitor(
            () => new SystemSnapshot(DateTimeOffset.UtcNow, cpu, 10, 20),
            _ => { reads++; return pending.Task; });
        var first = monitor.CaptureAsync();
        var second = monitor.CaptureAsync();
        cpu = 20;
        pending.SetResult(new SystemSnapshot(DateTimeOffset.UtcNow, null, null, null, 65, 50, 1, 2));
        Assert.Equal(10d, (await first).CpuPercent);
        Assert.Equal(20d, (await second).CpuPercent);
        Assert.Equal(65d, (await second).GpuPercent);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task StaleHostAndMissingDriverRemainUnknown()
    {
        var monitor = new SharedSystemMonitor(() => new SystemSnapshot(DateTimeOffset.MinValue, 70, 1, 2, 0),
            _ => Task.FromResult(new SystemSnapshot(DateTimeOffset.UtcNow, null, null, null)));
        var sample = await monitor.CaptureAsync();
        Assert.Null(sample.CpuPercent);
        Assert.Null(sample.MemoryUsedBytes);
        Assert.Null(sample.GpuPercent);
    }

    [Fact]
    public async Task CancellationDoesNotPoisonNextCapture()
    {
        using var cts = new CancellationTokenSource();
        var monitor = new SharedSystemMonitor(() => null, token =>
        {
            if (token.CanBeCanceled) cts.Cancel();
            return Task.FromResult(new SystemSnapshot(DateTimeOffset.UtcNow, null, null, null,
                token.CanBeCanceled ? 10 : 80));
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => monitor.CaptureAsync(cts.Token));
        Assert.Equal(80d, (await monitor.CaptureAsync()).GpuPercent);
    }
}
