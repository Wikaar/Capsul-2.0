using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CapsulDock.Controls;
using CapsulDock.Services;
using MediaInfo = WikarIsland.Services.MediaInfo;

namespace CapsulDock.Views;

/// <summary>Плитка виджета в доке. По нажатию над ней открывается окошко с подробностями.</summary>
public abstract class WidgetTile : Border
{
    protected static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    protected readonly double Base;
    private Popup? _popup;
    private DateTime _closedAt;

    protected WidgetTile(double baseSize, double widthFactor)
    {
        Base = baseSize;
        Height = baseSize;
        Width = baseSize * widthFactor;
        VerticalAlignment = VerticalAlignment.Bottom;
        CornerRadius = new CornerRadius(baseSize * 0.24);
        Background = Res<Brush>("TileBrush");
        Cursor = Cursors.Hand;
        ClipToBounds = true;
        MouseEnter += (_, _) => Background = Res<Brush>("TileHoverBrush");
        MouseLeave += (_, _) => Background = Res<Brush>("TileBrush");
    }

    protected static T Res<T>(string key) => (T)Application.Current.Resources[key];

    public bool IsPopupOpen => _popup?.IsOpen == true;

    public void ClosePopup()
    {
        if (_popup != null) _popup.IsOpen = false;
    }

    /// <summary>
    /// Не закрывать окошко, когда фокус уходит к другой программе (пока открыто меню значка трея).
    /// После false окошко снова закрывается щелчком мимо него.
    /// </summary>
    public void HoldPopup(bool hold)
    {
        if (_popup is { IsOpen: true }) _popup.StaysOpen = hold;
    }

    /// <summary>Отписаться от сервисов — плитку убрали из дока.</summary>
    public virtual void Detach() => ClosePopup();

    /// <summary>Содержимое всплывающего окна (создаётся при каждом открытии).</summary>
    protected abstract UIElement BuildPopup();

    protected virtual void OnPopupClosed() { }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        // окно только что закрылось этим же нажатием — не открываем снова
        if ((DateTime.Now - _closedAt).TotalMilliseconds < 250) return;
        OpenPopup();
    }

    protected void OpenPopup()
    {
        if (_popup == null)
        {
            _popup = new Popup
            {
                AllowsTransparency = true,
                StaysOpen = false,
                PopupAnimation = PopupAnimation.Fade,
                PlacementTarget = this,
                Placement = PlacementMode.Custom,
                CustomPopupPlacementCallback = (popup, target, _) => new[]
                {
                    new CustomPopupPlacement(new Point((target.Width - popup.Width) / 2, -popup.Height - 4), PopupPrimaryAxis.Horizontal),
                },
            };
            _popup.Closed += (_, _) =>
            {
                _closedAt = DateTime.Now;
                OnPopupClosed();
            };
        }
        _popup.Child = new Border
        {
            Background = Res<Brush>("PopupBrush"),
            BorderBrush = Res<Brush>("GlassBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(16),
            Margin = new Thickness(14),
            Effect = Res<System.Windows.Media.Effects.Effect>("SoftShadow"),
            Child = BuildPopup(),
        }.WithFont();
        _popup.IsOpen = true;
    }

    // ---------- помощники разметки ----------

    protected static TextBlock Text(string text, double size, bool sub = false, FontWeight? weight = null) =>
        LivePanel.Text(text, size, sub, weight);

    protected static Button Glyph(string glyph, Action click, double size = 14) => LivePanel.Glyph(glyph, click, size);
}

internal static class PopupBorderExtensions
{
    public static Border WithFont(this Border b)
    {
        TextElement.SetFontFamily(b, (FontFamily)Application.Current.Resources["UiFont"]);
        TextElement.SetForeground(b, (Brush)Application.Current.Resources["TextBrush"]);
        return b;
    }
}

// =====================================================================================
// Плитки виджетов в доке
// =====================================================================================

public sealed class MusicWidget : WidgetTile
{
    private readonly Border _cover;
    private readonly TextBlock _title;
    private readonly TextBlock _artist;
    private readonly Button _play;

