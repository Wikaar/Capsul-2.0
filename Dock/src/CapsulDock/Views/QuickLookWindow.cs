using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Быстрый просмотр (как Quick Look в macOS): картинки, PDF (WebView2), видео и звук, текст и код,
/// для остального — большое превью Проводника. Пробел или Esc — закрыть, Enter — открыть файл.
/// </summary>
internal sealed class QuickLookWindow : Window
{
    private static QuickLookWindow? _current;

    /// <summary>Самый большой текстовый файл, который читаем целиком (дальше — начало).</summary>
    private const int MaxText = 1024 * 1024;

    private readonly string _path;
    private readonly IntPtr _returnTo;
    private readonly ContentControl _body = new();
    private MediaElement? _media;
    private Microsoft.Web.WebView2.Wpf.WebView2? _web;
    private bool _closing;

    /// <summary>Пробел в Проводнике или горячая клавиша: показать выделенный файл (повтор — закрыть).</summary>
    public static void ShowSelected(IntPtr explorer)
    {
        if (_current != null)
        {
            _current.CloseQuietly();
            return;
        }
        ExplorerSelection.Item? item = ExplorerSelection.Get(explorer);
        if (item == null) return;
        _current = new QuickLookWindow(item.Path, item.IsFolder, explorer);
        _current.Present();
    }

    public static bool IsOpen => _current != null;

