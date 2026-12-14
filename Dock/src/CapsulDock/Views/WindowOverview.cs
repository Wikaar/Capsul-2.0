using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CapsulDock.Services;
using WikarIsland.Services;

namespace CapsulDock.Views;

/// <summary>
/// Обзор окон (как Mission Control): все окна монитора плиткой с живыми миниатюрами DWM.
/// Клик — перейти к окну, средняя кнопка — закрыть окно, Esc или клик по пустому месту — выйти.
/// </summary>
internal sealed class WindowOverview : Window
{
    private static WindowOverview? _current;

    private sealed class Tile
    {
        public OpenWindow Window = null!;
        public Border Frame = null!;
        public Box Box;
        public IntPtr Thumb;
    }

    private readonly MonitorInfo _monitor;
    private readonly Canvas _canvas = new();
    private readonly List<Tile> _tiles = new();
    private readonly Image _background = new() { Stretch = Stretch.Fill };
    private IntPtr _hwnd;
    private bool _closing;

    /// <summary>Открыть обзор на мониторе (null — монитор активного окна) или закрыть открытый.</summary>
    public static void Toggle(MonitorInfo? monitor = null)
    {
        if (_current != null)
        {
            _current.CloseQuietly();
            return;
        }
        _current = new WindowOverview(monitor ?? Monitors.Active());
        _current.Open();
    }