    public MusicWidget(double baseSize) : base(baseSize, 3.4)
    {
        _cover = new Border
        {
            Width = baseSize * 0.74,
            Height = baseSize * 0.74,
            CornerRadius = new CornerRadius(baseSize * 0.14),
            Background = Res<Brush>("TileHoverBrush"),
            Margin = new Thickness(baseSize * 0.13, 0, baseSize * 0.12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _title = Text("", baseSize * 0.22, weight: FontWeights.SemiBold);
        _artist = Text("", baseSize * 0.19, sub: true);
        _play = Glyph("\uE768", () => App.Media.PlayPause(), baseSize * 0.26);
        _play.Width = _play.Height = baseSize * 0.62;
        _play.Margin = new Thickness(0, 0, baseSize * 0.08, 0);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } };
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(_play, 2);
        grid.Children.Add(_cover);
        grid.Children.Add(texts);
        grid.Children.Add(_play);
        Child = grid;

        App.Media.TrackChanged += Update;
        Update();
    }

    public override void Detach()
    {
        base.Detach();
        App.Media.TrackChanged -= Update;
    }

    private void Update()
    {
        MediaInfo? m = App.Media.Current;
        // нечего показывать — плитка не занимает место в доке
        Visibility = m == null ? Visibility.Collapsed : Visibility.Visible;
        if (m == null)
        {
            ClosePopup();
            return;
        }
        _title.Text = m.Title;
        _artist.Text = m.Artist;
        _play.Content = m.IsPlaying ? "\uE769" : "\uE768";
        _cover.Background = m.Cover != null
            ? new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill }
            : Res<Brush>("TileHoverBrush");
        ToolTip = string.IsNullOrEmpty(m.Artist) ? m.Title : $"{m.Artist} — {m.Title}";
    }

    protected override UIElement BuildPopup() => new MusicPanel();
}

// =====================================================================================
// Скрытые значки (трей)
// =====================================================================================

/// <summary>
/// «Скрытые значки» — все значки области уведомлений (Discord, Steam, антивирус…), раз панель задач Windows спрятана.
/// Нажатия передаются самим программам: левая кнопка — как обычно, правая — их меню.
/// </summary>
public sealed class TrayWidget : WidgetTile
{
    public TrayWidget(double baseSize) : base(baseSize, 0.62)
    {
        var glyph = Text("\uE70E", baseSize * 0.3);
        glyph.FontFamily = new FontFamily("Segoe MDL2 Assets");
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        Child = glyph;
        ToolTip = "Скрытые значки";
    }

    protected override UIElement BuildPopup() => new TrayPanel(ClosePopup, HoldPopup);
}

/// <summary>Сетка значков трея (ManagedShell NotificationArea).</summary>
public sealed class TrayPanel : WrapPanel
{
    private static readonly Guid[] Skip =
    {
        // громкость и сеть показывает соседний виджет
        new(ManagedShell.WindowsTray.NotificationArea.VOLUME_GUID),
        new(ManagedShell.WindowsTray.NotificationArea.NETWORK_GUID),
    };

    private readonly Action _close;
    private readonly Action<bool> _hold;
    private DispatcherTimer? _menuWatch;

    public TrayPanel(Action close, Action<bool> hold)
    {
        _close = close;
        _hold = hold;
        MaxWidth = 6 * 44;
        Loaded += (_, _) =>
        {
            if (App.Shell?.NotificationArea?.TrayIcons is { } icons) icons.CollectionChanged += OnChanged;
            Fill();
        };
        Unloaded += (_, _) =>
        {
            if (App.Shell?.NotificationArea?.TrayIcons is { } icons) icons.CollectionChanged -= OnChanged;
            _menuWatch?.Stop();
        };
    }

    /// <summary>Открыто ли сейчас обычное меню Windows (класс окна #32768) — так выглядят меню почти всех значков трея.</summary>
    private static bool NativeMenuOpen()
    {
        bool found = false;
        var cls = new System.Text.StringBuilder(16);
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            cls.Clear();
            Native.GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() != "#32768") return true;
            found = true;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// Правый щелчок: окошко со значками остаётся открытым, пока открыто меню программы.
    /// Выбрали пункт, и программа открыла окно — окошко закрывается; закрыли меню (Esc, щелчок мимо) — остаётся.
    /// Если программа рисует меню сама (не меню Windows), окошко закрывается, как раньше, чтобы его не перекрыть.
    /// </summary>
    private void WatchMenu()
    {
        _menuWatch?.Stop();
        _hold(true);
        DateTime started = DateTime.Now;
        bool sawMenu = false;
        _menuWatch = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
        _menuWatch.Tick += (_, _) =>
        {
            if (NativeMenuOpen()) { sawMenu = true; return; }
            // меню программы появляется не сразу
            if (!sawMenu && (DateTime.Now - started).TotalMilliseconds < 700) return;
            _menuWatch!.Stop();
            if (!sawMenu) { _close(); return; }
            IntPtr fg = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(fg, out uint pid);
            bool appWindowOpened = fg != IntPtr.Zero && Native.IsWindowVisible(fg) && pid != (uint)Environment.ProcessId;
            if (appWindowOpened) _close();
            else _hold(false);
        };
        _menuWatch.Start();
    }

