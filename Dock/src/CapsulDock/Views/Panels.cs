using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CapsulDock.Controls;
using CapsulDock.Services;
using CityResult = WikarIsland.Services.CityResult;
using DayForecast = WikarIsland.Services.DayForecast;
using HourForecast = WikarIsland.Services.HourForecast;
using MediaInfo = WikarIsland.Services.MediaInfo;
using WeatherData = WikarIsland.Services.WeatherData;
using WeatherIcon = WikarIsland.Controls.WeatherIcon;
using WeatherService = WikarIsland.Services.WeatherService;

namespace CapsulDock.Views;

/// <summary>
/// Содержимое виджетов. Одни и те же панели показываются и во всплывающих окнах дока,
/// и в виджетах на рабочем столе. Подписка на данные — только пока панель на экране.
/// </summary>
public abstract class LivePanel : StackPanel
{
    protected static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    protected LivePanel()
    {
        Loaded += (_, _) =>
        {
            Subscribe();
            Refresh();
        };
        Unloaded += (_, _) => Unsubscribe();
    }

    protected abstract void Subscribe();
    protected abstract void Unsubscribe();
    protected abstract void Refresh();

    protected static T Res<T>(string key) => (T)Application.Current.Resources[key];

    public static TextBlock Text(string text, double size, bool sub = false, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"],
        Foreground = (Brush)Application.Current.Resources[sub ? "SubTextBrush" : "TextBrush"],
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    public static Button Glyph(string glyph, Action click, double size = 14)
    {
        var b = new Button { Content = glyph, FontSize = size, Style = (Style)Application.Current.Resources["RoundButton"] };
        b.Click += (_, _) => click();
        return b;
    }

    public static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];
}

// =====================================================================================
// Часы
// =====================================================================================

/// <summary>Большие часы: время, секунды, дата.</summary>
public sealed class ClockPanel : LivePanel
{
    private readonly TextBlock _time = Text("", 64, weight: FontWeights.Light);
    private readonly TextBlock _seconds = Text("", 22, sub: true);
    private readonly TextBlock _date = Text("", 15, sub: true);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public ClockPanel()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _seconds.VerticalAlignment = VerticalAlignment.Bottom;
        _seconds.Margin = new Thickness(6, 0, 0, 12);
        row.Children.Add(_time);
        row.Children.Add(_seconds);
        Children.Add(row);
        _date.HorizontalAlignment = HorizontalAlignment.Center;
        _date.Margin = new Thickness(0, -6, 0, 0);
        Children.Add(_date);
        _timer.Tick += (_, _) => Refresh();
    }

    protected override void Subscribe() => _timer.Start();
    protected override void Unsubscribe() => _timer.Stop();

    protected override void Refresh()
    {
        DateTime now = DateTime.Now;
        _time.Text = now.ToString("HH:mm", Ru);
        _seconds.Text = now.ToString("ss", Ru);
        _date.Text = Capitalize(now.ToString("dddd, d MMMM", Ru));
    }
}

/// <summary>Календарь месяца с листанием.</summary>
public sealed class MonthView : StackPanel
{
    private DateTime _month;
    private Func<DateTime, string?>? _marks;
    private DateTime? _selected;

    /// <summary>Листнули месяц — виджет календаря подгружает его события.</summary>
    public event Action<DateTime>? MonthChanged;

    /// <summary>Нажали на день — показать его события.</summary>
    public event Action<DateTime>? DayClicked;

    public DateTime Month => _month;

    /// <summary>Отметки событий: для дня — цвет точки (#RRGGBB) или null. Перерисовывает месяц.</summary>
    public void SetMarks(Func<DateTime, string?>? marks, DateTime? selected)
    {
        _marks = marks;
        _selected = selected;
        Render();
    }
    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly UniformGrid _days = new() { Columns = 7, Rows = 6 };
    private readonly TextBlock _today;