    private WindowOverview(MonitorInfo monitor)
    {
        _monitor = monitor;
        Title = "Обзор окон";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        // без AllowsTransparency: живые миниатюры DWM не рисуются в «прозрачных» (layered) окнах
        Background = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x18));
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        Foreground = (Brush)Application.Current.Resources["TextBrush"];

        var root = new Grid();
        root.Children.Add(_background);
        root.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(150, 8, 8, 14)) });
        root.Children.Add(_canvas);
        Content = root;

        root.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == _canvas || e.OriginalSource is Image or Border { Child: null }) CloseQuietly();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseQuietly();
            }
        };
        Deactivated += (_, _) => CloseQuietly();
        Closed += (_, _) =>
        {
            foreach (Tile t in _tiles) Unregister(t);
            if (_current == this) _current = null;
        };
        SizeChanged += (_, _) => Layout();
    }

    private void Open()
    {
        CaptureBackground();
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        Native.RECT b = _monitor.Bounds;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, 0);
        Show();
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, 0);
        Native.SetForegroundWindow(_hwnd);
        Activate();
        Fill();
    }

    /// <summary>Снимок монитора, размытый, — фоном (как у Launchpad).</summary>
    private void CaptureBackground()
    {
        try
        {
            Native.RECT m = _monitor.Bounds;
            using var bmp = new System.Drawing.Bitmap(Math.Max(1, m.Width / 4), Math.Max(1, m.Height / 4));
            using (var full = new System.Drawing.Bitmap(m.Width, m.Height))
            {
                using (var g = System.Drawing.Graphics.FromImage(full)) g.CopyFromScreen(m.Left, m.Top, 0, 0, full.Size);
                using var g2 = System.Drawing.Graphics.FromImage(bmp);
                g2.DrawImage(full, 0, 0, bmp.Width, bmp.Height);
            }
            IntPtr h = bmp.GetHbitmap();
            try
            {
                BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                _background.Source = src;
                _background.Effect = new BlurEffect { Radius = 18, KernelType = KernelType.Gaussian };
            }
            finally
            {
                DeleteObject(h);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Окна этого монитора (не свёрнутые), сверху вниз по Z-порядку.</summary>
    private List<OpenWindow> WindowsOnMonitor()
    {
        var list = new List<OpenWindow>();
        foreach (OpenWindow w in WindowControl.All())
        {
            if (w.Handle == _hwnd || Native.IsIconic(w.Handle)) continue;
            if (Native.MonitorFromWindow(w.Handle, 2) != _monitor.Handle) continue;
            list.Add(w);
        }
        return list;
    }

    private void Fill()
    {
        foreach (Tile t in _tiles) Unregister(t);
        _tiles.Clear();
        _canvas.Children.Clear();
        List<OpenWindow> windows = WindowsOnMonitor();
        if (windows.Count == 0)
        {
            var empty = new TextBlock { Text = "На этом мониторе нет открытых окон", FontSize = 20, Opacity = 0.75 };
            _canvas.Children.Add(empty);
            empty.Loaded += (_, _) =>
            {
                Canvas.SetLeft(empty, (ActualWidth - empty.ActualWidth) / 2);
                Canvas.SetTop(empty, (ActualHeight - empty.ActualHeight) / 2);
            };
            return;
        }
        foreach (OpenWindow w in windows)
        {
            var tile = new Tile { Window = w };
            tile.Frame = new Border
            {
                BorderThickness = new Thickness(3),
                BorderBrush = Brushes.Transparent,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                Cursor = Cursors.Hand,
                ToolTip = w.Title,
            };
            tile.Frame.MouseEnter += (_, _) => tile.Frame.BorderBrush = new SolidColorBrush(Color.FromArgb(220, 0x5E, 0xA0, 0xFF));
            tile.Frame.MouseLeave += (_, _) => tile.Frame.BorderBrush = Brushes.Transparent;
            tile.Frame.MouseUp += (_, e) =>
            {
                e.Handled = true;
                if (e.ChangedButton == MouseButton.Left) Go(tile.Window);
                else if (e.ChangedButton == MouseButton.Middle) CloseWindow(tile);
            };
            _canvas.Children.Add(tile.Frame);
            _tiles.Add(tile);
        }
        Layout();
    }

    private double Scale => _monitor.Scale;

    private void Layout()
    {
        if (_tiles.Count == 0 || ActualWidth <= 0) return;
        var aspects = new List<double>();
        foreach (Tile t in _tiles)
        {
            double a = 16 / 9.0;
            if (Native.GetWindowRect(t.Window.Handle, out Native.RECT r) && r.Width > 0 && r.Height > 0) a = r.Width / (double)r.Height;
            aspects.Add(a);
        }
        var area = new Box(40, 50, ActualWidth - 80, ActualHeight - 110);
        List<Box> boxes = OverviewLayout.Arrange(aspects, area, gap: 28, labelHeight: 30);
        for (int i = 0; i < _tiles.Count; i++)
        {
            Tile t = _tiles[i];
            t.Box = boxes[i];
            t.Frame.Width = t.Box.W + 6;
            t.Frame.Height = t.Box.H + 6;
            Canvas.SetLeft(t.Frame, t.Box.X - 3);
            Canvas.SetTop(t.Frame, t.Box.Y - 3);
        }
        // подписи: значок и заголовок под миниатюрой
        foreach (UIElement old in _canvas.Children.OfType<StackPanel>().ToList()) _canvas.Children.Remove(old);
        foreach (Tile t in _tiles)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal, Width = Math.Max(60, t.Box.W), IsHitTestVisible = false };
            var icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 6, 0) };
            LoadIcon(icon, t.Window);
            label.Children.Add(icon);
            label.Children.Add(new TextBlock
            {
                Text = t.Window.Title,
                FontSize = 13,
                MaxWidth = Math.Max(40, t.Box.W - 26),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            });
            label.HorizontalAlignment = HorizontalAlignment.Center;
            Canvas.SetLeft(label, t.Box.X);
            Canvas.SetTop(label, t.Box.Y + t.Box.H + 8);
            _canvas.Children.Add(label);
        }
        Dispatcher.BeginInvoke(new Action(UpdateThumbnails), DispatcherPriority.Render);
    }

    private static async void LoadIcon(Image img, OpenWindow w)
    {
        try
        {
            string? path = System.Diagnostics.Process.GetProcessById(w.ProcessId).MainModule?.FileName;
            if (path != null) img.Source = await IconLoader.GetAsync(path, 32);
        }
        catch
        {
            // нет доступа к процессу — без значка
        }
    }

    // ---------- миниатюры DWM ----------

    private void UpdateThumbnails()
    {
        if (_hwnd == IntPtr.Zero || _closing) return;
        foreach (Tile t in _tiles)
        {
            if (t.Thumb == IntPtr.Zero && DwmRegisterThumbnail(_hwnd, t.Window.Handle, out IntPtr thumb) == 0) t.Thumb = thumb;
            if (t.Thumb == IntPtr.Zero) continue;
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_SOURCECLIENTAREAONLY,
                rcDestination = new RECT
                {
                    Left = (int)Math.Round(t.Box.X * Scale),
                    Top = (int)Math.Round(t.Box.Y * Scale),
                    Right = (int)Math.Round((t.Box.X + t.Box.W) * Scale),
                    Bottom = (int)Math.Round((t.Box.Y + t.Box.H) * Scale),
                },
                opacity = 255,
                fVisible = true,
                fSourceClientAreaOnly = false,
            };
            DwmUpdateThumbnailProperties(t.Thumb, ref props);
        }
    }

    private static void Unregister(Tile t)
    {
        if (t.Thumb == IntPtr.Zero) return;
        DwmUnregisterThumbnail(t.Thumb);
        t.Thumb = IntPtr.Zero;
    }

    // ---------- действия ----------

    private void Go(OpenWindow w)
    {
        CloseQuietly();
        if (Native.IsIconic(w.Handle)) Native.ShowWindow(w.Handle, 9 /* SW_RESTORE */);
        Native.SetForegroundWindow(w.Handle);
    }

    private void CloseWindow(Tile t)
    {
        PostMessage(t.Window.Handle, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        Unregister(t);
        _canvas.Children.Remove(t.Frame);
        _tiles.Remove(t);
        // окно может спросить «сохранить?» — тогда оно останется; перечитываем список чуть позже
        var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        later.Tick += (_, _) =>
        {
            later.Stop();
            if (!_closing) Fill();
        };
        later.Start();
        Layout();
    }

    private void CloseQuietly()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    // ---------- WinAPI ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    private const int DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8, DWM_TNP_SOURCECLIENTAREAONLY = 0x10;

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
}
