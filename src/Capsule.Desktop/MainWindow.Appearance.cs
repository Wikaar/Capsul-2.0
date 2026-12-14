using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Capsule.Core;

namespace Capsule.Desktop;

public partial class MainWindow
{
    private bool? _compact;
    private Size _expanded = new(1160, 700);
    private AssistantState _visualState;
    public event Action<AssistantState>? VisualStateChanged;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || SystemParameters.HighContrast) return;
        var helper = new WindowInteropHelper(this);
        int dark = 1, mica = 2;
        DwmSetWindowAttribute(helper.Handle, 20, ref dark, sizeof(int));
        if (DwmSetWindowAttribute(helper.Handle, 38, ref mica, sizeof(int)) == 0 &&
            HwndSource.FromHwnd(helper.Handle)?.CompositionTarget is { } target)
        {
            target.BackgroundColor = Colors.Transparent;
            Background = Brushes.Transparent;
        }
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private void ToggleTools(object sender, RoutedEventArgs e)
    {
        Tools.Visibility = Tools.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        MoreButton.Content = Tools.IsVisible ? "\uE738" : "\uE710";
    }

    private void ChangeMode(object sender, RoutedEventArgs e) => ShowMode(_compact != true);

    public void ShowMode(bool compact)
    {
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        if (_compact == compact) return;
        if (compact && ActualWidth >= 900) _expanded = new Size(ActualWidth, ActualHeight);
        var work = SystemParameters.WorkArea;
        double width = Math.Min(compact ? 600 : _expanded.Width, work.Width);
        double height = Math.Min(compact ? 500 : _expanded.Height, work.Height);
        if (IsLoaded && work.Contains(new Point(Left + ActualWidth / 2, Top + ActualHeight / 2)))
        {
            Left = Math.Clamp(Left + (ActualWidth - width) / 2, work.Left, work.Right - width);
            Top = Math.Clamp(Top + ActualHeight - height, work.Top, work.Bottom - height);
        }
        Width = width;
        Height = height;
        Tools.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.Content = compact ? "\uE738" : "\uE710";
    }

    private void ApplyResponsiveLayout()
    {
        if (!IsLoaded || _compact == (ActualWidth < 900)) return;
        bool small = ActualWidth < 900;
        _compact = small;
        WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(small ? 0 : 45, GridUnitType.Star);
        NeuralPanel.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        Shortcuts.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        VoiceOrb.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
        ChatPanel.Margin = new Thickness(small ? 0 : 12, 0, 0, 0);
        ModeButton.Content = small ? "\uE740" : "\uE73F";
        LocalizeChrome();
        if (SystemParameters.ClientAreaAnimation)
            WorkspaceGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(180)));
    }

    private void LocalizeChrome()
    {
        static void Label(Button button, string text)
        {
            button.ToolTip = text;
            AutomationProperties.SetName(button, text);
        }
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
