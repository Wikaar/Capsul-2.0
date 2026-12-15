using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Виджет на рабочем столе: стеклянная карточка, которая лежит под окнами программ (как гаджеты),
/// не пропадает по Win+D, перетаскивается мышью на любой монитор. Положение запоминается.
/// </summary>
public sealed class DesktopWidgetWindow : Window, ITypingHost
{
    public DesktopWidgetConfig Config { get; }
    private IntPtr _hwnd;
    private bool _dragging;
    private readonly FrameworkElement _sized;

    /// <summary>В виджете печатают (чат): окно держит фокус и не уходит вниз, пока не потеряет его.</summary>
    private bool _typing;

    public static (string Kind, string Title)[] Kinds => WidgetFactory.Kinds;

    public DesktopWidgetWindow(DesktopWidgetConfig config)
    {
        Config = config;
        Title = "Capsul Dock — виджет";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        TextElement.SetForeground(this, (Brush)Application.Current.Resources["TextBrush"]);

        // ручки размера: правый край — ширина, нижний — высота, угол — весь виджет (сохраняется в настройках)
        _sized = WidgetSizer.Wrap((FrameworkElement)WidgetFactory.Build(config.Kind), config, () => Config.Locked, () => App.Config.Save(), 16);
        var card = new Border
        {
            Margin = new Thickness(14),
            Padding = new Thickness(18),
            CornerRadius = new CornerRadius(20),
            Background = (Brush)Application.Current.Resources["GlassBrush"],
            BorderBrush = (Brush)Application.Current.Resources["GlassBorderBrush"],
            BorderThickness = new Thickness(1),
            Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"],
            Child = _sized,
        };
        Content = card;
        ContextMenu = Menu();

        // перетаскивание за любое место карточки (кроме кнопок и ползунков)
        card.MouseLeftButtonDown += (_, e) =>
        {
            if (Config.Locked || e.ButtonState != MouseButtonState.Pressed || TypingHost.IsInteractive(e.OriginalSource)) return;
            _dragging = true;
            try { DragMove(); } catch { /* кнопку отпустили раньше */ }
            _dragging = false;
            SavePosition();
            SendToBottom();
        };
        Activated += (_, _) =>
        {
            if (!_dragging && !_typing) SendToBottom();
        };
        Deactivated += (_, _) =>
        {
            if (!_typing) return;
            _typing = false;
            SendToBottom();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        Native.MakeToolWindow(_hwnd);
        // владелец — рабочий стол (Progman): виджет не сворачивается по Win+D и не прыгает поверх окон
        IntPtr desktop = Native.FindWindow("Progman", null);
        if (desktop != IntPtr.Zero) Native.SetWindowLongPtr(_hwnd, Native.GWLP_HWNDPARENT, desktop);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    /// <summary>Поставить на сохранённое место (физические пиксели — верно на мониторах с разным масштабом).</summary>
    public void PlaceAndShow()
    {
        new WindowInteropHelper(this).EnsureHandle();
        Show();
        Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, Config.X, Config.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        EnsureOnScreen();
    }

    /// <summary>Монитор отключили — виджет переезжает на основной, чтобы не потеряться за краем.</summary>
    private void EnsureOnScreen()
    {
        if (!Native.GetWindowRect(_hwnd, out Native.RECT r)) return;
        foreach (MonitorInfo m in Monitors.All())
        {
            if (r.Left + 40 < m.Work.Right && r.Right - 40 > m.Work.Left && r.Top + 20 < m.Work.Bottom && r.Top >= m.Bounds.Top - 10)
                return;
        }
        Native.RECT w = Monitors.Primary().Work;
        Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, w.Left + 60, w.Top + 60, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        SavePosition();
    }

    /// <summary>Центр виджета (по сохранённому месту) лежит в прямоугольнике [b].</summary>
    internal bool CenterIn(Native.RECT b)
    {
        int x = Config.X, y = Config.Y;
        // окно уже создано — судим по нему и у видимого, и у спрятанного виджета (одинаково)
        if (_hwnd != IntPtr.Zero && Native.GetWindowRect(_hwnd, out Native.RECT r))
        {
            x = (r.Left + r.Right) / 2;
            y = (r.Top + r.Bottom) / 2;
        }
        return x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom;
    }

    private void SavePosition()
    {
        if (!Native.GetWindowRect(_hwnd, out Native.RECT r)) return;
        Config.X = r.Left;
        Config.Y = r.Top;
        App.Config.Save();
    }

    /// <summary>Начать печатать в виджете: окно берёт фокус клавиатуры (обычно виджет его не держит).</summary>
    public void BeginTyping()
    {
        _typing = true;
        Activate();
    }

    private void SendToBottom() =>
        Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_WINDOWPOSCHANGING: кто бы ни поднимал окно — оставляем его внизу, над рабочим столом
        if (msg == 0x0046 && !_dragging && !_typing)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & Native.SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = Native.HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd, hwndInsertAfter;
        public int x, y, cx, cy;
        public uint flags;
    }

    /// <summary>Закрепить на месте (перетаскивание выключено) или разрешить перемещение.</summary>
    public void SetLocked(bool locked)
    {
        Config.Locked = locked;
        App.Config.Save();
    }

    /// <summary>Размер «как задумано».</summary>
    public void ResetSize()
    {
        WidgetSizer.Reset(_sized, Config);
        App.Config.Save();
    }

    /// <summary>Масштаб виджета целиком (0.5–2).</summary>
    public void SetScale(double scale)
    {
        WidgetSizer.SetScale(_sized, Config, Math.Clamp(scale, 0.5, 2));
        App.Config.Save();
    }

    /// <summary>Перенести в левый верхний угол основного монитора (если виджет потерялся).</summary>
    public void MoveToPrimary()
    {
        if (_hwnd == IntPtr.Zero) return;
        Native.RECT w = Monitors.Primary().Work;
        Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, w.Left + 60, w.Top + 60, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        SavePosition();
    }

    private ContextMenu Menu()
    {
        var menu = new ContextMenu();
        var lockItem = DockWindow.Item("Закрепить на месте", () => { });
        lockItem.Click += (_, _) => SetLocked(!Config.Locked);
        // закрепить можно и в «Центре Капсулы» → «Виджеты» — подпись берём при открытии меню
        menu.Opened += (_, _) => lockItem.Header = Config.Locked ? "Разрешить перемещение" : "Закрепить на месте";
        menu.Items.Add(lockItem);
        menu.Items.Add(DockWindow.Item("Обычный размер", ResetSize));
        menu.Items.Add(DockWindow.Item("Добавить виджет…", App.ShowWidgetGallery));
        menu.Items.Add(new Separator());
        menu.Items.Add(DockWindow.Item("Убрать с рабочего стола", () => App.RemoveDesktopWidget(this)));
        return menu;
    }
}
