using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CapsulDock.Controls;
using CapsulDock.Services;
using WikarIsland.Controls;
using WikarIsland.Services;

namespace CapsulDock.Views;

/// <summary>
/// Капс-экран: одно окно на весь выбранный монитор, всегда под окнами программ (как виджеты рабочего стола:
/// владелец Progman, WM_WINDOWPOSCHANGING → HWND_BOTTOM, не пропадает по Win+D, не забирает фокус).
/// Внутри: ночное небо с ядром-мозгом, холст виджетов и слой карточки знаний.
/// Монитор закрыт развёрнутым или полноэкранным окном — анимации на паузе.
/// </summary>
public sealed class CapsScreenWindow : Window, ITypingHost
{
    public static CapsScreenWindow? Instance { get; private set; }
    private static volatile bool _visibleOnScreen;
    private static bool _hooked;
    private static readonly DispatcherTimer DisplayDebounce = new() { Interval = TimeSpan.FromSeconds(1.5) };

    /// <summary>Капс-экран открыт и его монитор не закрыт окном. Можно читать из любого потока.</summary>
    public static bool IsVisibleOnScreen => _visibleOnScreen;

    private readonly SpaceBackground _space = new();
    private readonly BrainCoreControl _core = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly MatrixOverlay _matrix = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
    private readonly TextBlock _status;
    private readonly Ellipse _coreHit = new() { Fill = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
    private readonly CoreDriver _driver;
    private readonly CapsWidgetHost _widgets;
    private readonly DispatcherTimer _coverTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private IntPtr _hwnd;
    private string _device = "";
    private bool _covered;

    /// <summary>Холст виджетов (координаты — DIP окна).</summary>
    public Canvas WidgetLayer { get; } = new() { ClipToBounds = true };
    /// <summary>Слой карточки знаний поверх всего.</summary>
    public Grid CardLayer { get; } = new() { Visibility = Visibility.Collapsed };
    /// <summary>Космос и ядро — тускнеют, когда открыта карточка.</summary>
    public Grid SceneLayer { get; }
    /// <summary>Подложка для правого клика по пустому месту.</summary>
    public Grid Root { get; }

    private CapsScreenWindow()
    {
        Title = "Capsul Dock — Капс-экран";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;
        Background = new SolidColorBrush(Color.FromRgb(2, 4, 12));
        UseLayoutRounding = true;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        TextElement.SetForeground(this, (Brush)Application.Current.Resources["TextBrush"]);

        _status = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(160, 155, 238, 255)),
            IsHitTestVisible = false,
        };
        TextOptions.SetTextFormattingMode(_status, TextFormattingMode.Display);
        _matrix.Mode = WikarIsland.App.Settings.NeuralCoreEffect;
        _matrix.IsHitTestVisible = false;
        _driver = new CoreDriver(_core, _matrix, _status);