    public MonthView()
    {
        _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        Width = 280;
        TextElementSetup();

        _today = new TextBlock
        {
            FontSize = 13,
            Foreground = (Brush)Application.Current.Resources["SubTextBrush"],
            Margin = new Thickness(2, 0, 0, 10),
        };
        Children.Add(_today);

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var prev = Nav("", -1);
        var next = Nav("", 1);
        DockPanel.SetDock(prev, Dock.Left);
        DockPanel.SetDock(next, Dock.Right);
        header.Children.Add(prev);
        header.Children.Add(next);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        header.Children.Add(_title);
        Children.Add(header);

        var week = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 4) };
        foreach (string d in new[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" })
            week.Children.Add(new TextBlock
            {
                Text = d, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["SubTextBrush"],
            });
        Children.Add(week);
        Children.Add(_days);
        Render();
        // виджет может висеть на рабочем столе сутками — после полуночи перерисовать «сегодня»
        var midnight = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        DateTime shown = DateTime.Today;
        midnight.Tick += (_, _) =>
        {
            if (DateTime.Today == shown) return;
            shown = DateTime.Today;
            _month = new DateTime(shown.Year, shown.Month, 1);
            Render();
            MonthChanged?.Invoke(_month);
        };
        Loaded += (_, _) => midnight.Start();
        Unloaded += (_, _) => midnight.Stop();
    }

    private void TextElementSetup()
    {
        System.Windows.Documents.TextElement.SetForeground(this, (Brush)Application.Current.Resources["TextBrush"]);
        System.Windows.Documents.TextElement.SetFontFamily(this, (FontFamily)Application.Current.Resources["UiFont"]);
    }

    private Button Nav(string glyph, int delta)
    {
        var b = new Button { Content = glyph, FontSize = 11, Style = (Style)Application.Current.Resources["RoundButton"], Width = 28, Height = 28 };
        b.Click += (_, _) =>
        {
            _month = _month.AddMonths(delta);
            Render();
            MonthChanged?.Invoke(_month);
        };
        return b;
    }

    private void Render()
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        _today.Text = LivePanel.Capitalize(DateTime.Today.ToString("dddd, d MMMM yyyy", ru));
        _title.Text = LivePanel.Capitalize(ru.DateTimeFormat.GetMonthName(_month.Month)) + " " + _month.Year;
        _days.Children.Clear();
        int shift = ((int)_month.DayOfWeek + 6) % 7; // понедельник — первый
        DateTime start = _month.AddDays(-shift);
        for (int i = 0; i < 42; i++)
        {
            DateTime d = start.AddDays(i);
            bool today = d == DateTime.Today;
            bool other = d.Month != _month.Month;
            bool weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            string? mark = _marks?.Invoke(d);
            bool selected = _selected == d && !today;
            var cell = new Border
            {
                Width = 32,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Background = today ? (Brush)Application.Current.Resources["AccentBrush"]
                    : selected ? new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent,
                Cursor = DayClicked != null ? System.Windows.Input.Cursors.Hand : null,
                Child = new TextBlock
                {
                    Text = d.Day.ToString(),
                    FontSize = 13,
                    FontWeight = today ? FontWeights.SemiBold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = other ? 0.3 : 1,
                    Foreground = weekend && !today
                        ? new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x8A))
                        : (Brush)Application.Current.Resources["TextBrush"],
                },
            };
            // день с событиями — точка под числом (цвет календаря или акцент)
            if (mark != null)
            {
                var grid = new Grid();
                UIElement number = cell.Child;
                cell.Child = null; // число переезжает в сетку с точкой
                grid.Children.Add(number);
                Brush dot = (Brush)Application.Current.Resources["AccentBrush"];
                if (mark.Length > 0)
                    try { dot = new SolidColorBrush((Color)ColorConverter.ConvertFromString(mark)); } catch { /* цвет не разобрался — акцент */ }
                grid.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Fill = today ? Brushes.White : dot,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, 2),
                });
                cell.Child = grid;
            }
            DateTime day = d;
            cell.MouseLeftButtonUp += (_, e) =>
            {
                if (DayClicked == null) return;
                e.Handled = true;
                DayClicked(day);
            };
            _days.Children.Add(cell);
        }
    }
}

// =====================================================================================
// Погода
// =====================================================================================

public sealed class WeatherPanel : LivePanel
{
    private readonly bool _withSearch;

    /// <param name="withSearch">Показывать поле смены города (во всплывающем окне дока).</param>
    public WeatherPanel(bool withSearch)
    {
        _withSearch = withSearch;
        Width = 330;
    }

    protected override void Subscribe() => App.Weather.Changed += Refresh;
    protected override void Unsubscribe() => App.Weather.Changed -= Refresh;

