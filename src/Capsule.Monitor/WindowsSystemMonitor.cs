using System.Runtime.InteropServices;

namespace Capsule.Monitor;

/// <summary>
/// Windows host monitor using kernel32 APIs. CPU is sampled across two readings;
/// memory values describe physical system memory, not the Capsule process heap.
/// </summary>
public sealed class WindowsSystemMonitor : ISystemMonitor
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ulong? _previousIdle;
    private ulong? _previousKernel;
    private ulong? _previousUser;

    public async Task<SystemSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return await new BasicSystemMonitor().CaptureAsync(cancellationToken);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user))
                throw new InvalidOperationException("Windows could not read system CPU times.");

            var idleNow = ToUInt64(idle);
            var kernelNow = ToUInt64(kernel);
            var userNow = ToUInt64(user);
            double? cpu = null;

            if (_previousIdle.HasValue && _previousKernel.HasValue && _previousUser.HasValue)
            {
                var idleDelta = Delta(idleNow, _previousIdle.Value);
                var totalDelta = Delta(kernelNow, _previousKernel.Value) + Delta(userNow, _previousUser.Value);
                if (totalDelta > 0)
                    cpu = Math.Clamp(100d * (1d - (double)idleDelta / totalDelta), 0d, 100d);
            }

            _previousIdle = idleNow;
            _previousKernel = kernelNow;
            _previousUser = userNow;

            var memory = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref memory))
                throw new InvalidOperationException("Windows could not read physical memory status.");

            var total = memory.TotalPhysical;
            var available = memory.AvailablePhysical;
            var used = total >= available ? total - available : 0;
            var gpu = await NvidiaSmiMonitor.CaptureAsync(cancellationToken);
            return new SystemSnapshot(DateTimeOffset.UtcNow, cpu, (double)used, (double)total,
                gpu.Utilization, gpu.TemperatureCelsius, gpu.MemoryUsedBytes, gpu.MemoryTotalBytes);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static ulong ToUInt64(FileTime value) => ((ulong)value.High << 32) | value.Low;
    private static ulong Delta(ulong current, ulong previous) => current >= previous ? current - previous : 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}