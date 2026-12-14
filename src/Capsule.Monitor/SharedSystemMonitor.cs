namespace Capsule.Monitor;

/// <summary>Reuse the host sample for UI and agent requests. Never start a second CPU sampler.</summary>
public sealed class SharedSystemMonitor(Func<SystemSnapshot?> readHost,
    Func<CancellationToken, Task<SystemSnapshot>> readGpu) : ISystemMonitor
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SystemSnapshot? _gpu;

    public static async Task<SystemSnapshot> ReadNvidiaAsync(CancellationToken token)
    {
        var gpu = await NvidiaSmiMonitor.CaptureAsync(token).ConfigureAwait(false);
        return new(DateTimeOffset.UtcNow, null, null, null, gpu.Utilization,
            gpu.TemperatureCelsius, gpu.MemoryUsedBytes, gpu.MemoryTotalBytes);
    }

    public async Task<SystemSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var host = readHost();
            if (host is null || !Fresh(host, now, 5))
                host = new(now, null, null, null);

            if (host.GpuPercent.HasValue && host.GpuTemperatureCelsius.HasValue &&
                host.GpuMemoryUsedBytes.HasValue && host.GpuMemoryTotalBytes is > 0)
                return host;

            if (_gpu is null || !Fresh(_gpu, now, 2))
            {
                var sample = await readGpu(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                _gpu = sample;
            }

            // Do not mix the memory or temperature of two different adapters.
            if (_gpu.GpuPercent is null && _gpu.GpuTemperatureCelsius is null &&
                _gpu.GpuMemoryUsedBytes is null && _gpu.GpuMemoryTotalBytes is null)
                return host;

            return host with
            {
                GpuPercent = _gpu.GpuPercent ?? host.GpuPercent,
                GpuTemperatureCelsius = _gpu.GpuTemperatureCelsius,
                GpuMemoryUsedBytes = _gpu.GpuMemoryUsedBytes,
                GpuMemoryTotalBytes = _gpu.GpuMemoryTotalBytes
            };
        }
        finally { _gate.Release(); }
    }

    private static bool Fresh(SystemSnapshot sample, DateTimeOffset now, int seconds) =>
        sample.CapturedAt <= now && now - sample.CapturedAt < TimeSpan.FromSeconds(seconds);
}