    protected override void Refresh()
    {
        Children.Clear();
        WeatherData? w = App.Weather.Current;
        if (w != null)
        {
            Children.Add(Text(w.City, 13, sub: true));
            var now = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
            now.Children.Add(new WeatherIcon { Symbol = w.Symbol, Width = 60, Height = 60 });
            var big = Text(w.TempText, 40, weight: FontWeights.Light);
            big.Margin = new Thickness(10, 0, 14, 0);
            big.VerticalAlignment = VerticalAlignment.Center;
            now.Children.Add(big);
            var desc = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            desc.Children.Add(Text(w.Text, 14));
            desc.Children.Add(Text($"Ощущается как {Math.Round(w.Feels):0}°", 12, sub: true));
            now.Children.Add(desc);
            Children.Add(now);
            Children.Add(Text($"Ветер {w.Wind:0.#} м/с · Влажность {w.Humidity:0}%", 12, sub: true));

            var hours = new UniformGrid { Rows = 1, Columns = 6, Margin = new Thickness(0, 12, 0, 4) };
            foreach (HourForecast h in w.Hours.Take(6))
            {
                var col = new StackPanel();
                var t = Text(h.Time.ToString("HH:mm"), 11, sub: true);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(t);
                col.Children.Add(new WeatherIcon { Symbol = h.Symbol, Width = 26, Height = 26, Margin = new Thickness(0, 3, 0, 3) });
                var v = Text($"{Math.Round(h.Temp):0}°", 13);
                v.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(v);
                hours.Children.Add(col);
            }
            Children.Add(hours);

            Children.Add(new Border { Height = 1, Background = Res<Brush>("DividerBrush"), Margin = new Thickness(0, 8, 0, 6) });
            foreach (DayForecast d in w.Days.Take(6))
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
                string day = d.Date == DateTime.Today ? "Сегодня" : d.Date.ToString("ddd, d MMM", Ru).TrimEnd('.');
                row.Children.Add(Text(Capitalize(day), 13));
                var icon = new WeatherIcon { Symbol = d.Symbol, Width = 22, Height = 22 };
                Grid.SetColumn(icon, 1);
                row.Children.Add(icon);
                var range = Text($"{Math.Round(d.Min):0}° … {Math.Round(d.Max):0}°", 13);
                range.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(range, 2);
                row.Children.Add(range);
                Children.Add(row);
            }
        }
        else
        {
            Children.Add(Text("Погода", 16, weight: FontWeights.SemiBold));
            Children.Add(Text(WikarIsland.App.Settings.WeatherLat == null
                ? (_withSearch ? "Укажите город — погода будет обновляться сама." : "Город выбирается в настройках дока или в виджете погоды в доке.")
                : "Загружаю…", 12, sub: true));
        }
        if (_withSearch) Children.Add(CitySearch());
    }

    /// <summary>Поле «Город»: поиск через геокодер Open-Meteo, выбор из списка.</summary>
    public static StackPanel CitySearch()
    {
        var box = new TextBox { Style = (Style)Application.Current.Resources["GlassTextBox"] };
        var find = new Button { Content = "Найти", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(8, 0, 0, 0) };
        var results = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(find, Dock.Right);
        row.Children.Add(find);
        row.Children.Add(box);

        async void Search()
        {
            string q = box.Text.Trim();
            if (q.Length < 2) return;
            results.Children.Clear();
            results.Children.Add(Text("Ищу…", 12, sub: true));
            try
            {
                var found = await WeatherService.SearchAsync(q);
                results.Children.Clear();
                if (found.Count == 0) results.Children.Add(Text("Ничего не найдено", 12, sub: true));
                foreach (CityResult c in found)
                {
                    var pick = new Button
                    {
                        Content = c.Full,
                        Style = (Style)Application.Current.Resources["PillButton"],
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 2, 0, 2),
                    };
                    pick.Click += async (_, _) =>
                    {
                        // город один на весь Capsul Dock — в настройках ядра Капсулы
                        var s = WikarIsland.App.Settings;
                        s.WeatherCity = c.Name;
                        s.WeatherLat = c.Lat;
                        s.WeatherLon = c.Lon;
                        s.Save();
                        results.Children.Clear();
                        results.Children.Add(Text($"Выбран город: {c.Name}", 12, sub: true));
                        await App.Weather.RefreshAsync();
                    };
                    results.Children.Add(pick);
                }
            }
            catch (Exception ex)
            {
                results.Children.Clear();
                results.Children.Add(Text("Нет связи: " + ex.Message, 12, sub: true));
            }
        }

        find.Click += (_, _) => Search();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Search();
        };
        string? city = WikarIsland.App.Settings.WeatherCity;
        var title = Text(city == null ? "Город" : $"Город: {city}. Другой:", 12, sub: true);
        title.Margin = new Thickness(0, 12, 0, 0);
        var panel = new StackPanel();
        panel.Children.Add(title);
        panel.Children.Add(row);
        panel.Children.Add(results);
        return panel;
    }
}

