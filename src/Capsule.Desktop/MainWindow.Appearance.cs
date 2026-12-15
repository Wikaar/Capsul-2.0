using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Capsule.Core;
using Capsule.Neural;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Capsule.Desktop;

public partial class MainWindow
{
    private bool? _compact;
    private Size _expanded = new(1160, 700);
    private AssistantState _visualState;
    public event Action<AssistantState>? VisualStateChanged;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private int _transparency = GlassSurface.DefaultTransparency;
    public Func<IntPtr, Rect>? WorkAreaForWindow { get; init; }

    public void ApplyGlass(int transparency)
    {
        _transparency = Math.Clamp(transparency, 0, GlassSurface.MaxTransparency);
        GlassSurface.Apply(GlassPanel, _transparency, shelf: false);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyGlass(_transparency);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || SystemParameters.HighContrast) return;
        var handle = new WindowInteropHelper(this).Handle;
        int dark = 1, acrylic = 3;
        DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        if (DwmSetWindowAttribute(handle, 38, ref acrylic, sizeof(int)) == 0 &&
            HwndSource.FromHwnd(handle)?.CompositionTarget is { } target)
        {
            var chrome = WindowChrome.GetWindowChrome(this);
            var glass = (WindowChrome)chrome.Clone();
            glass.GlassFrameThickness = new Thickness(-1);
            WindowChrome.SetWindowChrome(this, glass);
            target.BackgroundColor = Colors.Transparent;
            Background = Brushes.Transparent;
        }
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    public Action<string>? OpenSettings { get; init; }
    /// <summary>Голос Fish Audio хоста (раздел «Голос» Дока). Не задан — берётся из настроек окна.</summary>
    public Func<FishAudioVoice?>? FishAudio { get; init; }
    public Action? OpenDashboard { get; init; }
    public Func<CancellationToken, Task<bool>>? WaitForName { get; init; }
    public Func<string>? AssistantName { get; init; }
    public Func<bool>? IsWaiting { get; init; }

    private void UpdateHint()
    {
        StartHint.Text = IsWaiting?.Invoke() == true
            ? (_isRussian ? $"Напишите сообщение или скажите «{AssistantName?.Invoke()}»." : $"Type a message or say “{AssistantName?.Invoke()}”.")
            : (_isRussian ? "Напишите сообщение. Голос включается в настройках помощника." : "Type a message. Enable voice in assistant settings.");
    }
    public Action? ResumeWake { get; init; }

    private void CollapseTools()
    {
        Extra.Visibility = Visibility.Collapsed;
        Tools.Visibility = Visibility.Collapsed;
        MoreButton.Content = "\uE710";
    }

    public void ShowPage(FrameworkElement page)
    {
        CollapseTools();
        if (ActualWidth < 900) ShowMode(false);
        WorkspaceGrid.Visibility = ProviderButton.Visibility = ModeButton.Visibility = Visibility.Collapsed;
        _pendingName?.Cancel();
        PageHost.Content = page;
        PageScroll.Visibility = BackButton.Visibility = Visibility.Visible;
        PageScroll.ScrollToLeftEnd();
    }

    public void ShowChat()
    {
        PageHost.Content = null;
        UpdateHint();
        PageScroll.Visibility = BackButton.Visibility = Visibility.Collapsed;
        WorkspaceGrid.Visibility = ProviderButton.Visibility = ModeButton.Visibility = Visibility.Visible;
        MessageInput.Focus();
    }

