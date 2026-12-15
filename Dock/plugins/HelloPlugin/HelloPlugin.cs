using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CapsulDock.Plugins;

namespace HelloPlugin;

/// <summary>
/// Пример плагина: «сколько дней до Нового года», «подбрось монетку», виджет «Время в мире»
/// и инструмент мозга world_time («сколько сейчас времени в Токио»). Своя страница в «Центре Капсулы»
/// (ICapsulPluginSettings) — галочка «Показывать секунды» для виджета.
/// </summary>
public sealed class HelloPlugin : ICapsulPlugin, ICapsulPluginSettings
{
    private static bool _seconds;
    private static string Format => _seconds ? "HH:mm:ss" : "HH:mm";

    private static readonly (string City, string Zone)[] Cities =
    {
        ("Шверин", "W. Europe Standard Time"),
        ("Москва", "Russian Standard Time"),
        ("Нью-Йорк", "Eastern Standard Time"),
        ("Токио", "Tokyo Standard Time"),
    };

    private readonly Random _random = new();
    private IPluginHost? _host;

    public string Id => "hello-example";
    public string Name => "Пример плагина";
    public string Description => "Дни до Нового года, монетка, виджет «Время в мире» и время в любом городе для мозга.";

    public void Start(IPluginHost host)
    {
        _host = host;
        _seconds = File.Exists(SecondsFlag);

        host.AddCommand(new[] { "сколько дней до нового года", "когда новый год" }, _ =>
        {
            DateTime ny = new(DateTime.Today.Year + 1, 1, 1);
            int days = (ny - DateTime.Today).Days;
            return Task.FromResult<string?>($"До Нового года {days} {Days(days)}.");
        }, "Сколько дней до Нового года");

        host.AddCommand(new[] { "подбрось монетку", "орёл или решка" }, _ =>
            Task.FromResult<string?>(_random.Next(2) == 0 ? "Орёл." : "Решка."));

        host.AddWidget("world-clock", "Время в мире", WorldClock);

        host.AddBrainTool("world_time", "Сколько сейчас времени в городе мира (по-английски названию часового пояса Windows или городу).",
            new Dictionary<string, string> { ["city"] = "Город по-русски: Токио, Нью-Йорк, Москва…" },
            args =>
            {
                string city = args.TryGetValue("city", out string? c) ? c : "";
                foreach ((string name, string zone) in Cities)
                    if (name.Equals(city.Trim(), StringComparison.OrdinalIgnoreCase))
                        return Task.FromResult($"В городе {name} сейчас {Now(zone):HH:mm}");
                return Task.FromResult("Этого города в примере нет — только " + string.Join(", ", Array.ConvertAll(Cities, x => x.City)));
            });

        host.Log("запущен");
    }

    public void Stop() => _host?.Log("остановлен");

    private string SecondsFlag => Path.Combine(_host?.DataFolder ?? Path.GetTempPath(), "seconds.flag");

    /// <summary>Страница плагина в «Центре Капсулы» → «Плагины» → «Настройки». Создаётся при каждом открытии.</summary>
    public FrameworkElement CreateSettingsPage()
    {
        var seconds = new CheckBox { Content = "Показывать секунды в виджете «Время в мире»", IsChecked = _seconds, Margin = new Thickness(0, 8, 0, 0) };
        seconds.Click += (_, _) =>
        {
            _seconds = seconds.IsChecked == true;
            try
            {
                if (_seconds) File.WriteAllText(SecondsFlag, "1");
                else File.Delete(SecondsFlag);
            }
            catch (Exception ex) { _host?.Log("не сохранил настройку: " + ex.Message); }
        };
        return new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "Пример страницы настроек плагина. Города: " + string.Join(", ", Array.ConvertAll(Cities, x => x.City)) + ".", TextWrapping = TextWrapping.Wrap },
                seconds,
            },
        };
    }

    private static string Days(int n) => (n % 10 == 1 && n % 100 != 11) ? "день" : (n % 10 is >= 2 and <= 4 && (n % 100 < 10 || n % 100 >= 20)) ? "дня" : "дней";

    private static DateTime Now(string zone) =>
        TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zone));

    /// <summary>Виджет: каждая строка — город и время, обновляется раз в секунду.</summary>
    private static FrameworkElement WorldClock()
    {
        var panel = new StackPanel { Width = 220 };
        var rows = new List<(TextBlock time, string zone)>();
        foreach ((string city, string zone) in Cities)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var time = new TextBlock { FontSize = 16, Foreground = Brushes.White };
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(time);
            row.Children.Add(new TextBlock { Text = city, FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF)) });
            panel.Children.Add(row);
            rows.Add((time, zone));
        }
        void Tick()
        {
            foreach ((TextBlock time, string zone) in rows) time.Text = Now(zone).ToString(Format);
        }
        Tick();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Tick();
        panel.Loaded += (_, _) => timer.Start();
        panel.Unloaded += (_, _) => timer.Stop();
        return panel;
    }
}
