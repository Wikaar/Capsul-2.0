using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>Короткая вспышка рамки вокруг того, что сняли для «Что у меня на экране?» (сквозь неё можно кликать).</summary>
internal sealed class ScreenFlash : Window
{
    private readonly System.Drawing.Rectangle _area;

    private ScreenFlash(System.Drawing.Rectangle area)
    {
        _area = area;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Width = 100;
        Height = 100;
        Content = new Border
        {
            BorderThickness = new Thickness(3),
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
            Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
        };
        SourceInitialized += (_, _) =>
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */);
            // физические пиксели — так рамка точно совпадает со снимком на любом масштабе
            SetWindowPos(h, new IntPtr(-1), _area.Left, _area.Top, _area.Width, _area.Height, 0x0010);
        };
    }

    public static void Show(System.Drawing.Rectangle area)
    {
        var w = new ScreenFlash(area) { Opacity = 0 };
        w.Show();
        var fade = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(650) };
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650))));
        fade.Completed += (_, _) => w.Close();
        w.BeginAnimation(OpacityProperty, fade);
    }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

/// <summary>Карточка над глазами дока: миниатюра снимка, вопрос и ответ ChatGPT (дописывается по мере ответа).</summary>
internal sealed class ScreenAnswerCard : Window
{
    private static readonly List<ScreenAnswerCard> Cards = new();
    private readonly TextBlock _answer;
    private readonly Button _copy;
    private readonly CancellationTokenSource _cts = new();
    private readonly DispatcherTimer _life = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _closeAt = DateTime.MaxValue;

    public CancellationToken Token => _cts.Token;

    private ScreenAnswerCard(string image, string question)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        Title = "Капсула: что на экране";

        var root = new StackPanel();
        var head = new DockPanel();
        var close = new Button { Content = "✕", Style = (Style)Application.Current.Resources["PillButton"], ToolTip = "Закрыть" };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock
        {
            Text = "Капсула смотрит на экран",
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
            VerticalAlignment = VerticalAlignment.Center,
        });
        root.Children.Add(head);

        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var thumb = new Image { MaxWidth = 120, MaxHeight = 80, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // файл снимка удаляется сразу после ответа
            bmp.DecodePixelWidth = 240;
            bmp.UriSource = new Uri(image);
            bmp.EndInit();
            bmp.Freeze();
            thumb.Source = bmp;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        DockPanel.SetDock(thumb, Dock.Left);
        row.Children.Add(thumb);
        row.Children.Add(new TextBlock
        {
            Text = question,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["SubTextBrush"],
            VerticalAlignment = VerticalAlignment.Top,
        });
        root.Children.Add(row);

        _answer = new TextBlock
        {
            Text = "Смотрю…",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
            FontSize = 14,
        };
        root.Children.Add(new ScrollViewer
        {
            Content = _answer,
            MaxHeight = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 10, 0, 0),
        });

        _copy = new Button
        {
            Content = "Копировать ответ",
            Style = (Style)Application.Current.Resources["PillButton"],
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        _copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_answer.Text); } catch { /* буфер занят */ }
        };
        root.Children.Add(_copy);

        Content = new Border
        {
            Child = root,
            Padding = new Thickness(14, 10, 14, 12),
            CornerRadius = new CornerRadius(16),
            Background = (Brush)Application.Current.Resources["GlassBrush"],
            BorderBrush = (Brush)Application.Current.Resources["GlassBorderBrush"],
            BorderThickness = new Thickness(1),
        };

        SizeChanged += (_, _) => Place();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
        _life.Tick += (_, _) =>
        {
            if (IsMouseOver) _closeAt = DateTime.Now.AddSeconds(10); // читают — не убираем
            if (DateTime.Now > _closeAt) Close();
        };
        Closed += (_, _) =>
        {
            _life.Stop();
            _cts.Cancel();
            Cards.Remove(this);
        };
    }

    /// <summary>Открыть карточку над глазами (прошлые закрываются).</summary>
    public static ScreenAnswerCard Open(string image, string question)
    {
        CloseAll();
        var card = new ScreenAnswerCard(image, question);
        Cards.Add(card);
        card.Show();
        card.Place();
        card._life.Start();
        return card;
    }

    public static void CloseAll()
    {
        foreach (ScreenAnswerCard c in Cards.ToList()) c.Close();
    }

    public void SetAnswer(string text, bool done)
    {
        if (!IsLoaded) return;
        _answer.Text = text.Trim().Length > 0 ? text.Trim() : "Смотрю…";
        if (!done) return;
        _copy.Visibility = Visibility.Visible;
        // спокойно исчезает через минуту после ответа (пока курсор над карточкой — нет)
        _closeAt = DateTime.Now.AddSeconds(60);
    }

    /// <summary>Над глазами дока; дока не видно — в правом нижнем углу основного монитора.</summary>
    private void Place()
    {
        if (App.EyesAnchor() is Rect eyes)
        {
            Left = eyes.Left + eyes.Width / 2 - ActualWidth / 2;
            Top = eyes.Top - ActualHeight - 10;
        }
        else
        {
            Rect work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 16;
            Top = work.Bottom - ActualHeight - 16;
        }
    }
}