    private void BackToChat(object sender, RoutedEventArgs e) => ShowChat();
    private void ShowDashboard(object sender, RoutedEventArgs e) => OpenDashboard?.Invoke();
    private CancellationTokenSource? _pendingName;
    private bool _awaitingName;
    private bool _ownsVoice;
    private async Task<bool> AcquireVoiceAsync()
    {
        if (_closed || _awaitingName || _ownsVoice || WaitForName == null) return false;
        _awaitingName = true;
        StatusText.Text = _isRussian ? $"Скажите «{AssistantName?.Invoke()}»" : $"Say “{AssistantName?.Invoke()}”";
        try
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(_windowLifetime.Token);
            _pendingName = request;
            _ownsVoice = await WaitForName(request.Token);
            if (!_ownsVoice && !_closed) StatusText.Text = _isRussian ? "Ожидание имени" : "Waiting for name";
            if (_closed) ReleaseVoice();
            return _ownsVoice;
        }
        catch (Exception ex) { _logError(ex); return false; }
        finally { _pendingName = null; _awaitingName = false; }
    }

    private void ReleaseVoice()
    {
        if (!_ownsVoice) return;
        _ownsVoice = false;
        ResumeWake?.Invoke();
    }

    private Action? _activity;

    public void SetActivity(string? text, Action? action)
    {
        _activity = action;
        ActivityText.Text = text ?? "";
        ActivityButton.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
        StatusText.Visibility = action == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ActivityClick(object sender, RoutedEventArgs e) => _activity?.Invoke();

    public void ReportVoice(AssistantState state, string text)
    {
        UpdateHint();
        if (_ownsVoice || _awaitingName || _closed) return;
        SetVisualState(state);
        VoiceText.Text = text;
        VoiceText.Visibility = state != AssistantState.Standby && !string.IsNullOrWhiteSpace(text)
            ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = string.IsNullOrWhiteSpace(text) ? StandbyLabel.Text : text;
    }

    private void ToggleExtra(object sender, RoutedEventArgs e) =>
        Extra.Visibility = Extra.IsVisible ? Visibility.Collapsed : Visibility.Visible;

    private void ToggleTools(object sender, RoutedEventArgs e)
    {
        if (Tools.IsVisible) { CollapseTools(); return; }
        Tools.Visibility = Visibility.Visible;
        MoreButton.Content = Tools.IsVisible ? "\uE738" : "\uE710";
    }

    private bool? _targetMode;
    private readonly DispatcherTimer _transition = new(DispatcherPriority.Render)
        { Interval = TimeSpan.FromMilliseconds(16) };
    public bool IsTransitioning => _transition.IsEnabled;
    private Rect _startBounds, _endBounds;
    private long _startedAt;

    private void ChangeMode(object sender, RoutedEventArgs e) => ShowMode((_targetMode ?? _compact) != true);

    public void ShowMode(bool compact)
    {
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        if ((_targetMode ?? _compact) == compact) return;
        if (compact && !_transition.IsEnabled && ActualWidth >= 900)
            _expanded = new Size(ActualWidth, ActualHeight);

        var work = IsLoaded && WorkAreaForWindow != null
            ? WorkAreaForWindow(new WindowInteropHelper(this).Handle) : SystemParameters.WorkArea;
        double width = Math.Min(compact ? 600 : _expanded.Width, work.Width);
        double height = Math.Min(compact ? 500 : _expanded.Height, work.Height);
        CollapseTools();
        if (!IsLoaded)
        {
            Width = width;
            Height = height;
            return;
        }

        _startBounds = new Rect(Left, Top, ActualWidth, ActualHeight);
        _endBounds = new Rect(
            Math.Clamp(Left + (ActualWidth - width) / 2, work.Left, work.Right - width),
            Math.Clamp(Top + ActualHeight - height, work.Top, work.Bottom - height), width, height);
        _targetMode = compact;
        _startedAt = Environment.TickCount64;
        if (SystemParameters.ClientAreaAnimation) _transition.Start();
        else UpdateBounds(1);
    }

    private void TransitionTick(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Normal || _closed)
        {
            _transition.Stop();
            _targetMode = null;
            return;
        }
        double t = Math.Clamp((Environment.TickCount64 - _startedAt) / 220d, 0, 1);
        UpdateBounds(1 - Math.Pow(1 - t, 3));
    }

    private void UpdateBounds(double progress)
    {
        double Lerp(double a, double b) => a + (b - a) * progress;
        Width = Lerp(_startBounds.Width, _endBounds.Width);
        Height = Lerp(_startBounds.Height, _endBounds.Height);
        Left = Lerp(_startBounds.Left, _endBounds.Left);
        Top = Lerp(_startBounds.Top, _endBounds.Top);
        if (progress >= 1)
        {
            _transition.Stop();
            _targetMode = null;
        }
    }

    private void ApplyResponsiveLayout()
    {
        if (!IsLoaded || _compact == (ActualWidth < 900)) return;
        bool small = ActualWidth < 900;
        _compact = small;
        StartPanel.Margin = small ? new Thickness(6, 4, 4, 4) : new Thickness(6, 14, 4, 20);
        WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(small ? 0 : 45, GridUnitType.Star);
        NeuralPanel.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        Shortcuts.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        VoiceOrb.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
        ChatPanel.Margin = new Thickness(small ? 0 : 12, 0, 0, 0);
        ModeButton.Content = small ? "\uE740" : "\uE73F";
        LocalizeChrome();
        if (SystemParameters.ClientAreaAnimation)
        {
            var span = TimeSpan.FromMilliseconds(180);
            var shift = new TranslateTransform();
            WorkspaceGrid.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, span)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
            WorkspaceGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 1, span) { FillBehavior = FillBehavior.Stop });
        }
    }

    private void LocalizeChrome()
    {
        static void Label(Button button, string text)
        {
            button.ToolTip = text;
            AutomationProperties.SetName(button, text);
        }
        BackButton.Content = _isRussian ? "←  К диалогу" : "←  Chat";
        DashboardButton.Content = _isRussian ? "Инструменты" : "Tools";
        ExtraButton.Content = _isRussian ? "Ещё…" : "More…";
        Label(SettingsButton, _isRussian ? "Настройки" : "Settings");
        Label(MinButton, _isRussian ? "Свернуть" : "Minimize");
        Label(CloseButton, _isRussian ? "Закрыть" : "Close");
        Label(ModeButton, _compact == true ? (_isRussian ? "Развернуть" : "Expand") :
            (_isRussian ? "Компактный режим" : "Compact mode"));
        Label(MoreButton, _isRussian ? "Карточки, голос и настройки" : "Cards, voice and settings");
        TodayButton.Content = _isRussian ? "Сегодня" : "Today";
        WeatherButton.Content = _isRussian ? "Погода" : "Weather";
        MusicButton.Content = _isRussian ? "Музыка" : "Music";
        Label(SendButton, _isRussian ? "Отправить" : "Send");
        PromptHint.Text = _isRussian ? "Спросить Capsul…" : "Ask Capsul…";
        AutomationProperties.SetName(MessageInput, PromptHint.Text);
        ProviderButton.Content = _settings.ProviderName + "  ⌄";
        SetVisualState(_visualState);
    }

    private void SetVisualState(AssistantState state)
    {
        _visualState = state;
        NeuralCore.SetState(state);
        VoiceOrb.SetState(state);
        VisualStateChanged?.Invoke(state);
        StandbyLabel.Text = state switch
        {
            AssistantState.Listening => _isRussian ? "Слушаю" : "Listening",
            AssistantState.Thinking => _isRussian ? "Думаю" : "Thinking",
            AssistantState.Speaking => _isRussian ? "Говорю" : "Speaking",
            AssistantState.Error => _isRussian ? "Ошибка" : "Error",
            AssistantState.Approval => _isRussian ? "Подтвердите" : "Confirm",
            _ => _isRussian ? "Ожидание" : "Standby"
        };
    }

    private readonly Dictionary<Polyline, Queue<double>> _series = new();

    private void Plot(Polyline line, TextBlock label, string name, double? percent)
    {
        if (!_series.TryGetValue(line, out var samples)) _series[line] = samples = new();
        if (percent is not double value || !double.IsFinite(value))
        {
            samples.Clear();
            line.Points.Clear();
            label.Text = name + "   —";
            return;
        }
        value = Math.Clamp(value, 0, 100);
        label.Text = $"{name}   {value:0}%";
        if (samples.Count == 30) samples.Dequeue();
        samples.Enqueue(value);
        int i = 30 - samples.Count;
        double step = Math.Max(0, line.ActualWidth - 2) / 29;
        line.Points = new PointCollection(samples.Select(v => new Point(1 + step * i++, 32 - v * .30)));
    }
}
