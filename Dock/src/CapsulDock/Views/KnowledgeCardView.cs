using System;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WikarIsland.Services;

namespace CapsulDock.Views;

/// <summary>
/// Карточка знаний на Капс-экране: портрет (если есть), заголовок, описание, 2–3 предложения,
/// ответы на уточнения; «Подробнее» — полный текст статьи, «Открыть в браузере», крестик.
/// </summary>
public sealed class KnowledgeCardView : Border
{
    private static readonly Color Cyan = Color.FromRgb(54, 203, 255);
    private static readonly HttpClient ImageHttp = CreateHttp();

    private readonly KnowledgeCard _card;
    private readonly StackPanel _followUps = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _short;
    private readonly TextBlock _full;
    private readonly ScrollViewer _scroll;
    private readonly Button _more;

    public KnowledgeCardView(KnowledgeCard card)
    {
        _card = card;
        Width = 420;
        MaxHeight = 620;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        CornerRadius = new CornerRadius(18);
        Background = new SolidColorBrush(Color.FromArgb(232, 10, 18, 36));
        BorderBrush = new SolidColorBrush(Color.FromArgb(90, Cyan.R, Cyan.G, Cyan.B));
        BorderThickness = new Thickness(1);
        Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"];
        // клик по самой карточке не закрывает её (закрывает клик мимо)
        MouseLeftButtonDown += (_, e) => e.Handled = true;
        MouseRightButtonUp += (_, e) => e.Handled = true;

        var image = new Image { Stretch = Stretch.UniformToFill, MaxHeight = 260 };
        var imageBox = new Border
        {
            CornerRadius = new CornerRadius(18, 18, 0, 0),
            ClipToBounds = true,
            Visibility = Visibility.Collapsed,
            Child = image,
        };

        var title = new TextBlock
        {
            Text = card.Title,
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 28, 0),
        };
        var desc = new TextBlock
        {
            Text = card.Description,
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromArgb(220, 155, 238, 255)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = string.IsNullOrWhiteSpace(card.Description) ? Visibility.Collapsed : Visibility.Visible,
        };
        _short = Paragraph(KnowledgeCardParser.SpeakText(card.Extract));
        _full = Paragraph(card.Extract);
        _full.Visibility = Visibility.Collapsed;

        _more = Pill("Подробнее");
        _more.Click += (_, _) => ToggleMore();
        var browser = Pill("Открыть в браузере");
        browser.Visibility = card.PageUrl == null ? Visibility.Collapsed : Visibility.Visible;
        browser.Click += (_, _) =>
        {
            if (card.PageUrl != null) ShellHelper.Open(card.PageUrl);
        };
        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0), Children = { _more, browser } };

        var text = new StackPanel
        {
            Margin = new Thickness(22, 18, 22, 20),
            Children = { title, desc, _short, _full, _followUps, buttons },
        };
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = text };

        var body = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(imageBox, Dock.Top);
        body.Children.Add(imageBox);
        body.Children.Add(_scroll);

        var close = new Button
        {
            Content = "✕",
            Width = 30,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 10, 0),
            Style = (Style)Application.Current.Resources["PillButton"],
            ToolTip = "Закрыть",
        };
        close.Click += (_, _) => KnowledgeCards.Close();

        var root = new Grid();
        root.Children.Add(body);
        root.Children.Add(Brackets());
        root.Children.Add(close);
        Child = root;

        Refresh();
        if (card.ImageUrl != null) _ = LoadImageAsync(card.ImageUrl, image, imageBox);
    }

    /// <summary>Перерисовать ответы на уточнения.</summary>
    public void Refresh()
    {
        _followUps.Children.Clear();
        foreach (string answer in _card.FollowUps)
        {
            _followUps.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, Cyan.R, Cyan.G, Cyan.B)),
                BorderThickness = new Thickness(2, 0, 0, 0),
                Padding = new Thickness(10, 2, 0, 2),
                Margin = new Thickness(0, 6, 0, 0),
                Child = new TextBlock { Text = answer, TextWrapping = TextWrapping.Wrap, FontSize = 14 },
            });
        }
        _followUps.Visibility = _card.FollowUps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_card.FollowUps.Count > 0) _scroll.ScrollToEnd();
    }

    private void ToggleMore()
    {
        bool full = _full.Visibility != Visibility.Visible;
        _full.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        _short.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        _more.Content = full ? "Короче" : "Подробнее";
    }

    /// <summary>Портрет грузим сами (Википедия просит представляться); не загрузился — блока картинки нет.</summary>
    private static async Task LoadImageAsync(string url, Image image, Border box)
    {
        try
        {
            byte[] bytes = await ImageHttp.GetByteArrayAsync(url);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 840;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            image.Source = bmp;
            box.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            WikarIsland.App.LogVoice("  Карточка: картинка не загрузилась — " + ex.Message);
            box.Visibility = Visibility.Collapsed;
        }
    }

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        string ver = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"CapsulDock/{ver} (github.com/Wikaar/Capsul-Dock)");
        return http;
    }

    private static TextBlock Paragraph(string text) => new()
    {
        Text = text,
        FontSize = 15,
        LineHeight = 22,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 12, 0, 0),
    };

    private static Button Pill(string text) => new()
    {
        Content = text,
        Style = (Style)Application.Current.Resources["PillButton"],
        Margin = new Thickness(0, 0, 8, 6),
    };

    /// <summary>Уголки-скобки по краям карточки, как у экранов наведения.</summary>
    private static UIElement Brackets()
    {
        var g = new Grid { IsHitTestVisible = false, Margin = new Thickness(-7) };
        var pen = new SolidColorBrush(Color.FromArgb(220, Cyan.R, Cyan.G, Cyan.B));
        (HorizontalAlignment H, VerticalAlignment V, string Data)[] corners =
        {
            (HorizontalAlignment.Left, VerticalAlignment.Top, "M0,18 L0,0 L18,0"),
            (HorizontalAlignment.Right, VerticalAlignment.Top, "M0,0 L18,0 L18,18"),
            (HorizontalAlignment.Left, VerticalAlignment.Bottom, "M0,0 L0,18 L18,18"),
            (HorizontalAlignment.Right, VerticalAlignment.Bottom, "M18,0 L18,18 L0,18"),
        };
        foreach (var (h, v, data) in corners)
        {
            g.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Stroke = pen,
                StrokeThickness = 2,
                HorizontalAlignment = h,
                VerticalAlignment = v,
            });
        }
        return g;
    }
}