    private void OnChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        Dispatcher.BeginInvoke(new Action(Fill));

    private void Fill()
    {
        Children.Clear();
        var icons = App.Shell?.NotificationArea?.TrayIcons;
        if (icons == null || App.Shell!.NotificationArea.IsFailed)
        {
            Children.Add(LivePanel.Text("Значки трея недоступны", 13, sub: true));
            return;
        }
        foreach (ManagedShell.WindowsTray.NotifyIcon icon in icons.ToList())
        {
            if (icon.IsHidden || Skip.Contains(icon.GUID)) continue;
            ManagedShell.WindowsTray.NotifyIcon ni = icon;
            var img = new Image { Source = ni.Icon, Width = 20, Height = 20, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var cell = new Border
            {
                Width = 40,
                Height = 40,
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = img,
                ToolTip = string.IsNullOrWhiteSpace(ni.Title) ? null : ni.Title,
            };
            cell.MouseEnter += (_, _) => cell.Background = (Brush)Application.Current.Resources["TileHoverBrush"];
            cell.MouseLeave += (_, _) => cell.Background = Brushes.Transparent;
            // как в RetroBar: правая и средняя кнопки — «нажатие» сразу, левая — при отпускании
            cell.MouseDown += (_, e) =>
            {
                e.Handled = true;
                if (e.ChangedButton != MouseButton.Left)
                    ni.IconMouseDown(e.ChangedButton, ManagedShell.Common.Helpers.MouseHelper.GetCursorPositionParam(), System.Windows.Forms.SystemInformation.DoubleClickTime);
            };
            cell.MouseUp += (_, e) =>
            {
                e.Handled = true;
                uint pos = ManagedShell.Common.Helpers.MouseHelper.GetCursorPositionParam();
                int dbl = System.Windows.Forms.SystemInformation.DoubleClickTime;
                if (e.ChangedButton == MouseButton.Left)
                {
                    ni.IconMouseDown(e.ChangedButton, pos, dbl);
                    // левый щелчок обычно открывает окно программы — окошко со значками закрываем
                    _close();
                }
                else
                {
                    WatchMenu();
                }
                ni.IconMouseUp(e.ChangedButton, pos, dbl);
            };
            Children.Add(cell);
        }
        if (Children.Count == 0) Children.Add(LivePanel.Text("Нет значков", 13, sub: true));
    }
}

// =====================================================================================
// Раскладка, сеть, громкость
// =====================================================================================

/// <summary>Маленькая плитка справа: язык ввода (нажатие — переключить), сеть, громкость (колесо — громче/тише).</summary>
public sealed class StatusWidget : WidgetTile
{
    private readonly DockWindow _dock;
    private readonly Button _lang;
    private readonly Button _net;
    private readonly Button _vol;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };

    public StatusWidget(double baseSize, DockWindow dock) : base(baseSize, 2.25)
    {
        _dock = dock;
        _lang = Part("", () => KeyboardLayouts.Next(InputTarget()), false);
        _lang.FontFamily = Res<FontFamily>("UiFont");
        _lang.FontWeight = FontWeights.SemiBold;
        _lang.FontSize = baseSize * 0.24;
        _lang.ToolTip = "Язык ввода — нажмите, чтобы переключить";
        _net = Part("\uE701", () => NetworkState.OpenFlyout(), true);
        _vol = Part("\uE767", OpenPopup, true);
        _vol.ToolTip = "Громкость — колесо мыши: громче/тише";
        Child = new UniformGrid { Rows = 1, Columns = 3, Children = { _lang, _net, _vol }, Margin = new Thickness(baseSize * 0.06, 0, baseSize * 0.06, 0) };
        PreviewMouseWheel += (_, e) =>
        {
            if (App.Stats.Volume is double v) App.Stats.Volume = Math.Clamp(v + (e.Delta > 0 ? 2 : -2), 0, 100);
            Update();
            e.Handled = true;
        };
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Update();
    }

