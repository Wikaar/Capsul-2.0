using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SynologyPlugin;

/// <summary>Цвета и шрифт — из темы Дока (если есть), иначе свои.</summary>
internal static class Look
{
    public static Brush Text => Res("TextBrush", Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
    public static Brush Sub => Res("SubTextBrush", Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF));
    public static Brush Accent => Res("AccentBrush", Color.FromRgb(0x8B, 0x7C, 0xFF));
    public static Brush Tile => Res("TileBrush", Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
    public static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x5E, 0xD3, 0x8B));
    public static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x8A));
    public static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57));

    private static Brush Res(string key, Color fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    public static FontFamily Font => Application.Current?.TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI");

    public static TextBlock T(string text, double size, bool sub = false, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = Font,
        Foreground = sub ? Sub : Text,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };
}

/// <summary>
/// Виджет «Synology NAS»: процессор и память, тома с полоской заполнения, VPN и контейнеры (зелёный — работает).
/// Обновляется раз в 30 секунд, пока виден; шестерёнка — настройки, ⟳ — обновить сейчас.
/// </summary>
internal sealed class NasWidget : StackPanel
{
    private readonly SynologyPlugin _plugin;
    private readonly StackPanel _body = new();
    private readonly TextBlock _status;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };

    public NasWidget(SynologyPlugin plugin)
    {
        _plugin = plugin;
        Width = 300;

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var gear = Glyph("", () => _plugin.OpenSettings(), "Настройки NAS");
        var refresh = Glyph("", () => _ = _plugin.RefreshAsync(force: true), "Обновить");
        DockPanel.SetDock(gear, Dock.Right);
        DockPanel.SetDock(refresh, Dock.Right);
        head.Children.Add(gear);
        head.Children.Add(refresh);
        var title = new StackPanel();
        title.Children.Add(Look.T("Synology NAS", 15, bold: true));
        _status = Look.T("", 11, sub: true);
        title.Children.Add(_status);
        head.Children.Add(title);
        Children.Add(head);
        Children.Add(_body);

        _timer.Tick += (_, _) => _ = _plugin.RefreshAsync();
        Loaded += (_, _) =>
        {
            _plugin.Updated += OnUpdated;
            _timer.Start();
            _ = _plugin.RefreshAsync();
        };
        Unloaded += (_, _) =>
        {
            _plugin.Updated -= OnUpdated;
            _timer.Stop();
        };
        Render(null, "Загружаю…");
    }

    private void OnUpdated(NasSnapshot? s, string? error) => Dispatcher.BeginInvoke(() => Render(s, error));

    private void Render(NasSnapshot? s, string? error)
    {
        _body.Children.Clear();
        _status.Text = error ?? (s == null ? "" : (s.Model.Length > 0 ? s.Model + " · " : "") + "в " + s.At.ToString("HH:mm"));
        _status.Foreground = error != null && s != null ? Look.Bad : Look.Sub;
        if (s == null)
        {
            if (error != null && !_plugin.Settings.Configured)
            {
                var b = new Button { Content = "Настроить NAS…", Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                if (Application.Current?.TryFindResource("PillButton") is Style st) b.Style = st;
                b.Click += (_, _) => _plugin.OpenSettings();
                _body.Children.Add(b);
            }
            return;
        }

        if (s.Cpu != null)
        {
            _body.Children.Add(Bar("Процессор", s.Cpu.Value, $"{s.Cpu}%"));
            _body.Children.Add(Bar("Память", s.Ram ?? 0, $"{s.Ram}%"));
            if (s.RxMbps != null)
                _body.Children.Add(Line("Сеть", $"↓ {s.RxMbps:0.#}  ↑ {s.TxMbps:0.#} Мбит/с"));
        }
        foreach (Volume v in s.Volumes)
            _body.Children.Add(Bar(v.Name.Replace("/volume", "Том "), v.UsedPercent,
                $"{SynologyPlugin.Gb(v.FreeGb)} свободно", 100 - v.UsedPercent < _plugin.Settings.LowSpacePercent));

        if (s.Vpn != null)
            _body.Children.Add(Line("VPN", !s.Vpn.Available ? "не установлен"
                : s.Vpn.Connected == 0 ? "никого" : $"{s.Vpn.Connected}: {string.Join(", ", s.Vpn.Users)}"));

        if (s.Containers != null)
        {
            var head = Look.T($"Контейнеры · {s.Containers.Count(c => c.Running)} из {s.Containers.Count}", 12.5, sub: true);
            head.Margin = new Thickness(0, 8, 0, 4);
            _body.Children.Add(head);
            var wrap = new WrapPanel();
            foreach (Container c in s.Containers.Take(16))
            {
                var chip = new Border
                {
                    Background = Look.Tile,
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(7, 2, 8, 3),
                    Margin = new Thickness(0, 0, 5, 5),
                    ToolTip = c.Name + " — " + (c.Running ? "работает" : "остановлен" + (c.Status.Length > 0 ? $" ({c.Status})" : "")),
                };
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 7, Height = 7, Fill = c.Running ? Look.Good : Look.Bad, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
                });
                line.Children.Add(Look.T(c.Name, 12));
                chip.Child = line;
                wrap.Children.Add(chip);
            }
            _body.Children.Add(wrap);
        }
        foreach (string e in s.Errors)
        {
            var t = Look.T(e, 11, sub: true);
            t.TextWrapping = TextWrapping.Wrap;
            _body.Children.Add(t);
        }
    }

    private static FrameworkElement Bar(string name, double percent, string value, bool warn = false)
    {
        var box = new StackPanel { Margin = new Thickness(0, 3, 0, 3) };
        var row = new DockPanel();
        var v = Look.T(value, 12, sub: true);
        DockPanel.SetDock(v, Dock.Right);
        row.Children.Add(v);
        row.Children.Add(Look.T(name, 12.5));
        box.Children.Add(row);
        var track = new Grid { Height = 5, Margin = new Thickness(0, 3, 0, 0) };
        track.Children.Add(new Border { Background = Look.Tile, CornerRadius = new CornerRadius(2.5) });
        double p = Math.Clamp(percent / 100, 0, 1);
        var fill = new Border
        {
            Background = warn || p > 0.9 ? Look.Bad : p > 0.75 ? Look.Warn : Look.Accent,
            CornerRadius = new CornerRadius(2.5),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        track.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * p;
        track.Children.Add(fill);
        box.Children.Add(track);
        return box;
    }

    private static FrameworkElement Line(string name, string value)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var v = Look.T(value, 12, sub: true);
        DockPanel.SetDock(v, Dock.Right);
        row.Children.Add(v);
        row.Children.Add(Look.T(name, 12.5));
        return row;
    }

    private static Button Glyph(string glyph, Action click, string tip)
    {
        var b = new Button
        {
            Content = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 13,
            Width = 28,
            Height = 28,
            ToolTip = tip,
            Margin = new Thickness(4, 0, 0, 0),
        };
        if (Application.Current?.TryFindResource("RoundButton") is Style st) b.Style = st;
        b.Click += (_, _) => click();
        return b;
    }
}

