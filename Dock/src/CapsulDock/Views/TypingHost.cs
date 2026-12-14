using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CapsulDock.Views;

/// <summary>
/// Окно, которое обычно не берёт фокус (виджет на рабочем столе, Капс-экран), но умеет ненадолго его взять,
/// чтобы в нём можно было печатать, — пока окно снова не потеряет фокус.
/// </summary>
public interface ITypingHost
{
    void BeginTyping();
}

public static class TypingHost
{
    /// <summary>Клик пришёлся по полю ввода, кнопке или полосе прокрутки — такой клик не начинает перетаскивание окна.</summary>
    public static bool IsInteractive(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is TextBoxBase or ButtonBase or ScrollBar or Thumb) return true;
        return false;
    }
}
