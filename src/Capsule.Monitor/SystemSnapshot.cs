namespace Capsule.Monitor;

public sealed record SystemSnapshot(DateTimeOffset CapturedAt, double? CpuPercent, double? MemoryUsedBytes,
    double? MemoryTotalBytes, double? GpuPercent = null, double? GpuTemperatureCelsius = null,
    double? GpuMemoryUsedBytes = null, double? GpuMemoryTotalBytes = null);

public interface ISystemMonitor
{
    Task<SystemSnapshot> CaptureAsync(CancellationToken cancellationToken = default);
}

/// <summary>Portable baseline monitor. Windows performance-counter adapters can replace this later.</summary>
public sealed class BasicSystemMonitor : ISystemMonitor
{
    public Task<SystemSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var info = GC.GetGCMemoryInfo();
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var used = GC.GetTotalMemory(false);
        var total = info.TotalAvailableMemoryBytes;
        return Task.FromResult(new SystemSnapshot(DateTimeOffset.UtcNow, null, used, total));
    }
}
