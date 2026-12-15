using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CapsulDock.Services;
using WikarIsland.Services;

namespace CapsulDock.Views;

/// <summary>
/// Быстрый поиск по Alt+Пробел (как Spotlight): программы и игры, файлы из индекса Windows, калькулятор и единицы,
/// системные команды. Ничего не нашлось или это вопрос — «Спросить Капса»: короткий ответ текстом прямо здесь.
/// Стрелки — выбор, Enter — открыть, Ctrl+Enter — показать файл в папке, Esc — закрыть.
/// </summary>
public sealed class SearchWindow : Window
{
    private sealed record Result(string Kind, string Title, string Sub, string Glyph, Func<Task<ImageSource?>>? Icon, Action Run, Action? Reveal = null, int Score = 0);

    private static SearchWindow? _current;

    private readonly TextBox _box;
    private readonly TextBlock _placeholder;
    private readonly StackPanel _list = new();
    private readonly Border _answerBox;
    private readonly TextBlock _answer = new() { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21 };
    private readonly Button _speak;
    private readonly DispatcherTimer _filesDelay = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private List<Result> _results = new();
    private List<Result> _files = new();
    private int _selected;
    private CancellationTokenSource? _filesCts;
    private int _askId;
    private bool _closing;

    private static FontFamily Icons => new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Открыть на мониторе активного окна или закрыть, если уже открыт.</summary>
    public static void Toggle()
    {
        if (_current != null)
        {
            _current.CloseQuietly();
            return;
        }
        _current = new SearchWindow();
        _current.ShowOn(Monitors.Active());
    }

