using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Слежение за папками стопок (FileSystemWatcher): один наблюдатель на папку, сколько бы панелей её ни показывали.
/// Изменения собираются полсекунды и приходят в UI-поток одним событием.
/// </summary>
internal static class StackWatch
{
    private sealed class Entry
    {
        public FileSystemWatcher Watcher = null!;
        public DispatcherTimer Debounce = null!;
        public int Users;
    }

    private static readonly Dictionary<string, Entry> Watchers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>В папке что-то появилось, исчезло или переименовано.</summary>
    public static event Action<string>? Changed;

    public static void Add(string folder)
    {
        if (Watchers.TryGetValue(folder, out Entry? e))
        {
            e.Users++;
            return;
        }
        try
        {
            var entry = new Entry { Users = 1 };
            entry.Debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            entry.Debounce.Tick += (_, _) =>
            {
                entry.Debounce.Stop();
                Changed?.Invoke(folder);
            };
            entry.Watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 32 * 1024,
            };
            Dispatcher ui = Application.Current.Dispatcher;
            void Bump() => ui.BeginInvoke(() =>
            {
                entry.Debounce.Stop();
                entry.Debounce.Start();
            });
            entry.Watcher.Created += (_, _) => Bump();
            entry.Watcher.Deleted += (_, _) => Bump();
            entry.Watcher.Renamed += (_, _) => Bump();
            entry.Watcher.Changed += (_, _) => Bump();
            entry.Watcher.Error += (_, _) => Bump(); // переполнение буфера — просто перечитаем папку
            entry.Watcher.EnableRaisingEvents = true;
            Watchers[folder] = entry;
        }
        catch (Exception ex)
        {
            Log.Write($"стопка {folder}: не слежу за папкой — {ex.Message}");
        }
    }

    public static void Remove(string folder)
    {
        if (!Watchers.TryGetValue(folder, out Entry? e) || --e.Users > 0) return;
        e.Debounce.Stop();
        e.Watcher.Dispose();
        Watchers.Remove(folder);
    }
}

/// <summary>
/// Стопка в доке (как в macOS): значок — превью последних файлов папки, клик — веер (до 12 файлов) или сетка.
/// Файлы можно перетащить из стопки в другие программы; внизу — «Открыть в Проводнике».
/// </summary>
internal sealed class StackTile
{
    private readonly AppItem _item;
    private readonly DockIcon _icon;
    private readonly double _base;
    private readonly Grid _picture = new();
    private Popup? _popup;
    private DateTime _closedAt;
    private List<StackEntry> _entries = new();

    public StackTile(AppItem item, DockIcon icon, double baseSize)
    {
        _item = item;
        _icon = icon;
        _base = baseSize;
        icon.SetPicture(_picture);
        icon.Click += (_, _) => Toggle();
        icon.Loaded += (_, _) =>
        {
            StackWatch.Add(_item.Path);
            StackWatch.Changed += OnChanged;
            Reload();
        };
        icon.Unloaded += (_, _) =>
        {
            StackWatch.Changed -= OnChanged;
            StackWatch.Remove(_item.Path);
            if (_popup != null) _popup.IsOpen = false;
        };
    }

    private void OnChanged(string folder)
    {
        if (!string.Equals(folder, _item.Path, StringComparison.OrdinalIgnoreCase)) return;
        Reload();
        if (_popup is { IsOpen: true }) _popup.Child = BuildPopup(); // открытая стопка обновляется на глазах
    }

    private async void Reload()
    {
        string folder = _item.Path;
        _entries = await System.Threading.Tasks.Task.Run(() => Stacks.Read(folder));
        _icon.ToolTip = $"{_item.Name} — {Count(_entries.Count)}";
        await DrawPictureAsync();
    }

    private static string Count(int n)
    {
        int d = n % 10, h = n % 100;
        string word = d == 1 && h != 11 ? "файл" : d is >= 2 and <= 4 && (h < 12 || h > 14) ? "файла" : "файлов";
        return n == 0 ? "пусто" : $"{n} {word}";
    }

    /// <summary>Значок стопки: превью трёх последних файлов внахлёст, новый — сверху.</summary>
    private async System.Threading.Tasks.Task DrawPictureAsync()
    {
        List<StackEntry> top = Stacks.Sort(_entries, "added").Take(3).Reverse().ToList();
        if (top.Count == 0)
        {
            var empty = new Image { Stretch = Stretch.Uniform, Source = await IconLoader.GetAsync(_item.Path) };
            _picture.Children.Clear();
            _picture.Children.Add(empty);
            return;
        }
        var layers = new List<UIElement>();
        double[] angles = { -9, 7, 0 };
        int start = 3 - top.Count;
        for (int i = 0; i < top.Count; i++)
        {
            ImageSource? src = await IconLoader.ThumbAsync(top[i].Path, 128) ?? await IconLoader.GetAsync(top[i].Path, 128);
            var img = new Image { Source = src, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            layers.Add(new Border
            {
                Child = img,
                Margin = new Thickness(_base * 0.08),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(angles[start + i]),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.45 },
            });
        }
        _picture.Children.Clear();
        foreach (UIElement l in layers) _picture.Children.Add(l);
    }

