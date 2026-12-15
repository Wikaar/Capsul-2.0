using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>Значок программы в доке: картинка, точка «открыто», подпись, прыжок при запуске.</summary>
public sealed class DockIcon : StackPanel
{
    private readonly Border _box = new();
    private readonly Rectangle _dot;
    private readonly TranslateTransform _lift = new();
    private readonly double _base;
    private double _scale = 1;
    private Point? _pressAt;

    /// <summary>Ярлык программы; null — служебный значок (Launchpad).</summary>
    public AppItem? Item { get; }

    public event EventHandler? Click;

    public DockIcon(AppItem? item, double baseSize)
    {
        Item = item;
        _base = baseSize;
        Orientation = Orientation.Vertical;
        VerticalAlignment = VerticalAlignment.Bottom;
        Background = Brushes.Transparent; // ловить мышь и в промежутках
        Cursor = Cursors.Hand;

        _box.Width = _box.Height = baseSize;
        _box.RenderTransform = _lift;
        Children.Add(_box);

        _dot = new Rectangle
        {
            RadiusX = 2,
            RadiusY = 2,
            Width = Math.Max(9, baseSize * .24),
            Height = 4,
            Margin = new Thickness(0, 2, 0, 2),
            Fill = new LinearGradientBrush(Color.FromRgb(68, 238, 255), Color.FromRgb(172, 151, 255), 0),
            Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Children.Add(_dot);

        if (item != null)
        {
            ToolTip = string.IsNullOrWhiteSpace(item.Name) ? Launcher.DisplayName(item.Path) : item.Name;
            if (ItemImages.HasCover(item))
            {
                // игра с обложкой — скруглённый квадрат с картинкой
                var cover = new Border { CornerRadius = new CornerRadius(baseSize * 0.22), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) };
                _box.Child = cover;
                ItemImages.LoadCoverInto(cover, item);
            }
            else
            {
                var img = new Image { Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                _box.Child = img;
                ItemImages.LoadIconInto(img, item);
            }
        }
        ToolTipService.SetInitialShowDelay(this, 150);
        ToolTipService.SetBetweenShowDelay(this, 0);
    }

    /// <summary>Заменить картинку значка (стопка рисует превью своих файлов).</summary>
    public void SetPicture(UIElement picture) => _box.Child = picture;

    /// <summary>Значок запущенной (не закреплённой) программы — справа в доке.</summary>
    public static DockIcon ForRunning(RunningApp app, double baseSize)
    {
        var icon = new DockIcon(null, baseSize) { ToolTip = app.Name, Running = true };
        var img = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        icon._box.Child = img;
        if (app.ExePath != null) LoadPath(img, app.ExePath, app.WindowIcon);
        else if (app.Aumid != null) LoadPath(img, @"shell:AppsFolder\" + app.Aumid, app.WindowIcon);
        else img.Source = app.WindowIcon;
        return icon;
    }

    private static async void LoadPath(Image img, string path, ImageSource? fallback)
    {
        img.Source = fallback;
        ImageSource? big = await IconLoader.GetAsync(path);
        if (big != null) img.Source = big;
    }

    /// <summary>Служебный значок Launchpad: плитка с сеткой цветных квадратов.</summary>
    public static DockIcon ForLaunchpad(double baseSize)
    {
        var icon = new DockIcon(null, baseSize) { ToolTip = "Launchpad (Ctrl+Alt+Пробел)" };
        icon._box.Child = LaunchpadGlyph();
        return icon;
    }

    public static FrameworkElement LaunchpadGlyph()
    {
        var tile = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = new LinearGradientBrush(Color.FromRgb(0x3A, 0x3A, 0x48), Color.FromRgb(0x1C, 0x1C, 0x26), 90),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7),
        };
        var grid = new UniformGrid3();
        Color[] colors =
        {
            Color.FromRgb(0xFF, 0x5F, 0x57), Color.FromRgb(0xFF, 0xBD, 0x2E), Color.FromRgb(0x28, 0xC8, 0x40),
            Color.FromRgb(0x5E, 0xA0, 0xFF), Color.FromRgb(0xA7, 0x78, 0xFF), Color.FromRgb(0xFF, 0x7A, 0xC6),
            Color.FromRgb(0x4D, 0xD0, 0xE1), Color.FromRgb(0xFF, 0x9F, 0x43), Color.FromRgb(0xC8, 0xD0, 0xE0),
        };
        foreach (Color c in colors)
            grid.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(c), Margin = new Thickness(1.6) });
        tile.Child = grid;
        return new Viewbox { Child = new Grid { Width = 52, Height = 52, Children = { tile } } };
    }

    /// <summary>Увеличение под курсором (1 — обычный размер).</summary>
    public double Scale
    {
        get => _scale;
        set
        {
            _scale = value;
            _box.Width = _box.Height = _base * value;
        }
    }

    public bool Running
    {
        get => _dot.Opacity > 0;
        set => _dot.Opacity = value ? 1 : 0;
    }

    /// <summary>Прыжок значка — программа запускается (как в macOS).</summary>
    public void Bounce()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var anim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1100) };
        double h = -_base * 0.38;
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(h, KeyTime.FromPercent(0.18), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0.38), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(h * 0.6, KeyTime.FromPercent(0.56), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0.74), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(h * 0.25, KeyTime.FromPercent(0.87), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        _lift.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressAt = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressAt is not Point start || Item == null || e.LeftButton != MouseButtonState.Pressed) return;
        Vector d = e.GetPosition(this) - start;
        if (Math.Abs(d.X) < 8 && Math.Abs(d.Y) < 8) return;
        // начали перетаскивать: переставить в доке или утащить вверх, чтобы убрать
        _pressAt = null;
        ReleaseMouseCapture();
        Opacity = 0.35;
        DragDropEffects result = DragDrop.DoDragDrop(this, new DataObject(DockWindow.DragFormat, Item), DragDropEffects.Move);
        Opacity = 1;
        if (result == DragDropEffects.None) (Window.GetWindow(this) as DockWindow)?.DraggedOut(Item);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        bool click = _pressAt != null && IsMouseOver;
        _pressAt = null;
        ReleaseMouseCapture();
        if (click) Click?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
}

/// <summary>Сетка 3×3 для значка Launchpad.</summary>
internal sealed class UniformGrid3 : System.Windows.Controls.Primitives.UniformGrid
{
    public UniformGrid3()
    {
        Rows = 3;
        Columns = 3;
    }
}