// =====================================================================================
// Музыка
// =====================================================================================

public sealed class MusicPanel : LivePanel
{
    private readonly double _cover;

    public MusicPanel(double coverSize = 208)
    {
        _cover = coverSize;
        Width = coverSize + 32;
    }

    protected override void Subscribe() => App.Media.TrackChanged += Refresh;
    protected override void Unsubscribe() => App.Media.TrackChanged -= Refresh;

    protected override void Refresh()
    {
        Children.Clear();
        MediaInfo? m = App.Media.Current;
        if (m == null)
        {
            var none = Text("Сейчас ничего не играет", 14, sub: true);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            none.Margin = new Thickness(0, 20, 0, 20);
            Children.Add(none);
            return;
        }
        Children.Add(new Border
        {
            Width = _cover,
            Height = _cover,
            CornerRadius = new CornerRadius(14),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = m.Cover != null ? new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill } : Res<Brush>("TileBrush"),
        });
        var title = Text(m.Title, 15, weight: FontWeights.SemiBold);
        title.Margin = new Thickness(0, 12, 0, 0);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(title);
        var artist = Text(m.Artist, 13, sub: true);
        artist.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(artist);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        controls.Children.Add(Big(Glyph("", () => App.Media.Previous(), 18)));
        controls.Children.Add(Big(Glyph(m.IsPlaying ? "" : "", () => App.Media.PlayPause(), 22)));
        controls.Children.Add(Big(Glyph("", () => App.Media.Next(), 18)));
        Children.Add(controls);
    }

    private static Button Big(Button b)
    {
        b.Width = b.Height = 48;
        b.Margin = new Thickness(6, 0, 6, 0);
        return b;
    }
}

// =====================================================================================
// Система
// =====================================================================================

public sealed class SystemPanel : LivePanel
{
    private const double BarWidth = 260;
    private static readonly Color CpuColor = Color.FromRgb(0x5E, 0xA0, 0xFF);
    private static readonly Color RamColor = Color.FromRgb(0xA7, 0x78, 0xFF);
    private static readonly Color GpuColor = Color.FromRgb(0xFF, 0x9F, 0x43);
    public static Color[] Colors => new[] { CpuColor, RamColor, GpuColor };

    private readonly TextBlock _cpu, _ram, _gpu, _net;
    private readonly Rectangle _cpuFill, _ramFill, _gpuFill;

    public SystemPanel(bool withVolume)
    {
        Width = BarWidth;
        (_cpu, _cpuFill) = Row("Процессор", CpuColor);
        (_ram, _ramFill) = Row("Память", RamColor);
        (_gpu, _gpuFill) = Row("Видеокарта", GpuColor);
        var net = Text("Сеть", 12, sub: true);
        net.Margin = new Thickness(0, 12, 0, 2);
        Children.Add(net);
        _net = Text("", 14);
        Children.Add(_net);
        if (withVolume) Children.Add(VolumeRow());
    }

    /// <summary>Своё имя в датчиках Капсулы (LibreHardwareMonitor): опрос идёт, пока открыт хоть один такой виджет.</summary>
    private readonly string _sensorHolder = "dock-widget-" + Guid.NewGuid().ToString("N");

    private bool _sensorsOn;

    protected override void Subscribe()
    {
        App.Stats.Updated += Refresh;
        StartSensors();
    }