    // ---------- раскрытая стопка ----------

    public void Toggle()
    {
        if (_popup is { IsOpen: true })
        {
            _popup.IsOpen = false;
            return;
        }
        if ((DateTime.Now - _closedAt).TotalMilliseconds < 250) return; // закрылась этим же нажатием
        if (_popup == null)
        {
            _popup = new Popup
            {
                AllowsTransparency = true,
                StaysOpen = false,
                PopupAnimation = PopupAnimation.Fade,
                PlacementTarget = _icon,
                Placement = PlacementMode.Custom,
                CustomPopupPlacementCallback = Place,
            };
            _popup.Closed += (_, _) => _closedAt = DateTime.Now;
            _popup.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) _popup.IsOpen = false;
            };
        }
        _popup.Child = BuildPopup();
        _popup.IsOpen = true;
        _popup.Child.Focusable = true;
        _popup.Child.Focus();
    }

    private bool _fan;

    /// <summary>Веер растёт вверх от значка, правым краем (значками) над ним; сетка — по центру над значком.</summary>
    private CustomPopupPlacement[] Place(Size popup, Size target, Point offset)
    {
        double x = _fan ? target.Width / 2 - popup.Width + FanIcon / 2 + FanCurve(Math.Max(0, VisibleCount() - 1)) + 14 : (target.Width - popup.Width) / 2;
        return new[] { new CustomPopupPlacement(new Point(x, -popup.Height - 4), PopupPrimaryAxis.Horizontal) };
    }

    private double FanIcon => Math.Max(44, _base * 0.95);

    private static double FanCurve(int k) => k * k * 0.9;

    private int VisibleCount() => Math.Min(_entries.Count, Stacks.FanMax);

    private UIElement BuildPopup()
    {
        List<StackEntry> sorted = Stacks.Sort(_entries, _item.StackSort);
        _fan = Stacks.ViewFor(_item.StackView, sorted.Count) == "fan" && sorted.Count > 0;
        UIElement content = _fan ? Fan(sorted) : GridPanel(sorted);
        return content;
    }

    private Button ExplorerButton()
    {
        var b = new Button
        {
            Content = "Открыть в Проводнике",
            Style = (Style)Application.Current.Resources["PillButton"],
            Margin = new Thickness(0, 8, 0, 0),
        };
        b.Click += (_, _) =>
        {
            if (_popup != null) _popup.IsOpen = false;
            Launcher.Launch(new AppItem { Path = _item.Path });
        };
        return b;
    }

    /// <summary>Веер: файлы снизу вверх (первый по сортировке — ближе к доку), подпись слева от значка.</summary>
    private UIElement Fan(List<StackEntry> sorted)
    {
        var column = new StackPanel { Margin = new Thickness(14) };
        List<StackEntry> shown = sorted.Take(Stacks.FanMax).ToList();
        for (int k = shown.Count - 1; k >= 0; k--)
        {
            FrameworkElement row = FanRow(shown[k]);
            // лёгкая дуга, как у веера в macOS: чем выше, тем правее и с наклоном
            row.Margin = new Thickness(0, 3, FanCurve(shown.Count - 1) - FanCurve(k), 3);
            row.RenderTransformOrigin = new Point(1, 0.5);
            row.RenderTransform = new RotateTransform(-k * 0.9);
            column.Children.Add(row);
        }
        var open = ExplorerButton();
        open.HorizontalAlignment = HorizontalAlignment.Right;
        column.Children.Add(open);
        return new Border { Child = column, Background = Brushes.Transparent }.WithFont();
    }

    private FrameworkElement FanRow(StackEntry e)
    {
        var label = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(215, 0x1E, 0x1E, 0x26)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 3, 9, 4),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = e.Name, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 },
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Transparent };
        row.Children.Add(label);
        row.Children.Add(Thumb(e, FanIcon));
        Hook(row, e);
        return row;
    }

    /// <summary>Сетка: прокручиваемая панель со значками и подписями, как стопка-сетка в macOS.</summary>
    private UIElement GridPanel(List<StackEntry> sorted)
    {
        var panel = new StackPanel();
        var title = new TextBlock { Text = _item.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 8) };
        panel.Children.Add(title);
        var wrap = new WrapPanel { Width = 5 * 104 };
        foreach (StackEntry e in sorted.Take(Stacks.GridMax))
        {
            var cell = new StackPanel { Width = 100, Margin = new Thickness(2, 4, 2, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            FrameworkElement thumb = Thumb(e, 56);
            thumb.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(thumb);
            cell.Children.Add(new TextBlock
            {
                Text = e.Name,
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 32,
                Margin = new Thickness(0, 4, 0, 0),
            });
            cell.MouseEnter += (_, _) => cell.Background = (Brush)Application.Current.Resources["TileHoverBrush"];
            cell.MouseLeave += (_, _) => cell.Background = Brushes.Transparent;
            Hook(cell, e);
            wrap.Children.Add(cell);
        }
        if (sorted.Count == 0) panel.Children.Add(new TextBlock { Text = "Папка пуста", Opacity = 0.7, Margin = new Thickness(4, 10, 4, 10) });
        else panel.Children.Add(new ScrollViewer { Content = wrap, MaxHeight = 430, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        if (sorted.Count > Stacks.GridMax)
            panel.Children.Add(new TextBlock { Text = $"Показаны первые {Stacks.GridMax} из {sorted.Count}", Opacity = 0.7, Margin = new Thickness(4, 6, 0, 0) });
        var open = ExplorerButton();
        open.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(open);
        return new Border
        {
            Background = (Brush)Application.Current.Resources["PopupBrush"],
            BorderBrush = (Brush)Application.Current.Resources["GlassBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14),
            Margin = new Thickness(14),
            Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"],
            Child = panel,
        }.WithFont();
    }

    private static FrameworkElement Thumb(StackEntry e, double size)
    {
        var img = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        ItemImages.LoadThumbInto(img, e.Path, 128, 128);
        return img;
    }

    /// <summary>Клик — открыть, перетаскивание — отдать файл другой программе, правый клик — меню.</summary>
    private void Hook(FrameworkElement el, StackEntry e)
    {
        Point? down = null;
        el.Cursor = Cursors.Hand;
        el.MouseLeftButtonDown += (_, a) =>
        {
            down = a.GetPosition(el);
            a.Handled = true;
        };
        el.MouseMove += (_, a) =>
        {
            if (down is not Point start || a.LeftButton != MouseButtonState.Pressed) return;
            Vector d = a.GetPosition(el) - start;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            down = null;
            if (_popup != null) _popup.StaysOpen = true; // не закрываться, пока тащим
            try
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { e.Path });
                DragDrop.DoDragDrop(el, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            if (_popup != null)
            {
                _popup.StaysOpen = false;
                _popup.IsOpen = false;
            }
        };
        el.MouseLeftButtonUp += (_, a) =>
        {
            if (down == null) return;
            down = null;
            a.Handled = true;
            if (_popup != null) _popup.IsOpen = false;
            Open(e.Path);
        };
        var menu = new ContextMenu();
        menu.Items.Add(DockWindow.Item("Открыть", () => Open(e.Path)));
        menu.Items.Add(DockWindow.Item("Показать в папке", () => Launcher.ShowInExplorer(e.Path)));
        el.ContextMenu = menu;
    }

    private static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    // ---------- меню значка стопки ----------

    /// <summary>Пункты стопки в меню значка: вид, сортировка, Проводник, «показывать как папку».</summary>
    public static void AddMenu(ContextMenu menu, AppItem item)
    {
        var view = new MenuItem { Header = "Вид" };
        foreach (string v in Stacks.Views)
        {
            MenuItem mi = DockWindow.Item(Stacks.ViewName(v), () => Set(item, () => item.StackView = v));
            mi.IsCheckable = true;
            mi.IsChecked = item.StackView == v;
            view.Items.Add(mi);
        }
        menu.Items.Add(view);
        var sort = new MenuItem { Header = "Сортировка" };
        foreach (string s in Stacks.Sorts)
        {
            MenuItem mi = DockWindow.Item(Stacks.SortName(s), () => Set(item, () => item.StackSort = s));
            mi.IsCheckable = true;
            mi.IsChecked = item.StackSort == s;
            sort.Items.Add(mi);
        }
        menu.Items.Add(sort);
        menu.Items.Add(DockWindow.Item("Открыть в Проводнике", () => Launcher.Launch(new AppItem { Path = item.Path })));
        menu.Items.Add(DockWindow.Item("Показывать как папку", () => Set(item, () => item.Stack = false)));
    }

    private static void Set(AppItem item, Action change)
    {
        change();
        App.Config.Save();
        App.RebuildDocks();
    }

    /// <summary>Закрепить папку стопкой (уже закреплённую — превратить в стопку).</summary>
    public static void PinFolder(string folder)
    {
        AppItem? existing = App.Config.Pinned.FirstOrDefault(a => string.Equals(a.Path, folder, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            Set(existing, () => existing.Stack = true);
            return;
        }
        App.Pin(new AppItem { Path = folder, Name = Launcher.DisplayName(folder), Stack = true });
    }

    /// <summary>Папка «Загрузки» — стопка по умолчанию.</summary>
    public static string? Downloads()
    {
        string? path = null;
        try { path = WikarIsland.Services.DownloadService.KnownDownloads(); }
        catch { /* ниже — запасной путь */ }
        path ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return Directory.Exists(path) ? path : null;
    }
}