    private Button Part(string glyph, Action click, bool icon)
    {
        var b = new Button
        {
            Content = glyph,
            Style = Res<Style>("RoundButton"),
            Width = Base * 0.66,
            Height = Base * 0.66,
            FontSize = icon ? Base * 0.3 : Base * 0.24,
        };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Окно, у которого меняем раскладку: активное, а если это сам док — то, что было до него.</summary>
    private IntPtr InputTarget()
    {
        IntPtr fg = Native.GetForegroundWindow();
        return fg == IntPtr.Zero || App.IsOwnWindow(fg) ? _dock.LastForeground : fg;
    }

    private void Update()
    {
        _lang.Content = KeyboardLayouts.Name(InputTarget());
        (string glyph, string text, bool online) = NetworkState.Current();
        _net.Content = glyph;
        _net.Opacity = online ? 1 : 0.4;
        _net.ToolTip = text + " — нажмите, чтобы выбрать сеть";
        double? vol = App.Stats.Volume;
        bool muted = App.Stats.Muted;
        _vol.Content = vol == null || muted || vol == 0 ? "\uE74F" : vol < 34 ? "\uE993" : vol < 67 ? "\uE994" : "\uE995";
        _vol.ToolTip = vol == null ? "Нет устройства вывода звука" : $"Громкость {vol:0}%" + (muted ? " (выключен)" : "");
    }

    public override void Detach()
    {
        base.Detach();
        _timer.Stop();
    }

    protected override UIElement BuildPopup()
    {
        var p = new StackPanel { Width = 260 };
        p.Children.Add(LivePanel.Text("Громкость", 15, weight: FontWeights.SemiBold));
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var mute = Glyph(App.Stats.Muted ? "\uE74F" : "\uE767", () => { }, 15);
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = App.Stats.Volume ?? 0, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
        var value = Text($"{slider.Value:0}", 13);
        value.Width = 30;
        value.TextAlignment = TextAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        mute.Click += (_, _) =>
        {
            App.Stats.Muted = !App.Stats.Muted;
            mute.Content = App.Stats.Muted ? "\uE74F" : "\uE767";
            Update();
        };
        slider.ValueChanged += (_, e) =>
        {
            App.Stats.Volume = e.NewValue;
            value.Text = $"{e.NewValue:0}";
            Update();
        };
        DockPanel.SetDock(mute, Dock.Left);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(mute);
        row.Children.Add(value);
        row.Children.Add(slider);
        p.Children.Add(row);

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(Pill("Микшер громкости", () => Shell("sndvol.exe")));
        buttons.Children.Add(Pill("Устройства вывода", () => Shell("ms-settings:sound")));
        p.Children.Add(buttons);
        return p;
    }

    private Button Pill(string text, Action click)
    {
        var b = new Button { Content = text, Style = Res<Style>("PillButton"), Margin = new Thickness(0, 0, 6, 6) };
        b.Click += (_, _) =>
        {
            ClosePopup();
            click();
        };
        return b;
    }

    private static void Shell(string what)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error(ex); }
    }
}

// =====================================================================================
// Расход Claude API
// =====================================================================================

/// <summary>
/// Виджет рабочего стола «Расход Claude»: «Claude · сегодня $0.12 · месяц $1.80», «осталось ≈ $8.20» с полоской остатка,
/// токены по периодам, последний ответ, лимиты в минуту, сверка с Anthropic. Раньше это была плитка в доке.
/// </summary>
public sealed class ClaudeUsagePanel : LivePanel
{
    private const double PanelWidth = 340;
    private readonly TextBlock _top, _bottom;
    private readonly Border _bar, _barFill;
    private readonly StackPanel _details = new();