        // ночное небо, символы Матрицы при ответе, ядро-мозг по центру
        SceneLayer = new Grid { Children = { _space, _matrix, _core, _status } };
        _coreHit.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CoreDriver.InterruptVoice("Капс-экран");
        };
        // Background = Transparent: пустое место ловит правый клик (меню виджетов)
        Root = new Grid { Background = Brushes.Transparent, Children = { SceneLayer, _coreHit, WidgetLayer, CardLayer } };
        Content = Root;
        SizeChanged += (_, _) => LayoutCore();

        _widgets = new CapsWidgetHost(WidgetLayer, App.Config.CapsScreen);
        _widgets.Rebuild();
        Root.ContextMenu = _widgets.BuildAddMenu();

        // карточка знаний: клик мимо неё (по затемнённому слою) — закрыть
        CardLayer.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        CardLayer.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            KnowledgeCards.Close();
        };
        CardLayer.MouseRightButtonUp += (_, e) => e.Handled = true; // меню виджетов под карточкой не открываем
        KnowledgeCards.Shown += OnCardShown;
        KnowledgeCards.Updated += OnCardUpdated;
        KnowledgeCards.Closed += OnCardClosed;
        WikarIsland.App.Voice.Changed += OnVoiceChanged;
        _cardIdle.Tick += (_, _) =>
        {
            _cardIdle.Stop();
            KnowledgeCards.Close(); // разговор давно закончился — ядро возвращается
        };

        Loaded += (_, _) => _driver.Attach();
        Activated += (_, _) =>
        {
            if (!_typing) SendToBottom();
        };
        Deactivated += (_, _) => EndTyping();
        _coverTimer.Tick += (_, _) => CheckCovered();
    }

    // ---------- открыть / закрыть по настройкам ----------

    /// <summary>По App.Config.CapsScreen: открыть на мониторе Device, скрыть (монитора нет) или закрыть.</summary>
    public static void Apply()
    {
        ApplyWindow();
        // виджеты рабочего стола на мониторе экрана прячутся, пока режим включён
        App.SyncDesktopWidgets();
    }

    /// <summary>
    /// Границы монитора Капс-экрана, если экран на нём уже показан. null — режим выключен, монитор отключён
    /// или экран ещё ждёт запуска Капсулы (виджеты рабочего стола тогда не прячем).
    /// </summary>
    internal static Native.RECT? ScreenBounds()
    {
        CapsScreenConfig cfg = App.Config.CapsScreen;
        if (!cfg.Enabled || Instance == null || !Instance.IsVisible) return null;
        return Instance._bounds;
    }

    /// <summary>
    /// Монитор экрана: по аппаратному ID (переживает перенумерацию DISPLAYn), для старых настроек — по имени.
    /// Найденный запоминается целиком: имя и ID.
    /// </summary>
    internal static MonitorInfo? FindMonitor()
    {
        CapsScreenConfig cfg = App.Config.CapsScreen;
        List<MonitorInfo> all = Monitors.All();
        var ids = all.Select(m => (m.Device, m.Id)).ToList();
        string? device = CapsMonitorMatch.Find(ids, cfg.Device, cfg.DeviceId);
        int i = ids.FindIndex(x => x.Device == device);
        if (i < 0) return null;
        string? id = ids[i].Id;
        if (cfg.Device != device || (id != null && cfg.DeviceId != id))
        {
            cfg.Device = device;
            if (id != null) cfg.DeviceId = id;
            App.Config.Save();
        }
        return all[i];
    }

    private static void ApplyWindow()
    {
        HookDisplayChanges();
        KnowledgeCards.ScreenVisible = () => IsVisibleOnScreen;
        CapsScreenConfig cfg = App.Config.CapsScreen;
        if (!cfg.Enabled || string.IsNullOrEmpty(cfg.Device))
        {
            StartWait.Stop();
            Instance?.Close();
            return;
        }
        // ядру нужен голос Капсулы: пока она не запущена (ждёт закрытия самой Капсулы) — повторяем позже
        if (!WikarIsland.App.Started)
        {
            if (!StartWait.IsEnabled)
            {
                StartWait.Tick -= OnStartWait;
                StartWait.Tick += OnStartWait;
                StartWait.Start();
            }
            return;
        }
        StartWait.Stop();
        // монитор ищем строго по имени устройства: нет его — ждём, на рабочий монитор не переезжаем
        MonitorInfo? m = FindMonitor();
        if (m == null)
        {
            if (Instance != null)
            {
                Instance._coverTimer.Stop();
                Instance.Hide();
                Instance.SetCovered(true);
            }
            return;
        }
        if (Instance == null)
        {
            try
            {
                Instance = new CapsScreenWindow();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return;
            }
        }
        Instance.PlaceOn(m);
    }

    private static readonly DispatcherTimer StartWait = new() { Interval = TimeSpan.FromSeconds(2) };

    private static void OnStartWait(object? sender, EventArgs e)
    {
        if (!WikarIsland.App.Started) return;
        StartWait.Stop();
        Apply(); // окно и сразу виджеты рабочего стола на его мониторе
    }

    private static void HookDisplayChanges()
    {
        if (_hooked) return;
        _hooked = true;
        DisplayDebounce.Tick += (_, _) =>
        {
            DisplayDebounce.Stop();
            Apply();
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            // монитор пропал — прячем сразу, иначе Windows на полторы секунды перенесёт экран на рабочий монитор
            if (Instance != null && Instance.IsVisible && FindMonitor() == null)
            {
                Instance._coverTimer.Stop();
                Instance.Hide();
                Instance.SetCovered(true);
            }
            DisplayDebounce.Stop();
            DisplayDebounce.Start();
        }));
    }

    /// <summary>Растянуть на весь монитор (физические пиксели — верно при разном масштабе мониторов).</summary>
    private void PlaceOn(MonitorInfo m)
    {
        _device = m.Device;
        _bounds = m.Bounds;
        new WindowInteropHelper(this).EnsureHandle();
        // сначала на место, потом показать — без вспышки на основном мониторе
        ApplyBounds();
        if (!IsVisible) Show();
        ApplyBounds();
        _coverTimer.Start();
        CheckCovered();
        RaiseVisibility();
    }

    private Native.RECT _bounds;

    private void ApplyBounds()
    {
        if (_hwnd == IntPtr.Zero || _bounds.Width <= 0) return;
        Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, _bounds.Left, _bounds.Top, _bounds.Width, _bounds.Height, Native.SWP_NOACTIVATE);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        Native.MakeToolWindow(_hwnd);
        // не забираем фокус кликом: экран никогда не поднимается над рабочими окнами
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_NOACTIVATE);
        // владелец — рабочий стол (Progman): не сворачивается по Win+D и не прыгает поверх окон
        IntPtr desktop = Native.FindWindow("Progman", null);
        if (desktop != IntPtr.Zero) Native.SetWindowLongPtr(_hwnd, Native.GWLP_HWNDPARENT, desktop);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    protected override void OnClosed(EventArgs e)
    {
        KnowledgeCards.Shown -= OnCardShown;
        KnowledgeCards.Updated -= OnCardUpdated;
        KnowledgeCards.Closed -= OnCardClosed;
        WikarIsland.App.Voice.Changed -= OnVoiceChanged;
        _cardIdle.Stop();
        _coverTimer.Stop();
        _space.Paused = true;
        _driver.Detach();
        _core.Dispose();
        if (ReferenceEquals(Instance, this)) Instance = null;
        _covered = true;
        RaiseVisibility();
        KnowledgeCards.Close(); // экрана больше нет — карточку некуда выводить
        base.OnClosed(e);
    }

    // ---------- карточка знаний ----------

    private static readonly Duration Fade = new(TimeSpan.FromMilliseconds(250));
    private KnowledgeCardView? _cardView;

    private void OnCardShown(KnowledgeCard card)
    {
        var view = new KnowledgeCardView(card);
        var move = new TranslateTransform(0, 80);
        view.RenderTransform = move;
        view.Opacity = 0;
        CardLayer.Children.Clear();
        CardLayer.Children.Add(view);
        CardLayer.Visibility = Visibility.Visible;
        _cardView = view;
        UpdateCardIdle();
        // ядро и космос уходят назад, карточка выезжает снизу
        SceneLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, Fade));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, new Duration(TimeSpan.FromMilliseconds(320))) { EasingFunction = ease });
        view.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Fade));
    }

    private void OnCardUpdated(KnowledgeCard card) => _cardView?.Refresh();

    /// <summary>Карточка висит минуту после конца разговора, потом закрывается сама.</summary>
    private readonly DispatcherTimer _cardIdle = new() { Interval = TimeSpan.FromSeconds(60) };

    private void OnVoiceChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnVoiceChanged));
            return;
        }
        UpdateCardIdle();
    }

    private void UpdateCardIdle()
    {
        bool idle = _cardView != null && WikarIsland.App.Voice.State is WikarIsland.Services.VoiceState.Waiting or WikarIsland.Services.VoiceState.Off;
        if (!idle) _cardIdle.Stop();
        else if (!_cardIdle.IsEnabled) _cardIdle.Start();
    }

    private void OnCardClosed()
    {
        KnowledgeCardView? view = _cardView;
        _cardView = null;
        _cardIdle.Stop();
        SceneLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Fade));
        if (view == null)
        {
            CardLayer.Visibility = Visibility.Collapsed;
            return;
        }
        var hide = new DoubleAnimation(0, Fade);
        hide.Completed += (_, _) =>
        {
            if (_cardView != null) return; // уже открыли новую
            CardLayer.Children.Clear();
            CardLayer.Visibility = Visibility.Collapsed;
        };
        view.BeginAnimation(OpacityProperty, hide);
        (view.RenderTransform as TranslateTransform)?.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(80, Fade));
    }

    private void SendToBottom()
    {
        if (_hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <summary>В чате на Капс-экране печатают: экран временно берёт фокус клавиатуры.</summary>
    private bool _typing;

    public void BeginTyping()
    {
        if (_typing || _hwnd == IntPtr.Zero) return;
        _typing = true;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex & ~Native.WS_EX_NOACTIVATE);
        Activate();
    }

    /// <summary>Фокус ушёл — экран снова не берёт фокус и уходит вниз, под рабочие окна.</summary>
    private void EndTyping()
    {
        if (!_typing) return;
        _typing = false;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_NOACTIVATE);
        SendToBottom();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_WINDOWPOSCHANGING: кто бы ни поднимал окно — оставляем его внизу, над рабочим столом
        if (msg == 0x0046 && !_typing)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & Native.SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = Native.HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        // WM_DPICHANGED: WPF ставит «предложенный» размер — возвращаем ровно границы монитора
        else if (msg == 0x02E0)
        {
            Dispatcher.BeginInvoke(new Action(ApplyBounds), DispatcherPriority.Background);
        }
        // WM_MOUSEACTIVATE → MA_NOACTIVATE: клик по экрану не активирует окно
        else if (msg == 0x0021 && !_typing)
        {
            handled = true;
            return new IntPtr(3);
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

    private void LayoutCore()
    {
        double side = Math.Min(ActualWidth, ActualHeight) * 0.62;
        if (side <= 0) return;
        _core.Width = _core.Height = side;
        _coreHit.Width = _coreHit.Height = side * 0.6;
        _status.Margin = new Thickness(0, side + 40, 0, 0);
    }

    /// <summary>Пересоздать виджеты по настройкам («Сбросить расстановку»).</summary>
    public static void RebuildWidgets() => Instance?._widgets.Rebuild();

    /// <summary>Сменился вид символов в настройках — применяем к экрану.</summary>
    public static void ApplySettings()
    {
        if (Instance != null) Instance._matrix.Mode = WikarIsland.App.Settings.NeuralCoreEffect;
    }

    // ---------- «монитор закрыт окном» ----------

    private void CheckCovered()
    {
        MonitorInfo? m = Monitors.All().FirstOrDefault(x => x.Device == _device);
        if (m == null) return;
        Native.RECT w = m.Work;
        var windows = new List<WinInfo>();
        Native.EnumWindows((h, _) =>
        {
            windows.Add(Describe(h));
            return true;
        }, IntPtr.Zero);
        SetCovered(CapsCoverage.IsCovered(new Rect32(w.Left, w.Top, w.Right, w.Bottom), windows));
    }

    private WinInfo Describe(IntPtr h)
    {
        bool visible = Native.IsWindowVisible(h);
        if (!visible || h == _hwnd) return default;
        Native.GetWindowThreadProcessId(h, out uint pid);
        string cls = Native.ClassName(h);
        int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
        // рабочий стол, прозрачные для мыши оверлеи и служебные окна монитор не закрывают
        bool ignore = cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                      || (ex & Native.WS_EX_TRANSPARENT) != 0 || (ex & Native.WS_EX_TOOLWINDOW) != 0;
        bool cloaked = Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0;
        Native.GetWindowRect(h, out Native.RECT r);
        return new WinInfo(new Rect32(r.Left, r.Top, r.Right, r.Bottom), !ignore, Native.IsIconic(h), cloaked, pid == _ownPid);
    }

    private void SetCovered(bool covered)
    {
        if (_covered == covered && _visibleOnScreen == (!covered && IsVisible)) return;
        _covered = covered;
        // закрыт — ни кадра анимации: космос стоит, ядро не рисуется
        _space.Paused = covered;
        _driver.Paused = covered;
        RaiseVisibility();
    }

    private void RaiseVisibility()
    {
        bool now = ReferenceEquals(Instance, this) && IsVisible && !_covered;
        if (_visibleOnScreen == now) return;
        _visibleOnScreen = now;
    }
}