/// <summary>Адрес NAS, пользователь, пароль, сертификат, предупреждения — с проверкой входа.</summary>
internal sealed class NasSettingsWindow : Window
{
    public NasSettingsWindow(NasSettings s, string folder)
    {
        Title = "Synology NAS — настройки";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x26));
        Foreground = Look.Text;
        FontFamily = Look.Font;

        var p = new StackPanel { Margin = new Thickness(18) };
        TextBox Box(string v) => new()
        {
            Text = v, Margin = new Thickness(0, 3, 0, 8), Padding = new Thickness(6, 4, 6, 4),
            Background = Look.Tile, Foreground = Look.Text, CaretBrush = Brushes.White, BorderBrush = Look.Sub,
        };
        TextBlock L(string t) => Look.T(t, 12.5);

        p.Children.Add(L("Адрес DSM с портом — например https://192.168.178.20:5001 или https://nas.wikar.org"));
        TextBox url = Box(s.Url);
        p.Children.Add(url);
        p.Children.Add(L("Пользователь DSM"));
        TextBox user = Box(s.User);
        p.Children.Add(user);
        p.Children.Add(L("Пароль" + (s.PasswordProtected.Length > 0 ? " (сохранён — оставьте пустым, чтобы не менять)" : "")));
        var pass = new PasswordBox
        {
            Margin = new Thickness(0, 3, 0, 8), Padding = new Thickness(6, 4, 6, 4),
            Background = Look.Tile, Foreground = Look.Text, CaretBrush = Brushes.White, BorderBrush = Look.Sub,
        };
        p.Children.Add(pass);
        var trust = new CheckBox { Content = "Доверять сертификату NAS (самоподписанный, адрес в локальной сети)", IsChecked = s.TrustCertificate, Foreground = Look.Text, Margin = new Thickness(0, 2, 0, 4) };
        var alerts = new CheckBox { Content = "Сообщать: контейнер остановился, место кончается, NAS пропал", IsChecked = s.Alerts, Foreground = Look.Text, Margin = new Thickness(0, 2, 0, 4) };
        p.Children.Add(trust);
        p.Children.Add(alerts);
        var hint = Look.T("Нужен пользователь из группы administrators без двухэтапной проверки — лучше отдельный, только для Дока. " +
                          "Пароль хранится зашифрованным для вашей учётной записи Windows. Плагин только читает: ничего на NAS не меняет.", 11.5, sub: true);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.TextTrimming = TextTrimming.None;
        hint.Margin = new Thickness(0, 6, 0, 8);
        p.Children.Add(hint);
        var result = Look.T("", 12);
        result.TextWrapping = TextWrapping.Wrap;
        result.TextTrimming = TextTrimming.None;
        p.Children.Add(result);

        void Apply()
        {
            s.Url = url.Text.Trim().TrimEnd('/');
            if (!s.Url.Contains("://", StringComparison.Ordinal)) s.Url = "https://" + s.Url;
            s.User = user.Text.Trim();
            if (pass.Password.Length > 0) s.Password = pass.Password;
            s.TrustCertificate = trust.IsChecked == true;
            s.Alerts = alerts.IsChecked == true;
        }

        var test = new Button { Content = "Проверить", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 10, 8, 0) };
        test.Click += async (_, _) =>
        {
            Apply();
            result.Foreground = Look.Sub;
            result.Text = "Подключаюсь…";
            try
            {
                NasSnapshot snap = await new SynologyClient(s).ReadAsync();
                result.Foreground = Look.Good;
                result.Text = "Работает" + (snap.Model.Length > 0 ? $": {snap.Model}" : "") + ". " + SynologyPlugin.Say(snap, "all");
            }
            catch (Exception ex)
            {
                result.Foreground = Look.Bad;
                result.Text = ex is System.Net.Http.HttpRequestException ? "NAS не отвечает: " + ex.Message +
                              (ex.InnerException is System.Security.Authentication.AuthenticationException ? " — включите «Доверять сертификату»." : "") : ex.Message;
            }
        };
        var save = new Button { Content = "Сохранить", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 10, 0, 0), IsDefault = true };
        save.Click += (_, _) =>
        {
            Apply();
            try
            {
                s.Save(folder);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                result.Text = "Не сохранилось: " + ex.Message;
            }
        };
        if (Application.Current?.TryFindResource("PillButton") is Style pill) test.Style = pill;
        if (Application.Current?.TryFindResource("AccentButton") is Style accent) save.Style = accent;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(test);
        buttons.Children.Add(save);
        p.Children.Add(buttons);
        Content = p;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }
}