    public ClaudeUsagePanel()
    {
        Width = PanelWidth;
        _top = Text("", 15, weight: FontWeights.SemiBold);
        _bottom = Text("", 12.5, sub: true);
        _barFill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Background = Res<Brush>("AccentBrush") };
        _bar = new Border
        {
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)),
            Margin = new Thickness(0, 6, 0, 0),
            Child = _barFill,
        };
        Children.Add(_top);
        Children.Add(_bottom);
        Children.Add(_bar);
        Children.Add(_details);
    }

    protected override void Subscribe() => ClaudeUsage.Changed += Refresh;
    protected override void Unsubscribe() => ClaudeUsage.Changed -= Refresh;

    protected override void Refresh()
    {
        ClaudeStats today = ClaudeUsage.Today, month = ClaudeUsage.Month;
        _top.Text = $"Claude · сегодня {ClaudeUsage.Money(today.Cost)} · месяц {ClaudeUsage.Money(month.Cost)}";
        double? left = ClaudeUsage.Remaining;
        double topUp = App.Config.ClaudeTopUp;
        if (left is double l && topUp > 0)
        {
            _bottom.Text = $"осталось ≈ {ClaudeUsage.Money(Math.Max(0, l))} из {ClaudeUsage.Money(topUp)} · предупрежу ниже {ClaudeUsage.Money(App.Config.ClaudeWarnBelow)}";
            _bar.Visibility = Visibility.Visible;
            _barFill.Width = PanelWidth * Math.Clamp(l / topUp, 0, 1);
            _barFill.Background = l < App.Config.ClaudeWarnBelow ? new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x5C)) : Res<Brush>("AccentBrush");
        }
        else
        {
            _bottom.Text = "сумма пополнения не указана — «Настройки…»";
            _bar.Visibility = Visibility.Collapsed;
        }

        _details.Children.Clear();
        AddPeriod("Сегодня", today);
        AddPeriod("Месяц", month);
        AddPeriod("Всего", ClaudeUsage.Total);

        ClaudeLastCall? last = ClaudeUsage.Last;
        _details.Children.Add(Header("Последний ответ"));
        _details.Children.Add(last == null
            ? Line("Ещё не было")
            : Line($"{last.Model} · {last.At:HH:mm:ss} · {ClaudeUsage.Money(last.Stats.Cost)}\n{ClaudeUsage.TokenLine(last.Stats)}"
                   + $" (кэш: чтение {ClaudeUsage.Tokens(last.Stats.CacheRead)}, запись {ClaudeUsage.Tokens(last.Stats.CacheWrite)})"));

        _details.Children.Add(Header("Лимиты в минуту"));
        _details.Children.Add(Line(RateLimitText()));

        var (at, error, serverMonth, configured) = ClaudeUsage.SyncState;
        _details.Children.Add(Header("Сверка с Anthropic"));
        _details.Children.Add(Line(!configured ? "Без Admin-ключа — считаю только локально."
            : error != null ? $"Не удалась ({at:dd.MM HH:mm}): {error}"
            : at == null ? "Ещё не было — раз в день."
            : $"{at:dd.MM HH:mm}: по ключу «{App.Config.ClaudeKeyName}» за месяц до вчера {ClaudeUsage.Money(serverMonth)}"));

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        if (configured)
        {
            Button sync = Pill("Сверить сейчас", () => { });
            sync.Click += async (_, _) =>
            {
                sync.Content = "Сверяю…";
                sync.IsEnabled = false;
                await ClaudeUsage.SyncAsync(); // по окончании придёт Changed — панель перерисуется
                sync.Content = "Сверить сейчас";
                sync.IsEnabled = true;
            };
            buttons.Children.Add(sync);
        }
        buttons.Children.Add(Pill("Настройки…", () => App.ShowSettings("devices", "Расход Claude API")));
        buttons.Children.Add(Pill("Консоль Anthropic", () => Shell("https://platform.claude.com/settings/billing")));
        _details.Children.Add(buttons);
    }

    private void AddPeriod(string title, ClaudeStats s)
    {
        _details.Children.Add(Header($"{title} · {ClaudeUsage.Money(s.Cost)} · ответов {s.Calls}"));
        _details.Children.Add(Line(ClaudeUsage.TokenLine(s)));
    }

    private static TextBlock Header(string text)
    {
        var t = Text(text, 13, weight: FontWeights.SemiBold);
        t.Margin = new Thickness(0, 10, 0, 0);
        return t;
    }

    private static TextBlock Line(string text)
    {
        var t = Text(text, 12.5, sub: true);
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        t.Margin = new Thickness(0, 2, 0, 0);
        return t;
    }

    /// <summary>Остатки из заголовков anthropic-ratelimit-*: запросы, входные и выходные токены, время сброса.</summary>
    private static string RateLimitText()
    {
        var h = ClaudeUsage.RateLimits;
        if (h.Count == 0) return "Появятся после первого ответа Claude.";
        string Row(string name, string key, bool tokens)
        {
            if (!h.TryGetValue(key + "-remaining", out string? rem)) return "";
            h.TryGetValue(key + "-limit", out string? lim);
            string Fmt(string? v) => tokens && long.TryParse(v, out long n) ? ClaudeUsage.Tokens(n) : v ?? "?";
            string reset = h.TryGetValue(key + "-reset", out string? r) && DateTime.TryParse(r, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime t)
                ? " · сброс " + t.ToLocalTime().ToString("HH:mm:ss") : "";
            return $"{name}: {Fmt(rem)} из {Fmt(lim)}{reset}\n";
        }
        string text = Row("Запросы", "requests", false) + Row("Вход", "input-tokens", true) + Row("Выход", "output-tokens", true);
        if (text.Length == 0) text = Row("Токены", "tokens", true);
        string age = ClaudeUsage.RateLimitsAt is DateTime at ? $"(на {at:HH:mm:ss})" : "";
        return (text.TrimEnd() + "\n" + age).Trim();
    }

    private static Button Pill(string text, Action click)
    {
        var b = new Button { Content = text, Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 6, 6) };
        b.Click += (_, _) => click();
        return b;
    }

    private static void Shell(string what)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error(ex); }
    }
}

