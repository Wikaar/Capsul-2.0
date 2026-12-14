using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using WikarIsland.Controls;
using WikarIsland.Services;

namespace WikarIsland.Views;

/// <summary>
/// Окно Neural Core Капсуля: ядро-мозг (<see cref="BrainCoreControl"/>) крупно по центру на ночном небе.
/// Фаза берётся из состояния голосового помощника, пульс — из настоящего звука Капсулки (<see cref="AssistantAudioMeter"/>).
/// Без системной шапки: окно двигается перетаскиванием за любое место, размер меняется за края,
/// двойной клик разворачивает, правый клик — меню (свернуть, развернуть, закрыть), Esc закрывает.
/// Окно одно; закрытие отписывает всё и освобождает визуализатор, следующее открытие создаёт его заново.
/// </summary>
public sealed class NeuralCoreWindow : Window
{
    private static NeuralCoreWindow? _instance;

    private readonly BrainCoreControl _core = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
    private readonly CapsulDock.Controls.SpaceBackground _space = new();
    private readonly MatrixOverlay _matrix = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
    private readonly TextBlock _status;
    private readonly Grid _root;
    private readonly CoreDriver _driver;

    public static bool IsOpen => _instance != null;

    /// <summary>
    /// Открыть ядро (или вывести уже открытое на передний план). <paramref name="activate"/> = false — показать,
    /// не забирая фокус (окно открывается само на «Капсулка», пока вы печатаете или играете).
    /// </summary>
    public static void Open(bool activate = true)
    {
        if (_instance != null)
        {
            if (_instance.WindowState == WindowState.Minimized) _instance.WindowState = WindowState.Normal;
            if (activate) _instance.Activate();
            return;
        }
        _instance = new NeuralCoreWindow { ShowActivated = activate };
        _instance.Show();
        if (activate) _instance.Activate();
    }

    /// <summary>Сменился вид символов в настройках — применяем к открытому окну.</summary>
    public static void ApplySettings()
    {
        if (_instance != null) _instance._matrix.Mode = App.Settings.NeuralCoreEffect;
    }

    public static void CloseIfOpen() => _instance?.Close();

    public static void Toggle()
    {
        if (_instance != null) _instance.Close();
        else Open();
    }

    private NeuralCoreWindow()
    {
        Title = "Капсуль — Neural Core";
        Width = 640;
        Height = 660;
        MinWidth = 280;
        MinHeight = 300;
        Background = new SolidColorBrush(Color.FromRgb(2, 4, 12)); // ночное небо (под ним — SpaceBackground)
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;

        // без верхней шапки Windows: рамку убираем, а края оставляем для изменения размера
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        BorderThickness = new Thickness(1);
        BorderBrush = new SolidColorBrush(Color.FromRgb(22, 30, 40)); // тонкий контур, чтобы окно не терялось на тёмном фоне

        _status = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 18),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(150, 155, 238, 255)),
            IsHitTestVisible = false,
        };
        TextOptions.SetTextFormattingMode(_status, TextFormattingMode.Display);
        _matrix.Mode = App.Settings.NeuralCoreEffect;
        // символы Матрицы — за ядром; текст запроса и ответа здесь не выводится
        _root = new Grid { Children = { _space, _matrix, _core, _status } };
        Content = _root;
        _driver = new CoreDriver(_core, _matrix, _status);

        Loaded += OnLoaded;
        StateChanged += OnStateChanged;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                _clickTimer.Stop(); // двойной щелчок — развернуть, а не прервать
                ToggleMaximize();
                return;
            }
            if (e.ButtonState != MouseButtonState.Pressed) return;
            double left = Left, top = Top;
            DragMove(); // держит до отпускания кнопки
            // окно не сдвинули — это нажатие на ядро: прерываем разговор (если второго щелчка не будет)
            if (Math.Abs(Left - left) < 2 && Math.Abs(Top - top) < 2) _clickTimer.Start();
        };
        _clickTimer.Tick += (_, _) =>
        {
            _clickTimer.Stop();
            InterruptVoice();
        };

        var minimize = new MenuItem { Header = "Свернуть" };
        minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        var maximize = new MenuItem();
        maximize.Click += (_, _) => ToggleMaximize();
        var close = new MenuItem { Header = "Закрыть", InputGestureText = "Esc" };
        close.Click += (_, _) => Close();
        var center = new MenuItem { Header = "Центр Капсулы" };
        center.Click += (_, _) => CapsulDock.Views.CenterWindow.Open("control");
        var menu = new ContextMenu();
        menu.Items.Add(center);
        menu.Items.Add(new Separator());
        menu.Items.Add(minimize);
        menu.Items.Add(maximize);
        menu.Items.Add(new Separator());
        menu.Items.Add(close);
        menu.Opened += (_, _) => maximize.Header = WindowState == WindowState.Maximized ? "Восстановить" : "Развернуть";
        ContextMenu = menu;
    }

    /// <summary>Одиночный щелчок ждёт, не будет ли второго (двойной — развернуть окно).</summary>
    private readonly System.Windows.Threading.DispatcherTimer _clickTimer =
        new() { Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime) };

    /// <summary>Нажатие на ядро: Капсулка замолкает и перестаёт слушать — снова ждёт слово «Капсулка».</summary>
    private static void InterruptVoice() => CoreDriver.InterruptVoice("Ядро");

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeMethods.SetDwmInt(new WindowInteropHelper(this).Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => _driver.Attach();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        Detach();
    }

    protected override void OnClosed(EventArgs e)
    {
        Detach();
        _core.Dispose();
        if (ReferenceEquals(_instance, this)) _instance = null;
        base.OnClosed(e);
    }

    private void Detach() => _driver.Detach();

    /// <summary>Свёрнутое окно не рисуем: визуализатор сам пропускает кадры, когда он не виден.</summary>
    private void OnStateChanged(object? sender, EventArgs e)
    {
        _driver.Paused = WindowState == WindowState.Minimized;
        _space.Paused = _driver.Paused;
        // окно без рамки при развороте выходит за край экрана на толщину рамки — компенсируем отступом
        _root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
    }
}