    /// <summary>
    /// Температура и частота — из датчиков Капсулы (процессор — с правами администратора и PawnIO или через помощник CapsulSensors).
    /// Виджеты рабочего стола появляются раньше, чем запускается Капсула, — тогда подключаемся при следующем обновлении.
    /// </summary>
    private void StartSensors()
    {
        if (_sensorsOn || !WikarIsland.App.Started) return;
        WikarIsland.App.SystemMonitor.Start(_sensorHolder);
        _sensorsOn = true;
    }

    protected override void Unsubscribe()
    {
        App.Stats.Updated -= Refresh;
        if (_sensorsOn) WikarIsland.App.SystemMonitor.Stop(_sensorHolder);
        _sensorsOn = false;
    }

    /// <summary>« · 54° · 4.6 ГГц» — что датчики Капсулы знают о чипе.</summary>
    private static string Extra(WikarIsland.Services.ChipStats? chip)
    {
        if (chip == null) return "";
        string t = chip.Temperature is double c ? $" · {c:0}°" : "";
        if (chip.ClockMHz is double mhz && mhz > 0) t += $" · {mhz / 1000:0.0} ГГц";
        return t;
    }

    protected override void Refresh()
    {
        StartSensors();
        SystemStats s = App.Stats;
        WikarIsland.Services.SystemSnapshot? sensors = WikarIsland.App.Started ? WikarIsland.App.SystemMonitor.Current : null;
        var sample = s.Sample;
        Set(_cpu, _cpuFill, sample?.CpuPercent ?? 0,
            (sample?.CpuPercent is double cpu ? $"{cpu:0}%" : "нет данных") + Extra(sensors?.Cpu));
        Set(_ram, _ramFill, sample?.MemoryTotalBytes is > 0 ? s.Ram : 0,
            sample?.MemoryTotalBytes is > 0 ? $"{s.RamUsedGb:0.0} / {s.RamTotalGb:0.0} ГБ" : "нет данных");
        Set(_gpu, _gpuFill, s.Gpu ?? 0, (s.Gpu is double g ? $"{g:0}%" : "нет данных") + Extra(sensors?.Gpu));
        _cpu.ToolTip = sensors is { Cpu.Temperature: null }
            ? (sensors.IsAdmin ? "Температура процессора: нужен драйвер PawnIO"
                : "Температура процессора: включите датчик в настройках Дока (нужны права администратора и драйвер PawnIO)")
            : null;
        _net.Text = $"↓ {SystemStats.Speed(s.Down)}   ↑ {SystemStats.Speed(s.Up)}";
    }

    private static void Set(TextBlock text, Rectangle fill, double percent, string value)
    {
        text.Text = value;
        fill.Width = Math.Clamp(percent, 0, 100) / 100 * BarWidth;
    }

    private (TextBlock value, Rectangle fill) Row(string name, Color color)
    {
        var head = new DockPanel { Margin = new Thickness(0, 6, 0, 4) };
        var value = Text("", 13);
        DockPanel.SetDock(value, Dock.Right);
        head.Children.Add(value);
        head.Children.Add(Text(name, 13));
        Children.Add(head);
        var track = new Grid { Height = 6 };
        track.Children.Add(new Rectangle { RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)) });
        var fill = new Rectangle { RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        track.Children.Add(fill);
        Children.Add(track);
        return (value, fill);
    }

    private static FrameworkElement VolumeRow()
    {
        var panel = new StackPanel();
        var title = Text("Громкость", 12, sub: true);
        title.Margin = new Thickness(0, 14, 0, 4);
        panel.Children.Add(title);
        var row = new DockPanel();
        var mute = Glyph(App.Stats.Muted ? "" : "", () => { }, 15);
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = App.Stats.Volume ?? 0, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
        var value = Text($"{slider.Value:0}", 13);
        value.Width = 30;
        value.TextAlignment = TextAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        mute.Click += (_, _) =>
        {
            App.Stats.Muted = !App.Stats.Muted;
            mute.Content = App.Stats.Muted ? "" : "";
        };
        slider.ValueChanged += (_, e) =>
        {
            App.Stats.Volume = e.NewValue;
            value.Text = $"{e.NewValue:0}";
        };
        DockPanel.SetDock(mute, Dock.Left);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(mute);
        row.Children.Add(value);
        row.Children.Add(slider);
        if (App.Stats.Volume == null) row.IsEnabled = false;
        panel.Children.Add(row);
        return panel;
    }
}
