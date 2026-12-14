using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using CapsulDock.Services;
using WikarIsland.Views;

namespace CapsulDock.Views;

/// <summary>
/// «Центр Капсулы» — одно широкое окно для управления Капсулкой и всех настроек Капсулы и Дока.
/// Слева — разделы с иконками, справа — выбранный раздел с прокруткой, сверху — поиск по настройкам.
/// Окно одно: повторное открытие выводит его на передний план и переключает раздел.
/// Страницы Капсулы — разметка <see cref="CapsulSettings"/>, настройки дока дописываются в её «Slot_…».
/// </summary>
public sealed partial class CenterWindow : Window
{
    /// <summary>Раздел меню: ключ страницы, название, пояснение и значок (Segoe Fluent Icons).</summary>
    private sealed record Section(string Key, string Title, string Subtitle, string Glyph, string Group);

    private static readonly Section[] Sections =
    {
        new("control", "Управление", "Микрофон, сон, мозг, голос и быстрые действия", "", ""),
        new("assistant", "Помощник", "Имя и слово-активатор, пол, язык ввода, микрофон, разговор и перебивание", "", "Капсула"),
        new("voice", "Голос", "Голос Капсулки, приглушение музыки, свой голос Fish Audio", "", "Капсула"),
        new("brains", "Мозги", "Gemini Live, Claude, ChatGPT, Groq — кто отвечает и кто подменяет", "", "Капсула"),
        new("commands", "Команды", "Встроенные команды, свои фразы и свои команды", "", "Капсула"),
        new("memory", "Память и обучение", "Что Капсулка помнит о вас", "", "Капсула"),
        new("music", "Музыка и видео", "Видео YouTube, плеер и музыкальные сервисы", "", "Капсула"),
        new("notify", "Уведомления и слежение", "Уведомления, «Не беспокоить», загрузки, заряд, новости", "", "Капсула"),
        new("look", "Внешний вид", "Глаза, цвет и неон, Neural Core", "", "Капсула"),
        new("general", "Основные", "Запуск с Windows, тема, погода, Pomodoro, резервная копия", "", "Общее"),
        new("dock", "Док и панель", "Значки, мониторы, положение, трей, поиск, обзор окон, раскладки", "", "Док"),
        new("caps", "Капс-экран", "Монитор для Капсули и её виджеты", "", "Док"),
        new("widgets", "Виджеты", "Виджеты на рабочем столе: список, размер, расположение", "", "Док"),
        new("calendar", "Календарь", "Google и свой сервер WCalendar", "", "Док"),
        new("devices", "Устройства и дом", "Телефон, умный дом eWeLink, «что у меня на экране», расход Claude", "", "Док"),
        new("plugins", "Плагины", "Установленные плагины и их страницы настроек", "", "Общее"),
        new("about", "О программе", "Версия, обновления и подсказки", "", "Общее"),
    };

    private static CenterWindow? _open;

    private readonly CapsulSettings _capsul = new();
    private readonly Dictionary<string, RadioButton> _nav = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _title = new() { Style = (Style)Application.Current.FindResource("SetTitle") };
    private readonly TextBlock _subtitle = new() { Style = (Style)Application.Current.FindResource("SetSubtitle") };
    private readonly TextBox _search;
    private readonly Popup _results;
    private readonly StackPanel _resultsList = new();
    private readonly StackPanel _pluginPage = new();
    private string _current = "";

