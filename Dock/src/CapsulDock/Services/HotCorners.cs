using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using CapsulDock.Views;

namespace CapsulDock.Services;

/// <summary>
/// Активные углы: курсор задержался в углу монитора — выполняется выбранное действие
/// (Launchpad, Капс-экран, показать рабочий стол, обзор окон). Не срабатывают, пока зажата кнопка мыши
/// (перетаскивание) и когда на мониторе полноэкранная игра или видео.
/// </summary>
internal static class HotCorners
{
    public static readonly (string Id, string Name)[] Actions =
    {
        ("none", "Ничего"),
        ("launchpad", "Launchpad"),
        ("caps", "Капс-экран"),
        ("desktop", "Показать рабочий стол"),
        ("overview", "Обзор окон"),
    };

    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private static string? _corner;      // угол (монитор|угол), в котором сейчас курсор
    private static DateTime _since;
    private static bool _fired;          // уже сработал — ждём, пока курсор уйдёт из угла
    private static List<MonitorInfo> _monitors = new();
    private static DateTime _monitorsAt;

    /// <summary>Включить или выключить по настройкам.</summary>
    public static void Apply()
    {
        Timer.Tick -= Tick;
        bool any = App.Config.HotCornersEnabled && App.Config.HotCorners.Values.Any(a => a != "none");
        if (!any)
        {
            Timer.Stop();
            return;
        }
        Timer.Tick += Tick;
        Timer.Start();
    }

    public static string Key(string device, string corner) => device + "|" + corner;

    private static void Tick(object? sender, EventArgs e)
    {
        if (!Native.GetCursorPos(out Native.POINT pt)) return;
        if ((DateTime.Now - _monitorsAt).TotalSeconds > 5)
        {
            _monitors = Monitors.All();
            _monitorsAt = DateTime.Now;
        }
        string? hit = null;
        MonitorInfo? monitor = null;
        foreach (MonitorInfo m in _monitors)
        {
            string? c = OverviewLayout.CornerAt(pt.X, pt.Y, m.Bounds.Left, m.Bounds.Top, m.Bounds.Right, m.Bounds.Bottom, 3);
            if (c == null) continue;
            hit = Key(m.Device, c);
            monitor = m;
            break;
        }
        if (hit == null || hit != _corner)
        {
            // ушёл из угла (или в другой угол) — можно сработать снова
            _corner = hit;
            _since = DateTime.Now;
            _fired = false;
            return;
        }
        if (_fired || monitor == null) return;
        if ((DateTime.Now - _since).TotalMilliseconds < App.Config.HotCornerDelay) return;
        _fired = true;
        if (!App.Config.HotCorners.TryGetValue(hit, out string? action) || action == "none") return;
        // перетаскивают окно или файл — угол не трогаем
        if ((GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0) return;
        // полноэкранная игра или видео на этом мониторе
        if (Native.IsFullscreenForeground(IntPtr.Zero, monitor.Bounds)) return;
        if (WikarIsland.App.Game?.Active == true) return;
        Run(action, monitor);
    }

    public static void Run(string action, MonitorInfo monitor)
    {
        try
        {
            switch (action)
            {
                case "launchpad":
                    App.ToggleLaunchpad();
                    break;
                case "overview":
                    WindowOverview.Toggle(monitor);
                    break;
                case "desktop":
                    ToggleDesktop();
                    break;
                case "caps":
                    CapsScreen();
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Показать рабочий стол (как Win+D; повтор — вернуть окна).</summary>
    public static void ToggleDesktop()
    {
        Type? t = Type.GetTypeFromProgID("Shell.Application");
        if (t == null) return;
        dynamic shell = Activator.CreateInstance(t)!;
        try { shell.ToggleDesktop(); }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
    }

    private static List<IntPtr>? _hiddenForCaps;

    /// <summary>
    /// Капс-экран: если он включён — свернуть окна на его мониторе, чтобы его было видно (повтор — вернуть окна).
    /// Если не включён — открыть окно ядра Капсулы.
    /// </summary>
    private static void CapsScreen()
    {
        Native.RECT? bounds = CapsScreenWindow.ScreenBounds();
        if (bounds is not Native.RECT b)
        {
            if (WikarIsland.App.Started) WikarIsland.Views.NeuralCoreWindow.Open();
            return;
        }
        if (_hiddenForCaps is { Count: > 0 } hidden)
        {
            foreach (IntPtr h in hidden) Native.ShowWindow(h, 9 /* SW_RESTORE */);
            _hiddenForCaps = null;
            return;
        }
        MonitorInfo? m = Monitors.All().FirstOrDefault(x => x.Bounds.Left == b.Left && x.Bounds.Top == b.Top);
        if (m == null) return;
        _hiddenForCaps = new List<IntPtr>();
        foreach (WikarIsland.Services.OpenWindow w in WikarIsland.Services.WindowControl.All())
        {
            if (Native.IsIconic(w.Handle) || Native.MonitorFromWindow(w.Handle, 2) != m.Handle) continue;
            Native.ShowWindow(w.Handle, 6 /* SW_MINIMIZE */);
            _hiddenForCaps.Add(w.Handle);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
