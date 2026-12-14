using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Кирпичики страниц «Центра Капсулы»: те же стили, что у настроек Капсулы (SetCard, SetCheck, SetHint…),
/// поэтому страницы дока и Капсулы выглядят одинаково и следуют теме (тёмной или светлой).
/// </summary>
internal static class UI
{
    private static object Res(string key) => Application.Current.FindResource(key);

    public static Style GroupStyle => (Style)Res("SetGroup");
    public static Style CardStyle => (Style)Res("SetCard");
    public static Style HintStyle => (Style)Res("SetHint");
    public static Style CheckStyle => (Style)Res("SetCheck");
    public static Style RadioStyle => (Style)Res("SetRadio");
    public static Style ButtonStyle => (Style)Res("SetButton");
    public static Style AccentStyle => (Style)Res("SetAccentButton");
    public static Style BoxStyle => (Style)Res("SetBox");
    public static Style PasswordStyle => (Style)Res("SetPassword");
    public static Style MoreStyle => (Style)Res("SetMore");

    public static Brush TextBrush => (Brush)Res("TextMain");
    public static Brush SubBrush => (Brush)Res("TextDim");
    public static Brush AccentBrush => (Brush)Res("Accent");
    public static Brush TileBrush => (Brush)Res("ThB_FF1F1F24");
    /// <summary>Фон окна Центра (и его диалогов) в текущей теме Капсулы.</summary>
    public static Brush WindowBrush => (Brush)Res("ThB_FF0B0B0E");
    public static Brush BorderBrush => (Brush)Res("ThB_33FFFFFF");

    /// <summary>Заголовок блока (как у настроек Капсулы: мелкие заглавные буквы).</summary>
    public static TextBlock Section(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        Style = GroupStyle,
        Margin = new Thickness(4, 14, 0, 6),
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = HintStyle,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 6, 0, 0),
    };

    public static CheckBox Check(string text, bool value, Action<bool> changed)
    {
        var c = new CheckBox
        {
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            IsChecked = value,
            Style = CheckStyle,
        };
        c.Checked += (_, _) => changed(true);
        c.Unchecked += (_, _) => changed(false);
        return c;
    }

    public static Button Button(string text, Action click, bool left = false)
    {
        var b = new Button
        {
            Content = text,
            Style = ButtonStyle,
            Margin = left ? new Thickness(0, 6, 6, 0) : new Thickness(8, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Выбор одного из вариантов кнопками: выбранная — акцентная.</summary>
    public static FrameworkElement Choice((string value, string title)[] options, string current, Action<string> picked)
    {
        var panel = new WrapPanel();
        var buttons = new List<(Button b, string v)>();
        void Mark(string v)
        {
            foreach ((Button b, string bv) in buttons) b.Style = bv == v ? AccentStyle : ButtonStyle;
        }
        foreach ((string value, string title) in options)
        {
            var b = new Button { Content = title, Margin = new Thickness(0, 2, 6, 2) };
            string v = value;
            b.Click += (_, _) =>
            {
                Mark(v);
                picked(v);
            };
            buttons.Add((b, v));
            panel.Children.Add(b);
        }
        Mark(options.Any(o => o.value == current) ? current : options[0].value);
        return panel;
    }

    /// <summary>
    /// Строка «подпись — поле — кнопка». Поле растягивается по ширине (подпись переносится), поэтому в широком
    /// окне ничего не обрезается; узкие поля (числа, порт) сохраняют свою ширину.
    /// </summary>
    public static FrameworkElement Row(string title, FrameworkElement field, FrameworkElement? action)
    {
        var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0) };
        row.Children.Add(name);
        Stretch(field);
        field.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(field, 1);
        row.Children.Add(field);
        if (action != null)
        {
            action.Margin = new Thickness(8, 0, 0, 0);
            action.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(action, 2);
            row.Children.Add(action);
        }
        return row;
    }

    /// <summary>Поле ввода шириной во всю строку (кроме коротких — до 100 px, они для чисел).</summary>
    public static void Stretch(FrameworkElement field)
    {
        if (field is TextBox or PasswordBox or ComboBox && (double.IsNaN(field.Width) || field.Width > 100))
        {
            field.Width = double.NaN;
            field.MaxWidth = 640;
            field.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        else
        {
            field.HorizontalAlignment = HorizontalAlignment.Left;
        }
    }

    public static TextBox Box(string text = "") => new() { Text = text, Style = BoxStyle };

    public static PasswordBox Password() => new() { Style = PasswordStyle };

    public static void Open(string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}

/// <summary>
/// Страница из блоков: <see cref="Section"/> начинает новый блок (заголовок и карточка), <see cref="Add"/> кладёт в текущую карточку.
/// Так перенесённый код настроек дока («заголовок, потом элементы») без переделки рисуется карточками, как у Капсулы.
/// </summary>
internal sealed class Blocks
{
    private readonly Panel _target;
    private Panel? _card;

    public Blocks(Panel target) => _target = target;

    public Panel Target => _target;

    public void Section(string title)
    {
        _target.Children.Add(UI.Section(title));
        var body = new StackPanel();
        _target.Children.Add(new Border { Style = UI.CardStyle, Child = body });
        _card = body;
    }

    public void Add(UIElement element) => (_card ?? _target).Children.Add(element);

    /// <summary>Свёрнутый блок «Дополнительно» — для редких и технических параметров. Возвращает его содержимое.</summary>
    public Blocks More(string header = "Дополнительно")
    {
        var inner = new StackPanel();
        _target.Children.Add(new Expander { Style = UI.MoreStyle, Header = header, Content = inner });
        _card = null;
        return new Blocks(inner);
    }
}