/// <summary>
/// Сводка расхода Claude для Капс-экрана: всего, осталось (с полоской), сегодня, месяц.
/// Подробности (токены, лимиты, сверка) — ПКМ по виджету → «Подробнее…».
/// </summary>
public sealed class ClaudeSummaryPanel : LivePanel
{
    private const double PanelWidth = 250;
    private readonly TextBlock _total, _left, _today, _month;
    private readonly Border _bar, _barFill;

    public ClaudeSummaryPanel()
    {
        Width = PanelWidth;
        var title = Text("Расход Claude", 14, weight: FontWeights.SemiBold);
        title.Margin = new Thickness(0, 0, 0, 6);
        Children.Add(title);
        _total = Row("Всего");
        _left = Row("Осталось");
        _barFill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Background = Res<Brush>("AccentBrush") };
        _bar = new Border
        {
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            Margin = new Thickness(0, 2, 0, 6),
            Child = _barFill,
        };
        Children.Add(_bar);
        _today = Row("Сегодня");
        _month = Row("Месяц");
    }

    /// <summary>Строка «подпись … значение» как в виджете «Система».</summary>
    private TextBlock Row(string label)
    {
        var name = Text(label, 13, sub: true);
        var value = Text("", 13, weight: FontWeights.SemiBold);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(name);
        row.Children.Add(value);
        Children.Add(row);
        return value;
    }

    protected override void Subscribe() => ClaudeUsage.Changed += Refresh;
    protected override void Unsubscribe() => ClaudeUsage.Changed -= Refresh;

    protected override void Refresh()
    {
        _total.Text = ClaudeUsage.Money(ClaudeUsage.Total.Cost);
        _today.Text = ClaudeUsage.Money(ClaudeUsage.Today.Cost);
        _month.Text = ClaudeUsage.Money(ClaudeUsage.Month.Cost);
        double? left = ClaudeUsage.Remaining;
        double topUp = App.Config.ClaudeTopUp;
        if (left is double l && topUp > 0)
        {
            bool low = l < App.Config.ClaudeWarnBelow;
            _left.Text = $"{ClaudeUsage.Money(Math.Max(0, l))} из {ClaudeUsage.Money(topUp)}";
            _left.Foreground = low ? new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x7A)) : Res<Brush>("TextBrush");
            _bar.Visibility = Visibility.Visible;
            _barFill.Width = PanelWidth * Math.Clamp(l / topUp, 0, 1);
            _barFill.Background = low ? new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x5C)) : Res<Brush>("AccentBrush");
        }
        else
        {
            _left.Text = "не указано";
            _left.Foreground = Res<Brush>("SubTextBrush");
            _bar.Visibility = Visibility.Collapsed;
        }
    }
}
