using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CapsulDock.Controls;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Виджеты на Капс-экране: те же панели, что у виджетов рабочего стола, но без плашек — текст прямо на небе,
/// с мягкой тёмной подсветкой для читаемости. Под мышью у незакреплённого виджета проступает еле заметная
/// стеклянная подложка — видно, за что тянуть. Перетаскиваются мышью (не за кнопки и ползунки), положение —
/// в долях экрана; ПКМ по виджету — «Закрепить / Убрать», ПКМ по пустому месту — «Добавить виджет ▸».
/// </summary>
public sealed class CapsWidgetHost
{
    private readonly Canvas _layer;
    private readonly CapsScreenConfig _cfg;
    private readonly Dictionary<CapsWidgetPlacement, Border> _cards = new();
    // перетаскивание
    private Border? _drag;
    private Point _dragStart;
    private double _dragLeft, _dragTop;
    private bool _moved;

    public CapsWidgetHost(Canvas layer, CapsScreenConfig cfg)
    {
        _layer = layer;
        _cfg = cfg;
        _layer.SizeChanged += (_, _) => PositionAll();
    }

    // подложка под мышью и подсветка текста на небе
    private static readonly Brush HoverBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush HoverBorderBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)));

    private static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }

    /// <summary>Тёмный ореол вокруг текста — читается и на ярком горизонте планеты, и без плашки.</summary>
    private static System.Windows.Media.Effects.Effect SkyGlow() => new System.Windows.Media.Effects.DropShadowEffect
    {
        BlurRadius = 10,
        ShadowDepth = 0,
        Color = Color.FromRgb(0x00, 0x06, 0x18),
        Opacity = 0.9,
    };

    /// <summary>Пересоздать все карточки по настройкам.</summary>
    public void Rebuild()
    {
        // в уже сохранённую раскладку один раз добавляются новые виджеты (сводка Claude)
        if (CapsLayout.Migrate(_cfg)) App.Config.Save();
        _layer.Children.Clear();
        _cards.Clear();
        foreach (CapsWidgetPlacement p in _cfg.Widgets.ToList()) AddCard(p);
    }

    /// <summary>Меню пустого места: «Добавить виджет ▸» (уже стоящие виды — неактивны).</summary>
    public ContextMenu BuildAddMenu()
    {
        var menu = new ContextMenu();
        var add = new MenuItem { Header = "Добавить виджет" };
        menu.Items.Add(add);
        menu.Opened += (_, _) =>
        {
            add.Items.Clear();
            foreach ((string kind, string title) in WidgetFactory.Kinds)
            {
                var item = new MenuItem { Header = title, IsEnabled = _cfg.Widgets.All(w => w.Kind != kind) };
                item.Click += (_, _) => Add(kind);
                add.Items.Add(item);
            }
        };
        return menu;
    }

    private void Add(string kind)
    {
        if (!CapsLayout.TryAdd(_cfg.Widgets, kind, out CapsWidgetPlacement placed)) return;
        App.Config.Save();
        AddCard(placed);
    }

    private void Remove(CapsWidgetPlacement p)
    {
        if (!CapsLayout.Remove(_cfg.Widgets, p.Kind)) return;
        App.Config.Save();
        if (_cards.Remove(p, out Border? card)) _layer.Children.Remove(card);
    }

    private void AddCard(CapsWidgetPlacement p)
    {
        UIElement content;
        try
        {
            content = WidgetFactory.BuildCaps(p.Kind);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return;
        }
        content.Effect = SkyGlow();
        // ручки размера (правый край, низ, угол) — у незакреплённого виджета под мышью
        FrameworkElement sized = WidgetSizer.Wrap((FrameworkElement)content, p, () => p.Locked, () => App.Config.Save(), 16);
        var card = new Border
        {
            Padding = new Thickness(18),
            CornerRadius = new CornerRadius(20),
            // прозрачный, а не пустой фон: карточку можно тянуть и за промежутки между строками
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Child = sized,
            Tag = p,
        };
        Hook(card, p);
    }

    /// <summary>Мышь, меню и перетаскивание.</summary>
    private void Hook(Border card, CapsWidgetPlacement p)
    {
        card.MouseEnter += (_, _) => Highlight(card, p, true);
        card.MouseLeave += (_, _) => { if (!ReferenceEquals(_drag, card)) Highlight(card, p, false); };
        card.ContextMenu = CardMenu(p);
        // кнопки и ползунки сами помечают нажатие обработанным — сюда доходят только нажатия по «телу» карточки
        card.MouseLeftButtonDown += (_, e) => StartDrag(card, p, e);
        card.MouseMove += (_, e) => DoDrag(card, e);
        card.MouseLeftButtonUp += (_, e) => EndDrag(card, p, e);
        card.LostMouseCapture += (_, _) => { if (ReferenceEquals(_drag, card)) EndDrag(card, p, null); };
        // размер известен только после разметки — тогда и прижимаем к краям
        card.SizeChanged += (_, _) => Position(card, p);
        _cards[p] = card;
        _layer.Children.Add(card);
        Position(card, p);
    }

    private ContextMenu CardMenu(CapsWidgetPlacement p)
    {
        var menu = new ContextMenu();
        var lockItem = new MenuItem();
        lockItem.Click += (_, _) =>
        {
            p.Locked = !p.Locked;
            App.Config.Save();
        };
        menu.Opened += (_, _) => lockItem.Header = p.Locked ? "Открепить" : "Закрепить";
        if (p.Kind == "claude")
        {
            menu.Items.Add(DockWindow.Item("Подробнее…", () => ShowClaudeDetails(p)));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(lockItem);
        menu.Items.Add(DockWindow.Item("Обычный размер", () =>
        {
            if (_cards.TryGetValue(p, out Border? c) && c.Child is FrameworkElement f) WidgetSizer.Reset(f, p);
            App.Config.Save();
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(DockWindow.Item("Убрать", () => Remove(p)));
        return menu;
    }

    /// <summary>Подложка под мышью — только у незакреплённых: закреплённый виджет остаётся чистым текстом на небе.</summary>
    private void Highlight(Border card, CapsWidgetPlacement p, bool on)
    {
        bool show = on && !p.Locked;
        card.Background = show ? HoverBrush : Brushes.Transparent;
        card.BorderBrush = show ? HoverBorderBrush : Brushes.Transparent;
    }

    /// <summary>Полная панель расхода Claude (токены, лимиты, сверка) — окошком рядом со сводкой.</summary>
    private void ShowClaudeDetails(CapsWidgetPlacement p)
    {
        if (!_cards.TryGetValue(p, out Border? card)) return;
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            AllowsTransparency = true,
            StaysOpen = false,
            PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade,
            PlacementTarget = card,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
            Child = new Border
            {
                Background = (Brush)Application.Current.Resources["PopupBrush"],
                BorderBrush = (Brush)Application.Current.Resources["GlassBorderBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16),
                Margin = new Thickness(14),
                Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"],
                Child = new ClaudeUsagePanel(),
            }.WithFont(),
        };
        popup.IsOpen = true;
    }

    private void PositionAll()
    {
        foreach (var (p, card) in _cards) Position(card, p);
    }

    /// <summary>Доли экрана → DIP холста; виджет целиком в пределах экрана (смена разрешения, другой монитор).</summary>
    private void Position(Border card, CapsWidgetPlacement p)
    {
        if (ReferenceEquals(_drag, card)) return;
        double w = _layer.ActualWidth, h = _layer.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var (x, y) = CapsLayout.Clamp(p.X, p.Y, card.ActualWidth / w, card.ActualHeight / h);
        Canvas.SetLeft(card, x * w);
        Canvas.SetTop(card, y * h);
    }

    private void StartDrag(Border card, CapsWidgetPlacement p, MouseButtonEventArgs e)
    {
        if (p.Locked || e.ButtonState != MouseButtonState.Pressed) return;
        _drag = card;
        _moved = false;
        _dragStart = e.GetPosition(_layer);
        _dragLeft = Canvas.GetLeft(card);
        _dragTop = Canvas.GetTop(card);
        if (double.IsNaN(_dragLeft)) _dragLeft = 0;
        if (double.IsNaN(_dragTop)) _dragTop = 0;
        card.CaptureMouse();
        e.Handled = true;
    }

    private void DoDrag(Border card, MouseEventArgs e)
    {
        if (!ReferenceEquals(_drag, card) || e.LeftButton != MouseButtonState.Pressed) return;
        Point now = e.GetPosition(_layer);
        Vector d = now - _dragStart;
        if (!_moved && Math.Abs(d.X) < 3 && Math.Abs(d.Y) < 3) return;
        _moved = true;
        double maxX = Math.Max(0, _layer.ActualWidth - card.ActualWidth);
        double maxY = Math.Max(0, _layer.ActualHeight - card.ActualHeight);
        Canvas.SetLeft(card, Math.Clamp(_dragLeft + d.X, 0, maxX));
        Canvas.SetTop(card, Math.Clamp(_dragTop + d.Y, 0, maxY));
    }

    private void EndDrag(Border card, CapsWidgetPlacement p, MouseButtonEventArgs? e)
    {
        if (!ReferenceEquals(_drag, card)) return;
        _drag = null;
        if (card.IsMouseCaptured) card.ReleaseMouseCapture();
        Highlight(card, p, card.IsMouseOver);
        if (e != null) e.Handled = true;
        if (!_moved) return;
        double w = _layer.ActualWidth, h = _layer.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var (x, y) = CapsLayout.Clamp(Canvas.GetLeft(card) / w, Canvas.GetTop(card) / h, card.ActualWidth / w, card.ActualHeight / h);
        p.X = Math.Round(x, 4);
        p.Y = Math.Round(y, 4);
        App.Config.Save();
        Position(card, p);
    }
}
