using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WikarIsland.Controls;

namespace CapsulDock.Views;

/// <summary>
/// Глаза Капсулы по центру дока — вместо пилюли сверху экрана. Следят за курсором, моргают и засыпают,
/// как в самой Капсуле. Клик — открыть или закрыть панель Капсулы со всем управлением (она вырастает над глазами),
/// правый клик — меню: Neural Core и настройки Капсулы.
/// </summary>
internal sealed class DockEyes : Border
{
    private readonly EyesControl _eyes = new();

    public DockEyes(double size)
    {
        Width = size * 1.45;
        Height = size;
        VerticalAlignment = VerticalAlignment.Bottom;
        Background = Brushes.Transparent; // ловим клик по всей плитке, а не только по зрачкам
        Cursor = Cursors.Hand;
        ToolTip = "Капсула — нажмите, чтобы открыть";
        Child = new Viewbox
        {
            Child = _eyes,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(size * 0.1, size * 0.18, size * 0.1, size * 0.18),
        };
        ApplyStyle();

        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            App.EyesClicked(this);
        };

        // правый клик — тоже «Центр Капсулы»: старое меню глаз переехало в раздел «Управление»
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            App.EyesClicked(this);
        };
    }

    /// <summary>Стиль глаз — из настроек Капсулы (Центр Капсулы → Внешний вид → Глаза).</summary>
    public void ApplyStyle()
    {
        // настройки Капсулы читаются раньше, чем она дозапустится (Started), — поэтому проверяем сами настройки
        if (WikarIsland.App.Settings is { } settings) _eyes.EyeStyle = settings.EyeStyle;
    }

    /// <summary>Где глаза на экране (DIP): по ширине — плитка глаз, по высоте — вся полка дока.</summary>
    public Rect? ScreenRect(FrameworkElement shelf)
    {
        if (!IsVisible || PresentationSource.FromVisual(this) == null) return null;
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        Point eyes = PointToScreen(new Point(0, 0));
        Point top = shelf.PointToScreen(new Point(0, 0));
        return new Rect(eyes.X / dpi.DpiScaleX, top.Y / dpi.DpiScaleY,
            ActualWidth, shelf.ActualHeight);
    }
}