    private QuickLookWindow(string path, bool isFolder, IntPtr returnTo)
    {
        _path = path;
        _returnTo = returnTo;
        Title = Path.GetFileName(path);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x26));
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        Foreground = (Brush)Application.Current.Resources["TextBrush"];

        // шапка: имя, размер, «Открыть»
        var head = new DockPanel { Margin = new Thickness(14, 8, 8, 8), Background = Brushes.Transparent };
        var close = new Button { Content = "", Style = (Style)Application.Current.Resources["RoundButton"], FontSize = 11, ToolTip = "Закрыть (Пробел / Esc)" };
        close.Click += (_, _) => CloseQuietly();
        var open = new Button { Content = "Открыть", Style = (Style)Application.Current.Resources["PillButton"], Margin = new Thickness(0, 0, 8, 0), ToolTip = "Открыть (Enter)" };
        open.Click += (_, _) => OpenFile();
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(open, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(open);
        var name = new TextBlock { Text = Path.GetFileName(path), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var info = new TextBlock { Text = Describe(path, isFolder), FontSize = 12, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        var titles = new StackPanel { Orientation = Orientation.Horizontal };
        titles.Children.Add(name);
        titles.Children.Add(info);
        head.Children.Add(titles);
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        var layout = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        layout.Children.Add(head);
        _body.Margin = new Thickness(8, 0, 8, 8);
        layout.Children.Add(_body);
        Content = layout;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Space or Key.Escape)
            {
                // в текстовом поле пробел — тоже закрыть (как в Quick Look)
                e.Handled = true;
                CloseQuietly();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                OpenFile();
            }
        };
        Closed += (_, _) =>
        {
            _media?.Stop();
            _media?.Close();
            _web?.Dispose();
            if (_current == this) _current = null;
            if (_returnTo != IntPtr.Zero) Native.SetForegroundWindow(_returnTo);
        };

        Fill(path, isFolder);
    }

    private void Present()
    {
        MonitorInfo m = Monitors.Active();
        double scale = m.Scale;
        Width = m.Work.Width / scale * 0.62;
        Height = m.Work.Height / scale * 0.72;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = (m.Work.Left + m.Work.Width / 2.0) / scale - Width / 2;
        Top = (m.Work.Top + m.Work.Height / 2.0) / scale - Height / 2;
        Show();
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        // окно могло встать на другой монитор с другим масштабом — ставим по центру в физических пикселях
        int w = (int)(Width * scale), h = (int)(Height * scale);
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, m.Work.Left + (m.Work.Width - w) / 2, m.Work.Top + (m.Work.Height - h) / 2, w, h, 0);
        Native.SetForegroundWindow(hwnd);
        Activate();
        Focus();
    }

    private static string Describe(string path, bool isFolder)
    {
        try
        {
            if (isFolder) return "папка · " + Directory.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm");
            var fi = new FileInfo(path);
            return $"{Size(fi.Length)} · {fi.LastWriteTime:dd.MM.yyyy HH:mm}";
        }
        catch
        {
            return "";
        }
    }

    private static string Size(long b) =>
        b >= 1L << 30 ? $"{b / (double)(1L << 30):0.#} ГБ" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0.#} МБ" : b >= 1024 ? $"{b / 1024.0:0} КБ" : $"{b} Б";

    // ---------- содержимое ----------

    private void Fill(string path, bool isFolder)
    {
        string kind = QuickLookRules.KindOf(path, isFolder);
        try
        {
            switch (kind)
            {
                case "image": ShowImage(path); return;
                case "pdf": ShowPdf(path); return;
                case "video": ShowMedia(path, video: true); return;
                case "audio": ShowMedia(path, video: false); return;
                case "text": ShowText(path); return;
            }
            if (!isFolder && IsTextFile(path)) ShowText(path);
            else ShowThumbnail(path);
        }
        catch (Exception ex)
        {
            Log.Write($"быстрый просмотр {path}: {ex.Message}");
            ShowThumbnail(path);
        }
    }

    private static bool IsTextFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > 20L * 1024 * 1024) return false;
            byte[] head = new byte[Math.Min(4096, (int)fs.Length)];
            int n = fs.Read(head, 0, head.Length);
            return QuickLookRules.LooksLikeText(head.AsSpan(0, n));
        }
        catch
        {
            return false;
        }
    }

    private void ShowImage(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // не держать файл открытым
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 2560;
            bmp.EndInit();
            bmp.Freeze();
            var img = new Image { Source = bmp, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            _body.Content = img;
        }
        catch
        {
            // формат, который WPF не читает (HEIC без кодека и т. п.) — превью Проводника
            ShowThumbnail(path);
        }
    }

    private async void ShowPdf(string path)
    {
        _web = new Microsoft.Web.WebView2.Wpf.WebView2();
        _body.Content = _web;
        try
        {
            var env = await WikarIsland.Views.PanelWindow.GetEnvironmentAsync();
            await _web.EnsureCoreWebView2Async(env);
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.Navigate(new Uri(path).AbsoluteUri);
            // пробел и Esc внутри PDF — тоже закрыть
            _web.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) CloseQuietly();
            };
        }
        catch (Exception ex)
        {
            Log.Write("быстрый просмотр PDF: " + ex.Message);
            ShowThumbnail(path);
        }
    }

    private void ShowMedia(string path, bool video)
    {
        _media = new MediaElement
        {
            Source = new Uri(path),
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            Stretch = Stretch.Uniform,
        };
        var grid = new Grid();
        if (!video)
        {
            var icon = new Image { Width = 160, Height = 160, VerticalAlignment = VerticalAlignment.Center };
            ItemImages.LoadThumbInto(icon, path, 256, 768);
            grid.Children.Add(icon);
        }
        grid.Children.Add(_media);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 12) };
        var play = new Button { Content = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Style = (Style)Application.Current.Resources["RoundButton"], Width = 40, Height = 40 };
        bool playing = true;
        play.Click += (_, _) =>
        {
            if (playing) _media.Pause();
            else _media.Play();
            playing = !playing;
            play.Content = playing ? "" : "";
        };
        bar.Children.Add(play);
        grid.Children.Add(bar);
        _media.MediaFailed += (_, _) => Dispatcher.BeginInvoke(() => ShowThumbnail(path));
        _body.Content = grid;
        _media.Play();
    }

    private void ShowText(string path)
    {
        string text;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            char[] buf = new char[MaxText];
            int n = reader.ReadBlock(buf, 0, buf.Length);
            text = new string(buf, 0, n);
            if (!reader.EndOfStream) text += "\n\n… (показано начало файла)";
        }
        // не UTF-8 (старые файлы Windows) — перечитать в кодировке 1251
        if (text.Contains('�'))
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                byte[] bytes = File.ReadAllBytes(path);
                text = Encoding.GetEncoding(1251).GetString(bytes, 0, Math.Min(bytes.Length, MaxText));
            }
            catch
            {
                // оставим как есть
            }
        }
        _body.Content = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13,
            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x1C)),
            Foreground = Foreground,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap,
        };
    }

    private void ShowThumbnail(string path)
    {
        var img = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = 512, MaxHeight = 512 };
        ItemImages.LoadThumbInto(img, path, 256, 768);
        _body.Content = img;
    }

    // ---------- действия ----------

    private void OpenFile()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        CloseQuietly();
    }

    private void CloseQuietly()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }
}
