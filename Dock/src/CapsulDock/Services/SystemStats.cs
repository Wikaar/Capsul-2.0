using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace CapsulDock.Services;

/// <summary>Нагрузка ПК для виджета «Система». Без прав администратора и без драйверов.</summary>
public sealed class SystemStats : IDisposable
{
    // ---------- процессор: GetSystemTimes ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint Low, High; public ulong Value => ((ulong)High << 32) | Low; }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    // ---------- память ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    // ---------- видеокарта: счётчики «GPU Engine» (как в диспетчере задач) ----------
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);

    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);

    private Capsule.Monitor.SystemSnapshot? _sample;
    public Capsule.Monitor.SystemSnapshot? Sample => System.Threading.Volatile.Read(ref _sample);

    private const uint PDH_FMT_DOUBLE = 0x200;
    private const int PDH_MORE_DATA = unchecked((int)0x800007D2);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private ulong _lastIdle, _lastTotal;
    private IntPtr _gpuQuery, _gpuCounter;
    private long _lastRx, _lastTx;
    private DateTime _lastNet;
    private MMDeviceEnumerator? _audio;

    public double Cpu { get; private set; }
    public double Ram { get; private set; }
    public double RamUsedGb { get; private set; }
    public double RamTotalGb { get; private set; }
    public double? Gpu { get; private set; }
    /// <summary>Скорость сети, байт/с.</summary>
    public double Down { get; private set; }
    public double Up { get; private set; }

    public event Action? Updated;

    public void Start()
    {
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _gpuQuery) == 0 &&
                PdhAddEnglishCounter(_gpuQuery, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _gpuCounter) == 0)
                PdhCollectQueryData(_gpuQuery);
            else
                _gpuCounter = IntPtr.Zero;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _gpuCounter = IntPtr.Zero;
        }
        _timer.Tick += OnTick;
        _timer.Start();
        Poll();
    }

    private void OnTick(object? sender, EventArgs e) => Poll();

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
        if (_gpuQuery != IntPtr.Zero) PdhCloseQuery(_gpuQuery);
        _gpuQuery = _gpuCounter = IntPtr.Zero;
        _audio?.Dispose();
        _audio = null;
    }

    private void Poll()
    {
        try
        {
            double? cpu = null;
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                ulong total = kernel.Value + user.Value; // kernel включает idle
                ulong dIdle = idle.Value - _lastIdle, dTotal = total - _lastTotal;
                if (_lastTotal != 0 && total > _lastTotal && idle.Value >= _lastIdle && dIdle <= dTotal)
                    cpu = Cpu = 100.0 * (dTotal - dIdle) / dTotal;
                _lastIdle = idle.Value;
                _lastTotal = total;
            }

            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            var valid = GlobalMemoryStatusEx(ref m) && m.ullTotalPhys > 0 && m.ullAvailPhys <= m.ullTotalPhys;
            if (valid)
            {
                Ram = m.dwMemoryLoad;
                RamTotalGb = m.ullTotalPhys / 1073741824.0;
                RamUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
            }

            Gpu = ReadGpu();
            System.Threading.Volatile.Write(ref _sample, new Capsule.Monitor.SystemSnapshot(
                DateTimeOffset.UtcNow, cpu, valid ? m.ullTotalPhys - m.ullAvailPhys : null,
                valid ? m.ullTotalPhys : null, Gpu));
            ReadNetwork();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        Updated?.Invoke();
    }

    private double? ReadGpu()
    {
        if (_gpuCounter == IntPtr.Zero) return null;
        if (PdhCollectQueryData(_gpuQuery) != 0) return null;
        uint size = 0;
        int r = PdhGetFormattedCounterArray(_gpuCounter, PDH_FMT_DOUBLE, ref size, out uint count, IntPtr.Zero);
        if (r != PDH_MORE_DATA || size == 0) return null;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_gpuCounter, PDH_FMT_DOUBLE, ref size, out count, buf) != 0) return null;
            // PDH_FMT_COUNTERVALUE_ITEM_W на x64: указатель на имя (8) + статус (4) + выравнивание (4) + double (8)
            double sum = 0;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                IntPtr item = buf + i * 24;
                uint status = (uint)Marshal.ReadInt32(item, 8);
                if (status > 1) continue;
                found = true;
                sum += BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
            }
            return found && double.IsFinite(sum) ? Math.Clamp(sum, 0, 100) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private void ReadNetwork()
    {
        long rx = 0, tx = 0;
        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(n => n.OperationalStatus == OperationalStatus.Up
                                 && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel))
        {
            try
            {
                var s = ni.GetIPv4Statistics();
                rx += s.BytesReceived;
                tx += s.BytesSent;
            }
            catch
            {
                // у некоторых виртуальных адаптеров статистики нет
            }
        }
        DateTime now = DateTime.UtcNow;
        double secs = (now - _lastNet).TotalSeconds;
        if (_lastNet != default && secs > 0 && rx >= _lastRx && tx >= _lastTx)
        {
            Down = (rx - _lastRx) / secs;
            Up = (tx - _lastTx) / secs;
        }
        _lastRx = rx;
        _lastTx = tx;
        _lastNet = now;
    }

    // ---------- громкость ----------

    private AudioEndpointVolume? Endpoint()
    {
        try
        {
            _audio ??= new MMDeviceEnumerator();
            return _audio.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).AudioEndpointVolume;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Громкость 0..100 или null, если нет устройства вывода.</summary>
    public double? Volume
    {
        get => Endpoint() is { } e ? Math.Round(e.MasterVolumeLevelScalar * 100) : null;
        set
        {
            if (value is double v && Endpoint() is { } e) e.MasterVolumeLevelScalar = (float)Math.Clamp(v / 100, 0, 1);
        }
    }

    public bool Muted
    {
        get => Endpoint()?.Mute ?? false;
        set
        {
            if (Endpoint() is { } e) e.Mute = value;
        }
    }

    public static string Speed(double bytesPerSec)
    {
        if (bytesPerSec < 1024) return $"{bytesPerSec:0} Б/с";
        if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024:0} КБ/с";
        return $"{bytesPerSec / 1048576:0.0} МБ/с";
    }
}
