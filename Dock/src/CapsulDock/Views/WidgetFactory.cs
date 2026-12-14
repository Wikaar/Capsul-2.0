using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>Все виды виджетов Дока: для рабочего стола и для Капс-экрана (и виджеты DLL-плагинов).</summary>
public static class WidgetFactory
{
    private static readonly (string Kind, string Title)[] BuiltIn =
    {
        ("clock", "Часы"),
        ("calendar", "Календарь"),
        ("weather", "Погода"),
        ("music", "Музыка"),
        ("system", "Система"),
        ("claude", "Расход Claude"),
        ("chat", "Чат с помощником"),
    };

    /// <summary>Встроенные виджеты и виджеты включённых плагинов (вид «plugin:id:kind»).</summary>
    public static (string Kind, string Title)[] Kinds => BuiltIn.Concat(PluginHost.WidgetKinds).ToArray();

    public static UIElement Build(string kind) => kind switch
    {
        "calendar" => new CalendarWidget(),
        "weather" => new WeatherPanel(withSearch: false),
        "music" => new MusicPanel(coverSize: 180),
        "system" => new SystemPanel(withVolume: false),
        "claude" => new ClaudeUsagePanel(),
        "chat" => new ChatPanel(),
        _ when kind.StartsWith("plugin:", System.StringComparison.Ordinal) => PluginHost.CreateWidget(kind) ?? Missing(),
        _ => new ClockPanel(),
    };

    /// <summary>Виджет для Капс-экрана: где нужно — компактнее, чем на рабочем столе.</summary>
    public static UIElement BuildCaps(string kind) => kind switch
    {
        "claude" => new ClaudeSummaryPanel(),
        _ => Build(kind),
    };

    /// <summary>Плагин виджета выключен или удалён — карточка остаётся, чтобы её можно было убрать.</summary>
    private static UIElement Missing() => new TextBlock
    {
        Text = "Плагин этого виджета выключен или удалён.\nПравый клик → «Убрать».",
        Width = 220,
        TextWrapping = TextWrapping.Wrap,
        Foreground = (System.Windows.Media.Brush)Application.Current.Resources["SubTextBrush"],
    };
}
