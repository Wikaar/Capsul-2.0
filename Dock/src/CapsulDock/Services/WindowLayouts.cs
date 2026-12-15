using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using WikarIsland.Services;

namespace CapsulDock.Services;

/// <summary>
/// Раскладки окон: запустить нужные программы и расставить их окна по мониторам и частям экрана,
/// а также запомнить текущее расположение окон.
/// </summary>
internal static class WindowLayouts
{
    private const int SW_RESTORE = 9, SW_MAXIMIZE = 3;
    private const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private static bool _busy;

    /// <summary>Расставить окна раскладки. Возвращает, что сказать (пусто — всё получилось).</summary>
    public static async Task<string> ApplyAsync(WindowLayout layout)
    {
        if (_busy) return "Уже раскладываю окна, сэр.";
        _busy = true;
        try
        {
            var missing = new List<string>();
            var used = new HashSet<IntPtr>();
            // сначала запускаем всё, чего нет, — потом ждём окна (программы стартуют параллельно)
            var launched = new List<LayoutSlot>();
            foreach (LayoutSlot slot in layout.Slots)
            {
                if (FindWindow(slot, used) != IntPtr.Zero) continue;
                if (slot.Launch && slot.Path.Length > 0)
                {
                    Application.Current.Dispatcher.Invoke(() => Launcher.Launch(new AppItem { Path = slot.Path, Name = slot.Name }));
                    launched.Add(slot);
                }
            }
            foreach (LayoutSlot slot in layout.Slots)
            {
                IntPtr hwnd = FindWindow(slot, used);
                if (hwnd == IntPtr.Zero && launched.Contains(slot))
                {
                    // ждём окно до 20 секунд
                    for (int i = 0; i < 40 && hwnd == IntPtr.Zero; i++)
                    {
                        await Task.Delay(500);
                        hwnd = FindWindow(slot, used);
                    }
                    if (hwnd != IntPtr.Zero) await Task.Delay(400); // окно ещё расставляет себя само
                }
                if (hwnd == IntPtr.Zero)
                {
                    missing.Add(slot.Name.Length > 0 ? slot.Name : slot.Process);
                    continue;
                }
                used.Add(hwnd);
                Move(hwnd, slot);
            }
            Log.Write($"раскладка «{layout.Name}»: {layout.Slots.Count - missing.Count} из {layout.Slots.Count}");
            return missing.Count == 0 ? "" : $"Разложила, но не нашла окно: {string.Join(", ", missing)}.";
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return "Не получилось разложить окна, сэр.";
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Самое верхнее окно процесса слота, ещё не занятое другим слотом.</summary>
    private static IntPtr FindWindow(LayoutSlot slot, HashSet<IntPtr> used)
    {
        string process = slot.Process.Length > 0 ? slot.Process : ProcessFromPath(slot.Path);
        if (process.Length == 0) return IntPtr.Zero;
        return WindowControl.All()
            .Where(w => w.ProcessName.Equals(process, StringComparison.OrdinalIgnoreCase) && !used.Contains(w.Handle))
            .Select(w => w.Handle)
            .FirstOrDefault();
    }

    /// <summary>Имя процесса по пути к .exe или к ярлыку на .exe.</summary>
    public static string ProcessFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            string target = ShellLink.Target(path);
            return target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(target) : "";
        }
        catch
        {
            return "";
        }
    }

    private static void Move(IntPtr hwnd, LayoutSlot slot)
    {
        MonitorInfo m = Monitors.All().FirstOrDefault(x => slot.Monitor.Length > 0 && x.Device == slot.Monitor)
                        ?? Monitors.All().FirstOrDefault(x => x.Index == slot.MonitorIndex)
                        ?? Monitors.Primary();
        Native.RECT work = m.Work;
        ShowWindow(hwnd, SW_RESTORE);
        var (x, y, w, h) = LayoutRules.Place(slot.Area, new Frac(slot.X, slot.Y, slot.W, slot.H), work.Left, work.Top, work.Width, work.Height);
        if (slot.Area == "full")
        {
            // переносим на нужный монитор и разворачиваем — так окно занимает экран честно, без рамок
            SetWindowPos(hwnd, IntPtr.Zero, x + 40, y + 40, Math.Max(200, w - 80), Math.Max(200, h - 80), SWP_NOZORDER | SWP_NOACTIVATE);
            ShowWindow(hwnd, SW_MAXIMIZE);
            return;
        }
        // дважды: после переезда на монитор с другим масштабом окно меняет свои рамки
        for (int i = 0; i < 2; i++)
        {
            var (l, t, r, b) = Borders(hwnd);
            SetWindowPos(hwnd, IntPtr.Zero, x - l, y - t, w + l + r, h + t + b, SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }

    /// <summary>Невидимые рамки окна Windows 10/11 (тень), которые входят в GetWindowRect.</summary>
    private static (int L, int T, int R, int B) Borders(IntPtr hwnd)
    {
        if (!Native.GetWindowRect(hwnd, out Native.RECT win)) return (0, 0, 0, 0);
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT frame, Marshal.SizeOf<Native.RECT>()) != 0)
            return (0, 0, 0, 0);
        int l = Math.Max(0, frame.Left - win.Left), t = Math.Max(0, frame.Top - win.Top);
        int r = Math.Max(0, win.Right - frame.Right), b = Math.Max(0, win.Bottom - frame.Bottom);
        return l > 20 || t > 20 || r > 20 || b > 20 ? (0, 0, 0, 0) : (l, t, r, b);
    }

    /// <summary>Текущая раскладка: по одному (верхнему) окну каждой программы на каждом мониторе, кроме свёрнутых.</summary>
    public static WindowLayout Capture(string name)
    {
        var layout = new WindowLayout { Name = name };
        List<MonitorInfo> monitors = Monitors.All();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (OpenWindow w in WindowControl.All())
        {
            if (Native.IsIconic(w.Handle)) continue;
            if (w.ProcessName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) continue; // приложения Store не различить по процессу
            if (!seen.Add(w.ProcessName)) continue;
            IntPtr hm = Native.MonitorFromWindow(w.Handle, 2);
            MonitorInfo m = monitors.FirstOrDefault(x => x.Handle == hm) ?? monitors.First(x => x.Primary);
            string area;
            Frac f;
            if (IsZoomed(w.Handle))
            {
                area = "full";
                f = new Frac(0, 0, 1, 1);
            }
            else
            {
                if (DwmGetWindowAttribute(w.Handle, DWMWA_EXTENDED_FRAME_BOUNDS, out Native.RECT r, Marshal.SizeOf<Native.RECT>()) != 0
                    && !Native.GetWindowRect(w.Handle, out r)) continue;
                (area, f) = LayoutRules.Detect(r.Left, r.Top, r.Width, r.Height, m.Work.Left, m.Work.Top, m.Work.Width, m.Work.Height);
            }
            string path = ExePath(w.ProcessId);
            layout.Slots.Add(new LayoutSlot
            {
                Path = path,
                Process = w.ProcessName,
                Name = w.Product.Length > 0 ? w.Product : w.ProcessName,
                Launch = path.Length > 0 && !w.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase),
                Monitor = m.Device,
                MonitorIndex = m.Index,
                Area = area,
                X = f.X,
                Y = f.Y,
                W = f.W,
                H = f.H,
            });
        }
        return layout;
    }

    /// <summary>Путь к exe процесса (работает и для чужих процессов без прав администратора).</summary>
    public static string ExePath(int pid) => WikarIsland.Services.ProcessPaths.Of(pid) ?? "";

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out Native.RECT value, int size);
}