    /// <summary>Открыть Центр на разделе (и, если задан, на блоке с таким заголовком). Окно не дублируется.</summary>
    public static void Open(string section, string? focus = null)
    {
        if (Application.Current?.Dispatcher is { } d && !d.CheckAccess())
        {
            d.BeginInvoke(() => Open(section, focus));
            return;
        }
        try
        {
            if (_open == null)
            {
                _open = new CenterWindow();
                _open.Closed += (_, _) => _open = null;
                _open.Show();
            }
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Activate();
            _open.Navigate(section, focus);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Открыт ли Центр сейчас.</summary>
    public static bool IsOpen => _open != null;

    private CenterWindow()
    {
        // цвета Капсулы (тёмная/светлая тема) кладутся в ресурсы при её запуске; если она ещё не запустилась — кладём сами
        if (!Application.Current.Resources.Contains("ThB_FF0B0B0E")) WikarIsland.Services.Theme.Install(Application.Current.Resources);

        Title = "Центр Капсулы";
        Width = 1100;
        Height = 750;
        MinWidth = 900;
        MinHeight = 600;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        Foreground = UI.TextBrush;
        UseLayoutRounding = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        RestorePlacement();

        // ---------- меню разделов ----------
        var navList = new StackPanel();
        string group = "";
        foreach (Section s in Sections)
        {
            if (s.Group != group)
            {
                group = s.Group;
                navList.Children.Add(new TextBlock
                {
                    Text = group.ToUpperInvariant(),
                    Style = UI.GroupStyle,
                    Margin = new Thickness(10, 14, 0, 6),
                });
            }
            var radio = new RadioButton
            {
                Style = (Style)Application.Current.FindResource("SetNav"),
                GroupName = "CenterNav",
                Tag = s.Key,
                ToolTip = s.Subtitle,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = s.Glyph, Style = (Style)Application.Current.FindResource("SetIcon") },
                        new TextBlock { Text = s.Title, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            };
            radio.Checked += (_, _) => ShowPage(s.Key);
            _nav[s.Key] = radio;
            navList.Children.Add(radio);
        }

        _search = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 13,
            Foreground = UI.TextBrush,
            CaretBrush = UI.TextBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0),
        };
        var searchHint = new TextBlock
        {
            Text = "Поиск настроек",
            FontSize = 13,
            Foreground = UI.SubBrush,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _search.TextChanged += (_, _) =>
        {
            searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            RunSearch();
        };
        _search.PreviewKeyDown += Search_KeyDown;
        var searchIcon = new TextBlock
        {
            Text = "",
            FontFamily = (FontFamily)Application.Current.FindResource("Icons"),
            FontSize = 13,
            Foreground = UI.SubBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var searchGrid = new Grid();
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition());
        searchGrid.Children.Add(searchIcon);
        Grid.SetColumn(searchHint, 1);
        Grid.SetColumn(_search, 1);
        searchGrid.Children.Add(searchHint);
        searchGrid.Children.Add(_search);
        var searchBox = new Border
        {
            Background = Res("ThB_FF1A1A21"),
            BorderBrush = Res("ThB_FF22222A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Height = 36,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 0, 6),
            Child = searchGrid,
            Cursor = Cursors.IBeam,
        };
        searchBox.MouseLeftButtonDown += (_, _) => _search.Focus();

        _results = new Popup
        {
            PlacementTarget = searchBox,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 4,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = new Border
            {
                Background = Res("ThB_FF24242C"),
                BorderBrush = Res("ThB_33FFFFFF"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                Width = 560,
                Child = new ScrollViewer { MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _resultsList },
            },
        };

        var appTitle = new TextBlock
        {
            Text = "Центр Капсулы",
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(6, 2, 0, 12),
            Foreground = UI.TextBrush,
        };
        var navHead = new StackPanel { Background = Brushes.Transparent, Children = { appTitle, searchBox } };
        navHead.MouseLeftButtonDown += Drag;

        var navDock = new DockPanel { Margin = new Thickness(12, 16, 10, 12) };
        DockPanel.SetDock(navHead, Dock.Top);
        navDock.Children.Add(navHead);
        navDock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = navList });

        var nav = new Border
        {
            Background = Res("ThB_FF0F0F13"),
            BorderBrush = Res("ThB_FF22222A"),
            BorderThickness = new Thickness(0, 0, 1, 0),
            CornerRadius = new CornerRadius(14, 0, 0, 14),
            Child = navDock,
        };

        // ---------- заголовок раздела и кнопки окна ----------
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        buttons.Children.Add(WindowButton("", "Свернуть", () => WindowState = WindowState.Minimized));
        buttons.Children.Add(WindowButton("", "Развернуть", () =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
        buttons.Children.Add(WindowButton("", "Закрыть", Close));
        var head = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(28, 16, 12, 6) };
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(new StackPanel { Children = { _title, _subtitle } });
        head.MouseLeftButtonDown += Drag;

        // ---------- страницы ----------
        _capsul.Margin = new Thickness(28, 0, 28, 28);
        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _capsul,
        };
        var right = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        right.Children.Add(head);
        right.Children.Add(_scroll);

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.Children.Add(nav);
        Grid.SetColumn(right, 1);
        layout.Children.Add(right);

        Content = new Border
        {
            Background = Res("ThB_FF0B0B0E"),
            BorderBrush = Res("ThB_33FFFFFF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Child = layout,
        };
        StateChanged += (_, _) =>
        {
            // развёрнутое окно без рамки иначе заходит за край экрана на толщину рамки
            ((Border)Content).Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        };

        BuildPages();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                _search.Focus();
                _search.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && !_search.IsKeyboardFocused)
            {
                Close();
                e.Handled = true;
            }
        };
        Closing += (_, _) => SavePlacement();
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBox or Button) return;
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch (InvalidOperationException) { }
        }
    }

    private static Button WindowButton(string glyph, string tip, Action click)
    {
        var b = new Button
        {
            Content = glyph,
            ToolTip = tip,
            Style = UI.ButtonStyle,
            FontFamily = (FontFamily)Application.Current.FindResource("Icons"),
            FontSize = 11,
            Width = 38,
            Height = 30,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 0, 0),
            Background = Brushes.Transparent,
        };
        b.Click += (_, _) => click();
        return b;
    }

    // ---------- страницы ----------

    /// <summary>Заполнить страницы: Капсула — из разметки, Док — кодом в «Slot_…».</summary>
    private void BuildPages()
    {
        bool capsul = WikarIsland.App.Started;
        if (capsul)
        {
            Safe("настройки Капсулы", _capsul.Load);
        }
        else
        {
            // ядро ещё не запущено (например, ждёт закрытия отдельной Капсулы) — её поля не трогаем
            foreach (Section s in Sections)
            {
                if (_capsul.Page(s.Key) is not { } page) continue;
                foreach (UIElement child in page.Children)
                    if (child is not StackPanel { Name: var n } || !n.StartsWith("Slot_", StringComparison.Ordinal))
                        child.Visibility = Visibility.Collapsed;
            }
        }

        Fill("control", b => BuildControlPage(b, capsul));
        if (capsul) Fill("assistant", b => AssistantSettings.FillAssistant(b, this));
        Fill("commands", b => b.Add(new CommandsPage()));
        if (capsul) Fill("memory", BuildMemoryPage);
        Fill("music", b => BuildMusicPage(b, capsul));
        Fill("general", DockSettings.FillGeneral);
        Fill("general_mid", DockSettings.FillGeneralMid);
        Fill("general_more", DockSettings.FillGeneralMore);
        Fill("dock", DockSettings.FillDock);
        Fill("caps", DockSettings.FillCaps);
        Fill("widgets", BuildWidgetsPage);
        Fill("calendar", DockSettings.FillCalendar);
        Fill("devices", BuildDevicesPage);
        Fill("plugins", b =>
        {
            AssistantSettings.FillPlugins(b, this, OpenPluginPage);
            b.Target.Children.Add(_pluginPage);
        });
        Fill("about", DockSettings.FillAbout);

        if (!capsul)
            foreach (string key in new[] { "assistant", "voice", "brains", "memory", "music", "notify", "look", "general", "calendar", "about" })
                _capsul.Page(key)?.Children.Insert(0, UI.Hint("Капсула ещё не запущена (например, ждёт, пока закроют отдельную Wikar Dynamic Capsul), " +
                                                              "поэтому её настройки здесь пока не видны. Закройте и откройте Центр, когда она запустится."));
    }

    private void Fill(string slot, Action<Blocks> fill)
    {
        if (_capsul.Slot(slot) is not { } panel) return;
        Safe(slot, () => fill(new Blocks(panel)));
    }

    private static void Safe(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Write($"Центр Капсулы: «{what}» не построился — {ex.Message}");
            Log.Error(ex);
        }
    }

    private void BuildDevicesPage(Blocks b)
    {
        DockSettings.FillDevices(b);
        b.Section("Умный дом eWeLink");
        b.Add(new EWeLinkPage());
    }

    /// <summary>Своя страница плагина — под списком плагинов, с кнопкой «Скрыть».</summary>
    private void OpenPluginPage(PluginInfo info)
    {
        _pluginPage.Children.Clear();
        FrameworkElement? page = info.CreateSettingsPage();
        if (page == null) return;
        var blocks = new Blocks(_pluginPage);
        blocks.Section(info.Name);
        blocks.Add(page);
        blocks.Add(UI.Button("Скрыть", () => _pluginPage.Children.Clear(), left: true));
        Dispatcher.BeginInvoke(() => _pluginPage.BringIntoView(), DispatcherPriority.Loaded);
    }

    // ---------- переходы ----------

    private void Navigate(string section, string? focus)
    {
        if (!_nav.ContainsKey(section)) section = "control";
        if (_nav[section].IsChecked == true) ShowPage(section);
        else _nav[section].IsChecked = true;
        if (focus != null)
        {
            FrameworkElement? target = FindHeader(section, focus);
            if (target != null) Reveal(target);
        }
    }

    private void ShowPage(string key)
    {
        _current = key;
        Section s = Sections.First(x => x.Key == key);
        _title.Text = s.Title;
        _subtitle.Text = s.Subtitle;
        foreach (Section x in Sections)
            if (_capsul.Page(x.Key) is { } page)
                page.Visibility = x.Key == key ? Visibility.Visible : Visibility.Collapsed;
        _scroll.ScrollToTop();
        if (App.Config.CenterSection != key)
        {
            App.Config.CenterSection = key;
            App.Config.Save();
        }
    }

    /// <summary>Показать элемент: раскрыть «Дополнительно», прокрутить к нему и ненадолго подсветить его карточку.</summary>
    private void Reveal(FrameworkElement element)
    {
        for (DependencyObject? d = element; d != null; d = LogicalTreeHelper.GetParent(d) ?? VisualTreeHelper.GetParent(d))
            if (d is Expander ex) ex.IsExpanded = true;
        Dispatcher.BeginInvoke(() =>
        {
            element.BringIntoView();
            Border? card = null;
            for (DependencyObject? d = element; d != null; d = VisualTreeHelper.GetParent(d))
            {
                if (d is Border b && b.Style == UI.CardStyle)
                {
                    card = b;
                    break;
                }
            }
            // заголовок блока — подсвечиваем карточку под ним
            if (card == null && element.Parent is Panel parent)
            {
                int i = parent.Children.IndexOf(element);
                for (int j = i + 1; j < parent.Children.Count && j <= i + 3; j++)
                    if (parent.Children[j] is Border b && b.Style == UI.CardStyle) { card = b; break; }
            }
            if (card == null) return;
            Brush old = card.BorderBrush;
            card.BorderBrush = UI.AccentBrush;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                card.BorderBrush = old;
            };
            timer.Start();
        }, DispatcherPriority.Loaded);
    }

    // ---------- размер и место окна ----------

    private void RestorePlacement()
    {
        WindowPlacement? p = App.Config.CenterPlacement;
        if (p == null || p.Width < MinWidth || p.Height < MinHeight) return;
        // окно должно попасть на один из мониторов, иначе — по центру основного
        var rect = new Rect(p.Left, p.Top, p.Width, p.Height);
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        bool visible = screen.IntersectsWith(new Rect(rect.Left + 40, rect.Top + 10, Math.Max(1, rect.Width - 80), 40));
        Width = p.Width;
        Height = p.Height;
        if (visible)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = p.Left;
            Top = p.Top;
        }
        if (p.Maximized) Loaded += (_, _) => WindowState = WindowState.Maximized;
    }

    private void SavePlacement()
    {
        Rect r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (r.IsEmpty || r.Width < 100) return;
        App.Config.CenterPlacement = new WindowPlacement
        {
            Left = r.Left,
            Top = r.Top,
            Width = r.Width,
            Height = r.Height,
            Maximized = WindowState == WindowState.Maximized,
        };
        App.Config.Save();
    }
}
