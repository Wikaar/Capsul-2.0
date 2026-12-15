using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Launchpad как в macOS: на весь экран, рабочий стол размывается, сетка ярлыков по страницам,
/// поиск сверху. Ярлыки добавляет сам пользователь (из меню «Пуск» или любой файл).
/// </summary>
public sealed class LaunchpadWindow : Window
{
    private const double IconSize = 76;
    private const double CoverW = 150, CoverH = 225;
    private double CellW => GamesView ? 186 : 150;
    private double CellH => GamesView ? 286 : 140;
    /// <summary>Сейчас открыт раздел «Игры» (и не идёт поиск) — крупные карточки-обложки.</summary>
    private bool GamesView => App.Config.LaunchpadTab == "games" && _search.Text.Trim().Length == 0;
    private const string DragFormat = "CapsulDock.LaunchpadItem";

    private readonly Image _sharp = new() { Stretch = Stretch.Fill };
    private readonly Image _blurred = new() { Stretch = Stretch.Fill, Effect = new BlurEffect { Radius = 28, KernelType = KernelType.Gaussian } };
    private readonly Border _dim = new() { Background = new SolidColorBrush(Color.FromArgb(120, 8, 8, 14)) };
    private readonly Grid _content = new();
    private readonly TextBox _search;
    private readonly Grid _viewport = new() { ClipToBounds = true };
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal };
    private readonly TranslateTransform _stripShift = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 96, 0, 0) };
    /// <summary>Строка «Предложения»: программы, которые вы скорее всего откроете сейчас (по привычкам).</summary>
    private readonly StackPanel _suggest = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 140, 0, 0) };
    private int _page;
    private int _pageCount = 1;
    private bool _closing;
    private List<AppItem> _visible = new();
    private bool _dialogOpen;

    public LaunchpadWindow()
    {
        Title = "Launchpad";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];

        _search = new TextBox
        {
            Style = (Style)Application.Current.Resources["GlassTextBox"],
            Width = 280,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 40, 0, 0),
            TextAlignment = TextAlignment.Center,
        };
        _search.TextChanged += (_, _) =>
        {
            _page = 0;
            Relayout();
        };
        _search.PreviewKeyDown += SearchKeys;

        var root = new Grid();
        root.Children.Add(_sharp);
        root.Children.Add(_blurred);
        root.Children.Add(_dim);

        _content.RenderTransformOrigin = new Point(0.5, 0.5);
        _content.RenderTransform = _zoom;
        _content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });
        _content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(70) });
        _content.Children.Add(_search);
        var hint = new TextBlock
        {
            Text = "Поиск",
            Foreground = (Brush)Application.Current.Resources["SubTextBrush"],
            FontSize = 14,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 47, 0, 0),
        };
        _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _content.Children.Add(hint);
        _content.Children.Add(_tabs);
        _content.Children.Add(_suggest);

        _strip.RenderTransform = _stripShift;
        _viewport.Children.Add(_strip);
        Grid.SetRow(_viewport, 1);
        _content.Children.Add(_viewport);
        Grid.SetRow(_dots, 2);
        _dots.VerticalAlignment = VerticalAlignment.Top;
        _content.Children.Add(_dots);
        root.Children.Add(_content);
        Content = root;

        // пустое место — закрыть (как в macOS)
        root.MouseLeftButtonUp += (_, e) =>
        {
            if (!IsInteractive(e.OriginalSource as DependencyObject)) CloseAnimated();
        };
        // фон, который не перехватывает мышь, — делаем «прозрачным для попаданий» через Background
        _viewport.Background = Brushes.Transparent;
        _content.Background = Brushes.Transparent;

        PreviewMouseWheel += (_, e) => GoTo(_page + (e.Delta < 0 ? 1 : -1));
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { CloseAnimated(); e.Handled = true; }
            else if (e.Key == Key.Tab) { SwitchTab(App.Config.LaunchpadTab == "games" ? "apps" : "games"); e.Handled = true; }
        };
        Deactivated += (_, _) =>
        {
            if (!_dialogOpen) CloseAnimated();
        };
        SizeChanged += (_, _) => Relayout();
        // открыли на мониторе с другим масштабом — Windows пересчитала размер, растягиваем снова на весь экран
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(PlaceOnScreen), System.Windows.Threading.DispatcherPriority.Background);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.MakeToolWindow(new WindowInteropHelper(this).Handle);
    }

    // ---------- открытие и закрытие ----------

    public void ShowAnimated()
    {
        _closing = false;
        CaptureDesktop();
        _search.Text = "";
        _page = 0;
        Reload();
        Show();
        PlaceOnScreen();
        Activate();
        _search.Focus();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(260);
        _blurred.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        _dim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        _content.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        _zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.08, 1, dur) { EasingFunction = ease });
        _zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.08, 1, dur) { EasingFunction = ease });
    }

    public void CloseAnimated()
    {
        if (_closing || !IsVisible) return;
        _closing = true;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var dur = TimeSpan.FromMilliseconds(180);
        var fade = new DoubleAnimation(0, dur) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            Hide();
            _closing = false;
            // освобождаем снимок экрана
            _sharp.Source = null;
            _blurred.Source = null;
        };
        _blurred.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
        _dim.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
        _zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.08, dur) { EasingFunction = ease });
        _zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.08, dur) { EasingFunction = ease });
        _content.BeginAnimation(OpacityProperty, fade);
    }

    private MonitorInfo _screen = Monitors.Primary();

    /// <summary>Снимок монитора под курсором: резкий (виден в первый миг) и размытый (проявляется).</summary>
    private void CaptureDesktop()
    {
        _screen = Monitors.UnderCursor();
        Native.RECT mon = _screen.Bounds;
        PlaceOnScreen();
        try
        {
            using var bmp = new System.Drawing.Bitmap(mon.Width, mon.Height);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
                g.CopyFromScreen(mon.Left, mon.Top, 0, 0, bmp.Size);
            IntPtr h = bmp.GetHbitmap();
            try
            {
                BitmapSource full = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                full.Freeze();
                // для размытия хватает четверти разрешения — быстрее
                var small = new TransformedBitmap(full, new ScaleTransform(0.25, 0.25));
                small.Freeze();
                _sharp.Source = full;
                _blurred.Source = small;
            }
            finally
            {
                DeleteObject(h);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            _sharp.Source = null;
            _blurred.Source = null;
        }
    }

    /// <summary>Окно точно на весь монитор (в физических пикселях — верно при любом масштабе).</summary>
    private void PlaceOnScreen()
    {
        IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
        Native.RECT m = _screen.Bounds;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, m.Left, m.Top, m.Width, m.Height, Native.SWP_NOACTIVATE);
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr h);

    // ---------- сетка ----------

    /// <summary>Список ярлыков изменился.</summary>
    public void Reload() => Relayout();

    private void Relayout()
    {
        double w = _viewport.ActualWidth > 0 ? _viewport.ActualWidth : Math.Max(800, Width);
        double h = _viewport.ActualHeight > 0 ? _viewport.ActualHeight : Math.Max(500, Height - 180);
        int cols = Math.Max(3, (int)((w - 160) / CellW));
        int rows = Math.Max(2, (int)(h / CellH));
        int perPage = cols * rows;

        string q = _search.Text.Trim();
        bool searching = q.Length > 0;
        string tab = App.Config.LaunchpadTab == "games" ? "games" : "apps";
        RenderTabs(searching);
        RenderSuggestions(searching);
        // поиск идёт по обоим разделам, без поиска — только открытый раздел
        _visible = App.Config.Launchpad
            .Where(a => searching ? NameOf(a).Contains(q, StringComparison.CurrentCultureIgnoreCase) : (a.IsGame ? "games" : "apps") == tab)
            .ToList();

        var tiles = new List<FrameworkElement>();
        foreach (AppItem item in _visible) tiles.Add(GamesView ? GameTile(item) : Tile(item));
        if (!searching) tiles.Add(AddTile());

        _strip.Children.Clear();
        _pageCount = Math.Max(1, (int)Math.Ceiling(tiles.Count / (double)perPage));
        for (int p = 0; p < _pageCount; p++)
        {
            var page = new Grid { Width = w, Height = h, Background = Brushes.Transparent };
            var inner = new UniformGrid { Columns = cols, Rows = rows, Width = cols * CellW, Height = rows * CellH, VerticalAlignment = VerticalAlignment.Top };
            foreach (FrameworkElement t in tiles.Skip(p * perPage).Take(perPage)) inner.Children.Add(t);
            page.Children.Add(inner);
            _strip.Children.Add(page);
        }

        if (_visible.Count == 0 && !searching) ShowEmptyHint();
        else if (searching && _visible.Count == 0) ShowNothingFound();

        _page = Math.Clamp(_page, 0, _pageCount - 1);
        _stripShift.BeginAnimation(TranslateTransform.XProperty, null);
        _stripShift.X = -_page * w;
        RenderDots();
    }

    /// <summary>
    /// «Предложения» сверху: по привычкам (Капсула → Память и обучение) — что обычно открывают в это время
    /// или сразу после только что запущенной программы. Только ярлыки, которые уже есть в Launchpad или доке.
    /// </summary>
    private void RenderSuggestions(bool searching)
    {
        _suggest.Children.Clear();
        var items = new List<AppItem>();
        if (!searching && WikarIsland.App.Started)
        {
            try
            {
                List<string> likely = WikarIsland.Services.Habits.HabitSuggester.LikelyNow();
                var all = App.Config.Launchpad.Concat(App.Config.Pinned).ToList();
                foreach (string name in likely)
                {
                    AppItem? item = all.FirstOrDefault(a => Launcher.HabitName(a) == name);
                    if (item != null && !items.Contains(item)) items.Add(item);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
        _content.RowDefinitions[0].Height = new GridLength(items.Count > 0 ? 250 : 150);
        if (items.Count == 0) return;
        _suggest.Children.Add(new TextBlock
        {
            Text = "Предложения",
            Foreground = (Brush)Application.Current.Resources["SubTextBrush"],
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 18, 18),
        });
        foreach (AppItem item in items.Take(6))
        {
            var img = new Image { Width = 52, Height = 52, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            ItemImages.LoadIconInto(img, item);
            var tile = new StackPanel
            {
                Width = 92,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = NameOf(item),
                Children =
                {
                    img,
                    new TextBlock
                    {
                        Text = NameOf(item),
                        Foreground = Brushes.White,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        TextAlignment = TextAlignment.Center,
                        Margin = new Thickness(0, 6, 0, 0),
                    },
                },
            };
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Launcher.Activate(item, default, "launchpad");
                CloseAnimated();
            };
            _suggest.Children.Add(tile);
        }
    }

    /// <summary>Нажатие пришлось на ярлык, кнопку или поле поиска — не закрывать.</summary>
    private static bool IsInteractive(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is TextBox or ButtonBase) return true;
            if (d is FrameworkElement fe && fe.Cursor == Cursors.Hand) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static string NameOf(AppItem a) => string.IsNullOrWhiteSpace(a.Name) ? Launcher.DisplayName(a.Path) : a.Name;

    private void ShowEmptyHint()
    {
        if (_strip.Children.Count == 0) return;
        var page = (Grid)_strip.Children[0];
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = GamesView ? "Здесь будут ваши игры" : "Здесь будут ваши программы",
            FontSize = 24,
            FontWeight = FontWeights.Light,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = GamesView
                ? "Игры Steam, Epic Games и Battle.net находятся сами — выберите нужные"
                : "Добавьте ярлыки из меню «Пуск» или выберите любую программу",
            FontSize = 14,
            Foreground = (Brush)Application.Current.Resources["SubTextBrush"],
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 18),
        });
        var add = new Button { Content = GamesView ? "Добавить игры…" : "Добавить программы…", Style = (Style)Application.Current.Resources["AccentButton"], HorizontalAlignment = HorizontalAlignment.Center };
        add.Click += (_, _) => OpenAddDialog();
        panel.Children.Add(add);
        page.Children.Clear();
        page.Children.Add(panel);
    }

    private void ShowNothingFound()
    {
        var page = (Grid)_strip.Children[0];
        page.Children.Clear();
        page.Children.Add(new TextBlock
        {
            Text = "Ничего не найдено",
            FontSize = 20,
            FontWeight = FontWeights.Light,
            Foreground = (Brush)Application.Current.Resources["SubTextBrush"],
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
    }

    private FrameworkElement Tile(AppItem item)
    {
        FrameworkElement img = ItemImages.HasCover(item) ? CoverThumb(item) : IconImage(item);
        return WireTile(item, img);
    }

    /// <summary>Подпись, увеличение при наведении, запуск, перестановка и меню — общие для значков и обложек.</summary>
    private FrameworkElement WireTile(AppItem item, FrameworkElement img)
    {
        var scale = new ScaleTransform(1, 1);
        img.RenderTransformOrigin = new Point(0.5, 0.5);
        img.RenderTransform = scale;
        var name = new TextBlock
        {
            Text = NameOf(item),
            Foreground = Brushes.White,
            FontSize = 13,
            MaxWidth = CellW - 16,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
            Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.7 },
        };
        var tile = new StackPanel
        {
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { img, name },
            ToolTip = NameOf(item),
            Tag = item,
            AllowDrop = true,
        };
        ToolTipService.SetPlacement(tile, PlacementMode.Bottom);
        ToolTipService.SetInitialShowDelay(tile, 700);
        tile.MouseEnter += (_, _) => Zoom(scale, 1.1);
        tile.MouseLeave += (_, _) => Zoom(scale, 1.0);

        Point? press = null;
        tile.MouseLeftButtonDown += (_, e) =>
        {
            press = e.GetPosition(tile);
            e.Handled = true;
        };
        tile.MouseMove += (_, e) =>
        {
            if (press is not Point start || e.LeftButton != MouseButtonState.Pressed || _search.Text.Length > 0) return;
            Vector d = e.GetPosition(tile) - start;
            if (Math.Abs(d.X) < 10 && Math.Abs(d.Y) < 10) return;
            press = null;
            tile.Opacity = 0.35;
            DragDrop.DoDragDrop(tile, new DataObject(DragFormat, item), DragDropEffects.Move);
            tile.Opacity = 1;
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            bool click = press != null;
            press = null;
            e.Handled = true;
            if (!click) return;
            Launcher.Activate(item, default, "launchpad");
            CloseAnimated();
        };
        // перестановка: отпустили ярлык на другом — встаёт на его место
        tile.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        tile.Drop += (_, e) =>
        {
            if (e.Data.GetData(DragFormat) is AppItem moved && moved != item)
            {
                List<AppItem> list = App.Config.Launchpad;
                int to = list.IndexOf(item);
                list.Remove(moved);
                list.Insert(Math.Clamp(to, 0, list.Count), moved);
                App.Config.Save();
                Relayout();
            }
            e.Handled = true;
        };
        tile.ContextMenu = TileMenu(item);
        return tile;
    }

    private static Image IconImage(AppItem item)
    {
        var img = new Image { Width = IconSize, Height = IconSize, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        ItemImages.LoadIconInto(img, item);
        return img;
    }

    /// <summary>Обложка игры квадратиком размером со значок (в поиске и в разделе «Программы»).</summary>
    private static Border CoverThumb(AppItem item)
    {
        var b = new Border { Width = IconSize, Height = IconSize, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) };
        ItemImages.LoadCoverInto(b, item);
        return b;
    }

    /// <summary>Карточка игры: вертикальная обложка, как в библиотеке Steam.</summary>
    private FrameworkElement GameTile(AppItem item)
    {
        var card = new Border
        {
            Width = CoverW,
            Height = CoverH,
            CornerRadius = new CornerRadius(12),
            Background = new LinearGradientBrush(Color.FromRgb(0x34, 0x34, 0x46), Color.FromRgb(0x1A, 0x1A, 0x24), 90),
            BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.5 },
        };
        if (ItemImages.HasCover(item))
        {
            ItemImages.LoadCoverInto(card, item);
        }
        else
        {
            // обложки нет — значок по центру карточки
            card.Child = new Image { Width = 84, Height = 84, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ItemImages.LoadIconInto((Image)card.Child, item);
        }
        return WireTile(item, card);
    }

    private static void Zoom(ScaleTransform s, double to)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuadraticEase() };
        s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    private FrameworkElement AddTile()
    {
        var circle = new Border
        {
            Width = IconSize,
            Height = IconSize,
            CornerRadius = new CornerRadius(IconSize / 2),
            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            Child = new TextBlock
            {
                Text = "+",
                FontSize = 40,
                FontWeight = FontWeights.Light,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -6, 0, 0),
            },
        };
        var tile = new StackPanel
        {
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                circle,
                new TextBlock
                {
                    Text = "Добавить",
                    Foreground = Brushes.White,
                    FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 8, 0, 0),
                },
            },
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenAddDialog();
        };
        return tile;
    }

    private ContextMenu TileMenu(AppItem item)
    {
        var menu = new ContextMenu();
        menu.Items.Add(DockWindow.Item("Открыть", () =>
        {
            Launcher.Activate(item, default, "launchpad");
            CloseAnimated();
        }));
        static bool Same(AppItem a, AppItem b) => string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase) && a.Args == b.Args;
        bool pinned = App.Config.Pinned.Any(p => Same(p, item));
        menu.Items.Add(DockWindow.Item(pinned ? "Убрать из дока" : "Закрепить в доке", () =>
        {
            if (pinned)
            {
                AppItem? p = App.Config.Pinned.FirstOrDefault(x => Same(x, item));
                if (p != null) App.Unpin(p);
            }
            else
            {
                App.Pin(new AppItem { Path = item.Path, Name = item.Name, Args = item.Args, Category = item.Category, Image = item.Image });
            }
            Relayout();
        }));
        menu.Items.Add(DockWindow.Item("Переименовать…", () => Rename(item)));
        menu.Items.Add(DockWindow.Item(item.IsGame ? "Перенести в «Программы»" : "Перенести в «Игры»", () =>
        {
            item.Category = item.IsGame ? "apps" : "games";
            App.Config.Save();
            Relayout();
        }));
        menu.Items.Add(DockWindow.Item("Показать в папке", () =>
        {
            Launcher.ShowInExplorer(item.Path);
            CloseAnimated();
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(DockWindow.Item("Убрать из Launchpad", () =>
        {
            App.Config.Launchpad.Remove(item);
            App.Config.Save();
            Relayout();
        }));
        return menu;
    }

    private void Rename(AppItem item)
    {
        _dialogOpen = true;
        string? name = InputDialog.Ask(this, "Название ярлыка", NameOf(item));
        _dialogOpen = false;
        Activate();
        if (string.IsNullOrWhiteSpace(name)) return;
        item.Name = name.Trim();
        App.Config.Save();
        Relayout();
    }

    private void OpenAddDialog()
    {
        _dialogOpen = true;
        string category = App.Config.LaunchpadTab == "games" ? "games" : "apps";
        var dlg = new AddAppsWindow(category) { Owner = this };
        bool? ok = dlg.ShowDialog();
        _dialogOpen = false;
        Activate();
        if (ok == true && dlg.Selected.Count > 0)
        {
            foreach (AppItem a in dlg.Selected)
            {
                a.Category = category;
                if (!App.Config.Launchpad.Any(x => string.Equals(x.Path, a.Path, StringComparison.OrdinalIgnoreCase) && x.Args == a.Args))
                    App.Config.Launchpad.Add(a);
            }
            App.Config.Save();
            Relayout();
            GoTo(_pageCount - 1); // к новым ярлыкам
        }
        _search.Focus();
    }

    // ---------- разделы ----------

    private void RenderTabs(bool searching)
    {
        _tabs.Children.Clear();
        _tabs.Opacity = searching ? 0.35 : 1;
        foreach ((string key, string title) in new[] { ("apps", "Программы"), ("games", "Игры") })
        {
            bool active = App.Config.LaunchpadTab == key || (key == "apps" && App.Config.LaunchpadTab != "games");
            int count = App.Config.Launchpad.Count(a => (a.IsGame ? "games" : "apps") == key);
            var tab = new Border
            {
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(18, 6, 18, 6),
                Margin = new Thickness(4, 0, 4, 0),
                Cursor = Cursors.Hand,
                Background = active
                    ? new SolidColorBrush(Color.FromArgb(70, 255, 255, 255))
                    : new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                Child = new TextBlock
                {
                    Text = count > 0 ? $"{title}  {count}" : title,
                    Foreground = Brushes.White,
                    FontSize = 14,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                },
            };
            string target = key;
            tab.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _search.Text = "";
                SwitchTab(target);
            };
            _tabs.Children.Add(tab);
        }
    }

    private void SwitchTab(string tab)
    {
        if (App.Config.LaunchpadTab == tab) return;
        App.Config.LaunchpadTab = tab;
        App.Config.Save();
        _page = 0;
        Relayout();
        // лёгкое проявление нового раздела
        _viewport.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(220)));
    }

    // ---------- страницы ----------

    private void GoTo(int page)
    {
        page = Math.Clamp(page, 0, _pageCount - 1);
        if (page == _page && _stripShift.X == -page * _viewport.ActualWidth) return;
        _page = page;
        var anim = new DoubleAnimation(-page * _viewport.ActualWidth, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        _stripShift.BeginAnimation(TranslateTransform.XProperty, anim);
        RenderDots();
    }

    private void RenderDots()
    {
        _dots.Children.Clear();
        if (_pageCount < 2) return;
        for (int i = 0; i < _pageCount; i++)
        {
            int target = i;
            var dot = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(5),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(i == _page ? Color.FromArgb(240, 255, 255, 255) : Color.FromArgb(90, 255, 255, 255)),
            };
            dot.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                GoTo(target);
            };
            _dots.Children.Add(dot);
        }
    }

    private void SearchKeys(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when _visible.Count > 0 && _search.Text.Length > 0:
                Launcher.Activate(_visible[0], default, "launchpad");
                CloseAnimated();
                e.Handled = true;
                break;
            case Key.Right when _search.Text.Length == 0:
            case Key.PageDown:
                GoTo(_page + 1);
                e.Handled = true;
                break;
            case Key.Left when _search.Text.Length == 0:
            case Key.PageUp:
                GoTo(_page - 1);
                e.Handled = true;
                break;
        }
    }
}
