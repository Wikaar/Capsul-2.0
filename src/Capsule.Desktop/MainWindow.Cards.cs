using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Capsule.Desktop;

public enum CardKind { Today, Weather, Music }
public sealed record LocalCard(string Heading, IReadOnlyList<(string Label, string Value)> Rows,
    params (string Title, Action Execute)[] Actions);

public partial class MainWindow
{
    public Func<CardKind, bool, Task<LocalCard>>? ReadCard { get; init; }

    private async void ShowCard(object sender, RoutedEventArgs e)
    {
        if (ReadCard == null || sender is not Button button) return;
        var kind = button == TodayButton || button.Tag is "Today" ? CardKind.Today :
            button == WeatherButton || button.Tag is "Weather" ? CardKind.Weather : CardKind.Music;
        button.IsEnabled = false;
        try
        {
            var card = await ReadCard(kind, _isRussian);
            if (_closed) return;
            var content = new StackPanel();
            var container = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(150, 31, 48, 80)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(67, 87, 124)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18),
                Padding = new Thickness(15), Margin = new Thickness(0, 0, 0, 14), Child = content
            };
            var close = new Button { Content = "×", ToolTip = _isRussian ? "Убрать" : "Dismiss" };
            close.Click += (_, _) => ChatMessages.Children.Remove(container);
            var header = new DockPanel();
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(new TextBlock { Text = card.Heading, FontSize = 17, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(header);
            foreach (var (label, value) in card.Rows)
            {
                var row = new DockPanel { Margin = new Thickness(0, 7, 0, 7) };
                row.Children.Add(new TextBlock { Text = label, Width = 92, Foreground = Brushes.PaleTurquoise,
                    TextWrapping = TextWrapping.Wrap });
                row.Children.Add(new TextBlock { Text = value, FontSize = 14, TextWrapping = TextWrapping.Wrap });
                content.Children.Add(row);
            }
            var actions = new WrapPanel();
            foreach (var (title, execute) in card.Actions)
            {
                var action = new Button { Content = title };
                action.Click += (_, _) =>
                {
                    try { execute(); }
                    catch (Exception ex) { _logError(ex); action.IsEnabled = false; }
                };
                actions.Children.Add(action);
            }
            content.Children.Add(actions);
            ChatMessages.Children.Add(container);
            ChatScroll.ScrollToEnd();
        }
        catch (Exception ex)
        {
            _logError(ex);
            if (!_closed) AddMessage("Capsul", _isRussian ? "Данные недоступны" : "Data unavailable", false, true);
        }
        finally { button.IsEnabled = true; }
    }
}