    private SearchWindow()
    {
        Title = "Быстрый поиск";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 680;
        SizeToContent = SizeToContent.Height;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        Foreground = (Brush)Application.Current.Resources["TextBrush"];

        _box = new TextBox
        {
            FontSize = 22,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Foreground,
            CaretBrush = Foreground,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 2, 0, 2),
        };
        _placeholder = new TextBlock
        {
            Text = "Программы, файлы, расчёты, команды или вопрос Капсу",
            FontSize = 20,
            Opacity = 0.45,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0),
        };
        var input = new Grid { Margin = new Thickness(6, 2, 6, 2) };
        input.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        input.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var lens = new TextBlock { Text = "", FontFamily = Icons, FontSize = 20, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        input.Children.Add(lens);
        var field = new Grid();
        field.Children.Add(_placeholder);
        field.Children.Add(_box);
        Grid.SetColumn(field, 1);
        input.Children.Add(field);

        _speak = new Button
        {
            Content = "",
            FontFamily = Icons,
            Style = (Style)Application.Current.Resources["RoundButton"],
            ToolTip = "Озвучить ответ",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        _speak.Click += (_, _) => Speak();
        var answerPanel = new StackPanel();
        answerPanel.Children.Add(_answer);
        answerPanel.Children.Add(_speak);
        _answerBox = new Border
        {
            Margin = new Thickness(0, 10, 0, 0),
            Padding = new Thickness(14, 10, 14, 10),
            CornerRadius = new CornerRadius(12),
            Background = (Brush)Application.Current.Resources["TileBrush"],
            Child = new ScrollViewer { Content = answerPanel, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Visibility = Visibility.Collapsed,
        };

        var body = new StackPanel();
        body.Children.Add(input);
        body.Children.Add(_list);
        body.Children.Add(_answerBox);
        Content = new Border
        {
            Margin = new Thickness(18),
            Padding = new Thickness(14, 12, 14, 12),
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(Color.FromArgb(246, 0x1E, 0x1E, 0x26)),
            BorderBrush = (Brush)Application.Current.Resources["GlassBorderBrush"],
            BorderThickness = new Thickness(1),
            Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"],
            Child = body,
        };

        if (!AppIndex.Ready) AppIndex.BuildInBackground(); // первый раз — «Пуск», Steam, Epic соберутся за пару секунд
        _box.TextChanged += (_, _) => OnQuery();
        _box.PreviewKeyDown += OnKey;
        _filesDelay.Tick += async (_, _) =>
        {
            _filesDelay.Stop();
            await SearchFilesAsync(_box.Text.Trim());
        };
        Deactivated += (_, _) => CloseQuietly();
        Closed += (_, _) =>
        {
            _filesCts?.Cancel();
            if (_current == this) _current = null;
        };
    }

    private void ShowOn(MonitorInfo m)
    {
        Show();
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        double scale = m.Scale;
        int w = (int)((Width) * scale);
        int x = m.Work.Left + (m.Work.Width - w) / 2;
        int y = m.Work.Top + (int)(m.Work.Height * 0.2);
        Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER);
        Native.SetForegroundWindow(hwnd);
        Activate();
        _box.Focus();
        Keyboard.Focus(_box);
    }

    private void CloseQuietly()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    // ---------- поиск ----------

    private void OnQuery()
    {
        string q = _box.Text.Trim();
        _placeholder.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _askId++;
        _answerBox.Visibility = Visibility.Collapsed;
        _files = new List<Result>();
        _filesCts?.Cancel();
        _filesDelay.Stop();
        if (q.Length == 0)
        {
            _results = new List<Result>();
            Render();
            return;
        }
        _results = Instant(q);
        Render();
        if (q.Length >= 3 && QuickCalc.Answer(q) == null) _filesDelay.Start();
    }

    /// <summary>Всё, что находится сразу: расчёт, программы и игры, системные команды.</summary>
    private List<Result> Instant(string q)
    {
        var list = new List<Result>();
        if (QuickCalc.Answer(q) is { } calc)
        {
            string value = calc.Contains(" = ") ? calc[(calc.LastIndexOf(" = ", StringComparison.Ordinal) + 3)..] : calc.TrimStart('=', ' ');
            list.Add(new Result("calc", calc, "Enter — скопировать результат", "", null, () => Clipboard.SetText(value), Score: 1000));
        }

        string? swapped = QuickSearch.SwapLayout(q);
        int ScoreOf(string name)
        {
            int s = QuickSearch.Score(q, name);
            if (swapped != null) s = Math.Max(s, QuickSearch.Score(swapped, name) - 5);
            return s;
        }

        // программы и игры — как в Launchpad, затем всё, что знает Капсула (меню «Пуск», Steam, Epic, Store)
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var apps = new List<Result>();
        foreach (AppItem item in App.Config.Launchpad.Concat(App.Config.Pinned.Where(p => !p.Stack)))
        {
            string name = string.IsNullOrWhiteSpace(item.Name) ? Launcher.DisplayName(item.Path) : item.Name;
            int s = ScoreOf(name);
            if (s <= 0 || !seen.Add(name)) continue;
            AppItem it = item;
            apps.Add(new Result("app", name, it.IsGame ? "Игра" : "Программа", "", () => ItemImages.IconAsync(it, 64),
                () => Launcher.Launch(it), System.IO.File.Exists(it.Path) ? () => Launcher.ShowInExplorer(it.Path) : null, s + 5));
        }
        try
        {
            foreach (AppEntry e in AppIndex.Ready ? AppIndex.Entries : new List<AppEntry>())
            {
                int s = ScoreOf(e.Name);
                if (s <= 0 || !seen.Add(e.Name)) continue;
                AppEntry entry = e;
                apps.Add(new Result("app", e.Name, AppIndex.IsGame(e) ? "Игра · " + e.Kind : "Программа", AppIndex.IsGame(e) ? "" : "",
                    null, () => entry.Launch(), null, s));
            }
        }
        catch (Exception ex)
        {
            Log.Write("быстрый поиск: список программ недоступен — " + ex.Message);
        }
        list.AddRange(apps.OrderByDescending(a => a.Score).Take(6));

        // системные команды: «диспетчер задач», «параметры wi-fi», «Systemsteuerung»
        var sys = new List<Result>();
        foreach (SystemCatalog.Entry e in SystemCatalog.All)
        {
            int s = Math.Max(ScoreOf(e.Name), e.Words.Select(ScoreOf).DefaultIfEmpty(0).Max());
            if (e.Titles != null) s = Math.Max(s, e.Titles.Select(ScoreOf).DefaultIfEmpty(0).Max());
            if (s <= 0) continue;
            SystemCatalog.Entry entry = e;
            sys.Add(new Result("system", e.Name, "Системная команда" + (e.Admin ? " · нужны права администратора" : ""), "", null,
                () => Notify(SystemCatalog.Open(entry)), null, s));
        }
        list.AddRange(sys.GroupBy(r => r.Title).Select(g => g.First()).OrderByDescending(r => r.Score).Take(3));
        return list;
    }

    private async Task SearchFilesAsync(string q)
    {
        if (q.Length < 3 || q != _box.Text.Trim()) return;
        _filesCts = new CancellationTokenSource();
        CancellationToken token = _filesCts.Token;
        try
        {
            List<FileFinder.Found> found = await FileFinder.IndexOnlyAsync(q, token);
            if (token.IsCancellationRequested || q != _box.Text.Trim()) return;
            _files = found.Take(6).Select(f => new Result("file", System.IO.Path.GetFileName(f.Path), f.Path, f.IsFolder ? "" : "",
                () => IconLoader.GetAsync(f.Path, 64),
                () => FileFinder.OpenFile(f.Path), () => Launcher.ShowInExplorer(f.Path))).ToList();
            Render();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Write("быстрый поиск: файлы — " + ex.Message);
        }
    }

    /// <summary>Строки списка: найденное, затем «Спросить Капса» (первой — если ничего нет или это вопрос).</summary>
    private List<Result> All()
    {
        string q = _box.Text.Trim();
        var all = new List<Result>(_results);
        all.AddRange(_files);
        if (q.Length >= 2)
        {
            bool ready = WikarIsland.App.Started && WikarIsland.App.Assistant != null;
            var ask = new Result("ask", $"Спросить Капса: «{q}»",
                ready ? "Ответ появится здесь · озвучка — кнопкой" : "Капсула ещё запускается", "", null, () => Ask(q));
            bool calc = all.Any(r => r.Kind == "calc");
            if (!calc && (all.Count == 0 || QuickSearch.IsQuestion(q))) all.Insert(0, ask);
            else all.Add(ask);
        }
        return all;
    }

    private void Render()
    {
        List<Result> all = All();
        _selected = Math.Clamp(_selected, 0, Math.Max(0, all.Count - 1));
        if (_box.Text.Trim().Length > 0 && all.Count > 0 && _selected >= all.Count) _selected = 0;
        _list.Children.Clear();
        _list.Margin = new Thickness(0, all.Count > 0 ? 10 : 0, 0, 0);
        string? lastKind = null;
        for (int i = 0; i < all.Count; i++)
        {
            Result r = all[i];
            if (lastKind != null && Group(r.Kind) != Group(lastKind))
                _list.Children.Add(new Border { Height = 1, Margin = new Thickness(6, 4, 6, 4), Background = (Brush)Application.Current.Resources["DividerBrush"] });
            lastKind = r.Kind;
            _list.Children.Add(Row(r, i));
        }
    }

    private static string Group(string kind) => kind is "app" ? "app" : kind;

    private FrameworkElement Row(Result r, int index)
    {
        bool sel = index == _selected;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement icon;
        if (r.Icon != null)
        {
            var img = new Image { Width = 28, Height = 28, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            LoadIcon(img, r.Icon);
            icon = img;
        }
        else
        {
            icon = new TextBlock { Text = r.Glyph, FontFamily = Icons, FontSize = 18, Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Center };
        }
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = r.Title, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis });
        if (r.Sub.Length > 0)
            texts.Children.Add(new TextBlock { Text = r.Sub, FontSize = 12, Opacity = 0.6, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        if (sel)
        {
            var hint = new TextBlock { Text = r.Reveal != null ? "Enter · Ctrl+Enter — в папке" : "Enter", FontSize = 12, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0) };
            Grid.SetColumn(hint, 2);
            grid.Children.Add(hint);
        }

        var row = new Border
        {
            Child = grid,
            Padding = new Thickness(4, 6, 8, 6),
            CornerRadius = new CornerRadius(10),
            Background = sel ? (Brush)Application.Current.Resources["AccentBrush"] : Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
        if (sel) row.Background = new SolidColorBrush(Color.FromArgb(70, 0x5E, 0xA0, 0xFF));
        row.MouseEnter += (_, _) =>
        {
            if (_selected == index) return;
            _selected = index;
            Render();
        };
        row.MouseLeftButtonUp += (_, _) => Run(r, reveal: false);
        return row;
    }

    private static async void LoadIcon(Image img, Func<Task<ImageSource?>> load)
    {
        try { img.Source = await load(); }
        catch { /* без значка */ }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        List<Result> all = All();
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                CloseQuietly();
                break;
            case Key.Down:
                e.Handled = true;
                if (all.Count == 0) return;
                _selected = (_selected + 1) % all.Count;
                Render();
                break;
            case Key.Up:
                e.Handled = true;
                if (all.Count == 0) return;
                _selected = (_selected - 1 + all.Count) % all.Count;
                Render();
                break;
            case Key.Enter:
                e.Handled = true;
                if (all.Count == 0) return;
                Run(all[Math.Clamp(_selected, 0, all.Count - 1)], reveal: (Keyboard.Modifiers & ModifierKeys.Control) != 0);
                break;
        }
    }

    private void Run(Result r, bool reveal)
    {
        try
        {
            if (r.Kind == "ask")
            {
                r.Run();
                return; // окно остаётся — ответ показывается в нём
            }
            if (reveal && r.Reveal != null) r.Reveal();
            else r.Run();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        CloseQuietly();
    }

    private static void Notify(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        MessageBox.Show(text, "Capsul Dock", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ---------- «Спросить Капса» ----------

    private async void Ask(string question)
    {
        if (!WikarIsland.App.Started || WikarIsland.App.Assistant == null)
        {
            ShowAnswer("Капсула ещё запускается — попробуйте через несколько секунд.", done: true);
            return;
        }
        int id = ++_askId;
        _speak.Visibility = Visibility.Collapsed;
        ShowAnswer("Думаю…", done: false);
        var streamed = new System.Text.StringBuilder();
        Dispatcher ui = Dispatcher;
        void OnSentence(string sentence) => ui.BeginInvoke(() =>
        {
            if (id != _askId) return;
            if (streamed.Length > 0) streamed.Append(' ');
            streamed.Append(sentence.Trim());
            ShowAnswer(streamed.ToString(), done: false);
        });
        try
        {
            // без озвучки: ответ только текстом (озвучить — кнопкой)
            AssistantReply reply = await WikarIsland.App.Assistant.HandleAsync(question, OnSentence);
            await ui.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (id != _askId) return;
            string final = reply.Text.Trim();
            if (final.Length == 0) final = streamed.Length > 0 ? streamed.ToString() : "Готово.";
            else if (reply.Spoken && streamed.Length > 0) final = streamed.ToString();
            ShowAnswer(final, done: true);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            if (id == _askId) ShowAnswer("Не получилось: " + ex.Message, done: true);
        }
    }

    private void ShowAnswer(string text, bool done)
    {
        _answer.Text = text;
        _answerBox.Visibility = Visibility.Visible;
        _speak.Visibility = done && text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Speak()
    {
        string text = _answer.Text;
        if (text.Length == 0 || WikarIsland.App.Speech == null) return;
        try
        {
            var channel = Channel.CreateUnbounded<string>();
            channel.Writer.TryWrite(text);
            channel.Writer.TryComplete();
            await WikarIsland.App.Speech.SpeakStreamAsync(channel.Reader);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}
