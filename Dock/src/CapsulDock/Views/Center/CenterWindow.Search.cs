using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace CapsulDock.Views;

/// <summary>
/// Поиск по настройкам: по названиям разделов, заголовкам блоков, галочкам, кнопкам, подписям полей и пояснениям.
/// Найденное — списком под строкой поиска; выбор открывает раздел, раскрывает «Дополнительно» и подсвечивает блок.
/// </summary>
public sealed partial class CenterWindow
{
    /// <summary>Найденный параметр: раздел, блок, подпись и сам элемент.</summary>
    private sealed record Hit(string Page, string Block, string Label, FrameworkElement? Element, int Rank);

    private List<Hit> _hits = new();

    private static string Norm(string s) => s.ToLowerInvariant().Replace('ё', 'е');

    private void RunSearch()
    {
        string q = Norm(_search.Text.Trim());
        _resultsList.Children.Clear();
        if (q.Length < 2)
        {
            _results.IsOpen = false;
            return;
        }
        _hits = Find(q);
        if (_hits.Count == 0)
        {
            _resultsList.Children.Add(new TextBlock { Text = "Ничего не найдено", Style = UI.HintStyle, Margin = new Thickness(8, 6, 8, 6) });
        }
        foreach (Hit hit in _hits.Take(40))
        {
            string section = Sections.First(s => s.Key == hit.Page).Title;
            string where = hit.Block.Length > 0 && !hit.Block.Equals(hit.Label, StringComparison.OrdinalIgnoreCase)
                ? $"{section} › {Capitalize(hit.Block)}" : section;
            var content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = hit.Label, TextWrapping = TextWrapping.Wrap, Foreground = UI.TextBrush, FontSize = 13 },
                    new TextBlock { Text = where, TextWrapping = TextWrapping.Wrap, Foreground = UI.SubBrush, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) },
                },
            };
            var item = new Button
            {
                Content = content,
                Style = UI.ButtonStyle,
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 2),
            };
            // у шаблона кнопки содержимое по центру — кладём список в левый край сами
            content.HorizontalAlignment = HorizontalAlignment.Left;
            Hit target = hit;
            item.Click += (_, _) => Go(target);
            item.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    _results.IsOpen = false;
                    _search.Focus();
                    e.Handled = true;
                }
            };
            _resultsList.Children.Add(item);
        }
        _results.IsOpen = true;
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_search.Text.Length > 0) _search.Text = "";
            else _results.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _hits.Count > 0)
        {
            Go(_hits[0]);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _results.IsOpen && _resultsList.Children.OfType<Button>().FirstOrDefault() is { } first)
        {
            first.Focus();
            e.Handled = true;
        }
    }

    private void Go(Hit hit)
    {
        _results.IsOpen = false;
        Navigate(hit.Page, null);
        if (hit.Element != null) Reveal(hit.Element);
    }

    private static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..].ToLowerInvariant();

    /// <summary>Все совпадения: сначала названия разделов и блоков, потом параметры, потом пояснения.</summary>
    private List<Hit> Find(string q)
    {
        var hits = new List<Hit>();
        foreach (Section s in Sections)
        {
            if (Norm(s.Title).Contains(q) || Norm(s.Subtitle).Contains(q)) hits.Add(new Hit(s.Key, "", s.Title, null, 0));
            if (_capsul.Page(s.Key) is not { } page) continue;
            string block = "";
            var seenHints = new HashSet<string>();
            // сама страница скрыта (открыт другой раздел) — обходим её детей
            foreach (UIElement child in page.Children) Walk(child, s.Key, q, ref block, hits, seenHints);
        }
        return hits.OrderBy(h => h.Rank).ToList();
    }

    private void Walk(DependencyObject node, string page, string q, ref string block, List<Hit> hits, HashSet<string> seenHints)
    {
        // скрытое (неактуальные поля, выпадающие списки голосов) не ищем
        if (node is Popup || node is UIElement { Visibility: Visibility.Collapsed }) return;

        switch (node)
        {
            case TextBlock tb when tb.Style == UI.GroupStyle:
                block = tb.Text;
                if (Norm(tb.Text).Contains(q)) hits.Add(new Hit(page, block, Capitalize(tb.Text), tb, 1));
                return;
            case ToggleButton toggle when toggle.Style != null && toggle is CheckBox or RadioButton:
            {
                string text = Label(toggle.Content);
                string all = Norm(string.Join(" ", AllText(toggle)));
                if (text.Length > 0 && all.Contains(q)) hits.Add(new Hit(page, block, text, toggle, 2));
                return;
            }
            case Button button when button.Content is string bt:
                if (Norm(bt).Contains(q)) hits.Add(new Hit(page, block, bt, button, 3));
                return;
            case TextBlock tb:
                if (tb.Text.Length > 0 && Norm(tb.Text).Contains(q))
                {
                    bool hint = tb.Style == UI.HintStyle || tb.Text.Length > 60;
                    if (!hint) hits.Add(new Hit(page, block, tb.Text, tb, 2));
                    else if (seenHints.Add(block)) hits.Add(new Hit(page, block, Snippet(tb.Text, q), tb, 4));
                }
                return;
        }
        foreach (object child in LogicalTreeHelper.GetChildren(node))
            if (child is DependencyObject d)
                Walk(d, page, q, ref block, hits, seenHints);
    }

    /// <summary>Подпись галочки: строка, TextBlock или первая строка в StackPanel.</summary>
    private static string Label(object? content) => content switch
    {
        string s => s,
        TextBlock tb => tb.Text,
        Panel p => p.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "",
        _ => "",
    };

    private static IEnumerable<string> AllText(DependencyObject node)
    {
        if (node is TextBlock tb) yield return tb.Text;
        if (node is ContentControl { Content: string s }) yield return s;
        foreach (object child in LogicalTreeHelper.GetChildren(node))
            if (child is DependencyObject d)
                foreach (string t in AllText(d))
                    yield return t;
    }

    /// <summary>Кусок пояснения вокруг найденного слова.</summary>
    private static string Snippet(string text, string q)
    {
        int i = Norm(text).IndexOf(q, StringComparison.Ordinal);
        if (i < 0 || text.Length <= 90) return text.Length <= 90 ? text : text[..90] + "…";
        int start = Math.Max(0, i - 30);
        int len = Math.Min(text.Length - start, 90);
        return (start > 0 ? "…" : "") + text.Substring(start, len) + (start + len < text.Length ? "…" : "");
    }

    /// <summary>Заголовок блока на странице (для перехода «Центр → раздел → блок»).</summary>
    private FrameworkElement? FindHeader(string page, string header)
    {
        if (_capsul.Page(page) is not { } root) return null;
        string want = Norm(header);
        return Descendants(root).OfType<TextBlock>().FirstOrDefault(t => t.Style == UI.GroupStyle && Norm(t.Text) == want);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(node))
        {
            if (child is not DependencyObject d) continue;
            yield return d;
            foreach (DependencyObject x in Descendants(d)) yield return x;
        }
    }
}
