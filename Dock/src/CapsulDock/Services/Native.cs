using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace CapsulDock.Services;

/// <summary>Вызовы Windows API, нужные доку.</summary>
internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x80;
    public const int WS_EX_APPWINDOW = 0x40000;

    public const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABM_GETSTATE = 4, ABM_SETSTATE = 10;
    public const uint ABE_BOTTOM = 3;
    public const int ABS_AUTOHIDE = 1, ABS_ALWAYSONTOP = 2;
    public const int ABN_POSCHANGED = 1, ABN_FULLSCREENAPP = 2;

    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    public const uint VK_SPACE = 0x20;

    public const int SW_RESTORE = 9, SW_SHOW = 5, SW_MINIMIZE = 6;
    public const uint MONITOR_DEFAULTTONEAREST = 2, MONITOR_DEFAULTTOPRIMARY = 1;

    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int index, int value);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool EnumDisplayDevices(string? device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);

    /// <summary>Аппаратный ID монитора на выходе [adapterDevice] (\\.\DISPLAYn) — постоянный при перенумерации выходов.</summary>
    public static string? MonitorId(string adapterDevice)
    {
        try
        {
            string? first = null;
            for (uint i = 0; i < 8; i++)
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (!EnumDisplayDevices(adapterDevice, i, ref dd, 1 /* EDD_GET_DEVICE_INTERFACE_NAME */)) break;
                if (string.IsNullOrEmpty(dd.DeviceID)) continue;
                first ??= dd.DeviceID;
                if ((dd.StateFlags & 1) != 0) return dd.DeviceID; // DISPLAY_DEVICE_ACTIVE
            }
            return first;
        }
        catch
        {
            return null;
        }
    }

    public delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    public static extern bool GetMonitorInfoEx(IntPtr monitor, ref MONITORINFOEX info);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    public static readonly IntPtr HWND_BOTTOM = new(1), HWND_TOPMOST = new(-1);
    public const int GWLP_HWNDPARENT = -8;
    public const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20;
    public const int DWMWA_CLOAKED = 14;
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);

    public static string ClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        GetClassName(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Скрыть окно из Alt+Tab и панели задач.</summary>
    public static void MakeToolWindow(IntPtr hWnd)
    {
        int ex = GetWindowLong(hWnd, GWL_EXSTYLE);
        SetWindowLong(hWnd, GWL_EXSTYLE, (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);
    }

    public static MONITORINFO PrimaryMonitor()
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY), ref mi);
        return mi;
    }

    /// <summary>
    /// На мониторе [monitor] полноэкранная программа (игра, видео): активное окно закрывает весь монитор.
    /// Рабочий стол и панель задач не считаются.
    /// </summary>
    public static bool IsFullscreenForeground(IntPtr own, RECT monitor)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == own) return false;
        string cls = ClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow") return false;
        if (!GetWindowRect(fg, out RECT r)) return false;
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST), ref mi)) return false;
        // полноэкранный режим должен быть на том же мониторе, что и док
        if (mi.rcMonitor.Left != monitor.Left || mi.rcMonitor.Top != monitor.Top) return false;
        return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top
               && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
    }

    // ---------- панель задач Windows ----------

    /// <summary>Состояние панели задач (ABS_AUTOHIDE и т. п.).</summary>
    public static int GetTaskbarState()
    {
        var abd = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = FindWindow("Shell_TrayWnd", null) };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref abd);
    }

    public static void SetTaskbarState(int state)
    {
        var abd = new APPBARDATA
        {
            cbSize = Marshal.SizeOf<APPBARDATA>(),
            hWnd = FindWindow("Shell_TrayWnd", null),
            lParam = (IntPtr)state,
        };
        SHAppBarMessage(ABM_SETSTATE, ref abd);
    }
}

/// <summary>Монитор: имя устройства, границы и рабочая область в физических пикселях, масштаб.</summary>
internal sealed record MonitorInfo(IntPtr Handle, string Device, Native.RECT Bounds, Native.RECT Work, bool Primary, int Index)
{
    /// <summary>Масштаб монитора (1.0 = 100%, 1.25 = 125%).</summary>
    public double Scale
    {
        get
        {
            try
            {
                if (Native.GetDpiForMonitor(Handle, 0, out uint dpi, out _) == 0 && dpi > 0) return dpi / 96.0;
            }
            catch
            {
                // Windows без shcore — считаем 100%
            }
            return 1.0;
        }
    }

    /// <summary>Аппаратный ID монитора (null — Windows не сообщила).</summary>
    public string? Id => Native.MonitorId(Device);

    public string Title => $"Монитор {Index}" + (Primary ? " (основной)" : "") + $" — {Bounds.Width}×{Bounds.Height}";
}

internal static class Monitors
{
    public static List<MonitorInfo> All()
    {
        var list = new List<(IntPtr h, Native.MONITORINFOEX mi)>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Native.RECT _, IntPtr _) =>
        {
            var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (Native.GetMonitorInfoEx(h, ref mi)) list.Add((h, mi));
            return true;
        }, IntPtr.Zero);
        // слева направо — как в «Параметры → Дисплей»
        return list.OrderBy(x => x.mi.rcMonitor.Left).ThenBy(x => x.mi.rcMonitor.Top)
            .Select((x, i) => new MonitorInfo(x.h, x.mi.szDevice, x.mi.rcMonitor, x.mi.rcWork, (x.mi.dwFlags & 1) != 0, i + 1))
            .ToList();
    }

    public static MonitorInfo Primary() => All().FirstOrDefault(m => m.Primary) ?? All().First();

    /// <summary>Монитор по имени устройства; если его нет (отключили) — основной.</summary>
    public static MonitorInfo ByDevice(string? device) =>
        All().FirstOrDefault(m => device != null && m.Device == device) ?? Primary();

    /// <summary>Монитор активного окна (нет активного — под курсором).</summary>
    public static MonitorInfo Active()
    {
        IntPtr fg = Native.GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            IntPtr h = Native.MonitorFromWindow(fg, 2 /* MONITOR_DEFAULTTONEAREST */);
            MonitorInfo? m = All().FirstOrDefault(x => x.Handle == h);
            if (m != null) return m;
        }
        return UnderCursor();
    }

    public static MonitorInfo UnderCursor()
    {
        Native.GetCursorPos(out Native.POINT pt);
        List<MonitorInfo> all = All();
        return all.FirstOrDefault(m => pt.X >= m.Bounds.Left && pt.X < m.Bounds.Right && pt.Y >= m.Bounds.Top && pt.Y < m.Bounds.Bottom)
               ?? all.First(m => m.Primary);
    }
}
