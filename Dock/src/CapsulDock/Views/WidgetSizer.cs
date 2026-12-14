using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>Виджет умеет занять заданную высоту (чат — растягивает ленту сообщений, календарь — список событий).</summary>
public interface IFlexWidget
{
    void FitHeight(double height);
}

/// <summary>
/// Ручки размера у виджета (рабочий стол и Капс-экран): правый край — ширина, нижний — высота,
/// правый нижний угол — весь виджет крупнее или мельче (по диагонали). Видны под мышью, если виджет не закреплён;
/// размер сохраняется вместе с положением.
/// </summary>
public static class WidgetSizer
{
    public const double MinWidth = 160, MinHeight = 80, MinScale = 0.6, MaxScale = 2.5;

    /// <param name="content">Сам виджет — ему задаются ширина и высота.</param>
    /// <param name="size">Где хранится размер.</param>
    /// <param name="locked">Виджет закреплён — ручек нет.</param>
    /// <param name="saved">Размер поменяли (кнопку мыши отпустили) — сохранить настройки.</param>
    /// <param name="outside">На сколько ручки выступают за содержимое (до края карточки).</param>
    public static FrameworkElement Wrap(FrameworkElement content, IWidgetSize size, Func<bool> locked, Action saved, double outside)
    {
        // ширина, задуманная самим виджетом (часы 300, погода 330…) — к ней возвращаемся при «как задумано»
        var root = new Grid { Tag = content.Width };
        root.Children.Add(content);
        Apply(content, root, size);

        Border right = Grip(Cursors.SizeWE, new Thickness(0, 0, -outside, 0), HorizontalAlignment.Right, VerticalAlignment.Stretch, 10, double.NaN);
        Border bottom = Grip(Cursors.SizeNS, new Thickness(0, 0, 0, -outside), HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 10);
        Border corner = Grip(Cursors.SizeNWSE, new Thickness(0, 0, -outside, -outside), HorizontalAlignment.Right, VerticalAlignment.Bottom, 22, 22);
        corner.Child = new TextBlock
        {
            Text = "◢",
            FontSize = 12,
            Opacity = 0.55,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 3, 1),
        };
        root.Children.Add(right);
        root.Children.Add(bottom);
        root.Children.Add(corner);

        void ShowGrips(bool on)
        {
            Visibility v = on && !locked() ? Visibility.Visible : Visibility.Hidden;
            right.Visibility = bottom.Visibility = corner.Visibility = v;
        }
        ShowGrips(false);
        root.MouseEnter += (_, _) => ShowGrips(true);
        root.MouseLeave += (_, _) =>
        {
            if (!right.IsMouseCaptured && !bottom.IsMouseCaptured && !corner.IsMouseCaptured) ShowGrips(false);
        };

        Hook(right, content, root, size, saved, Mode.Width);
        Hook(bottom, content, root, size, saved, Mode.Height);
        Hook(corner, content, root, size, saved, Mode.Scale);
        return root;
    }

    /// <summary>Вернуть размер «как задумано».</summary>
    public static void Reset(FrameworkElement wrapped, IWidgetSize size)
    {
        size.Width = 0;
        size.Height = 0;
        size.Scale = 1;
        if (wrapped is Grid g && g.Children.Count > 0 && g.Children[0] is FrameworkElement content) Apply(content, g, size);
    }

    /// <summary>Масштаб целиком (из «Центра Капсулы» → «Виджеты»).</summary>
    public static void SetScale(FrameworkElement wrapped, IWidgetSize size, double scale)
    {
        size.Scale = scale;
        if (wrapped is Grid g && g.Children.Count > 0 && g.Children[0] is FrameworkElement content) Apply(content, g, size);
    }

    private enum Mode { Width, Height, Scale }

    private static Border Grip(Cursor cursor, Thickness margin, HorizontalAlignment h, VerticalAlignment v, double width, double height) => new()
    {
        // почти прозрачный фон — за ручку можно взяться, но её не видно
        Background = new SolidColorBrush(Color.FromArgb(0x01, 0xFF, 0xFF, 0xFF)),
        Cursor = cursor,
        Margin = margin,
        HorizontalAlignment = h,
        VerticalAlignment = v,
        Width = width,
        Height = height,
        ToolTip = cursor == Cursors.SizeNWSE ? "Тянуть — весь виджет крупнее или мельче" : cursor == Cursors.SizeWE ? "Тянуть — ширина" : "Тянуть — высота",
    };

    private static void Apply(FrameworkElement content, FrameworkElement root, IWidgetSize size)
    {
        double designed = root.Tag is double d ? d : double.NaN;
        content.Width = size.Width > 0 ? size.Width : designed;
        if (content is IFlexWidget flex) flex.FitHeight(size.Height);
        else content.MinHeight = size.Height > 0 ? size.Height : 0;
        double s = size.Scale is > 0 ? Math.Clamp(size.Scale, MinScale, MaxScale) : 1;
        root.LayoutTransform = Math.Abs(s - 1) < 0.001 ? Transform.Identity : new ScaleTransform(s, s);
    }

    private static void Hook(Border grip, FrameworkElement content, FrameworkElement root, IWidgetSize size, Action saved, Mode mode)
    {
        Point start = default;
        double startW = 0, startH = 0, startScale = 1;
        bool dragging = false;

        grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // не начинать перетаскивание самого виджета
            dragging = true;
            start = Screen(grip, e);
            startW = size.Width > 0 ? size.Width : content.ActualWidth;
            startH = size.Height > 0 ? size.Height : content.ActualHeight;
            startScale = size.Scale is > 0 ? size.Scale : 1;
            grip.CaptureMouse();
        };
        grip.MouseMove += (_, e) =>
        {
            if (!dragging || e.LeftButton != MouseButtonState.Pressed) return;
            Vector d = Screen(grip, e) - start;
            switch (mode)
            {
                case Mode.Width:
                    size.Width = Math.Round(Math.Max(MinWidth, startW + d.X / startScale));
                    break;
                case Mode.Height:
                    size.Height = Math.Round(Math.Max(MinHeight, startH + d.Y / startScale));
                    break;
                case Mode.Scale:
                    double baseW = Math.Max(1, startW * startScale);
                    double baseH = Math.Max(1, startH * startScale);
                    double k = Math.Max((baseW + d.X) / baseW, (baseH + d.Y) / baseH);
                    size.Scale = Math.Round(Math.Clamp(startScale * k, MinScale, MaxScale), 2);
                    break;
            }
            Apply(content, root, size);
            e.Handled = true;
        };
        void End()
        {
            if (!dragging) return;
            dragging = false;
            if (grip.IsMouseCaptured) grip.ReleaseMouseCapture();
            saved();
        }
        grip.MouseLeftButtonUp += (_, e) =>
        {
            End();
            e.Handled = true;
        };
        grip.LostMouseCapture += (_, _) => End();
    }

    /// <summary>Точка мыши в независимых от масштаба единицах экрана: окно растёт, пока тянут, — от него не считаем.</summary>
    private static Point Screen(Visual v, MouseEventArgs e)
    {
        Point device = v.PointToScreen(e.GetPosition(v as IInputElement));
        PresentationSource? src = PresentationSource.FromVisual(v);
        return src?.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice.Transform(device) : device;
    }
}
