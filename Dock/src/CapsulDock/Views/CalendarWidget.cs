using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Виджет «Календарь»: месяц с точками в дни событий и список событий — ближайших или выбранного дня.
/// События — из WCalendar (свой сервер) или Google (как в WCalendar со входом через Google), источник — в настройках дока.
/// Только просмотр: записывать — в WCalendar или голосом («запиши в календарь …»).
/// </summary>
public sealed class CalendarWidget : LivePanel, IFlexWidget
{
    private const int MaxRows = 6;

    private readonly MonthView _month = new();
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _status;
    private DateTime? _day;
    private int _rows = MaxRows;

    public CalendarWidget()
    {
        Width = 300;
        _month.Width = double.NaN;
        Children.Add(_month);
        Children.Add(_list);
        _status = Text("", 11, sub: true);
        _status.Margin = new Thickness(2, 6, 0, 0);
        _status.TextWrapping = TextWrapping.Wrap;
        Children.Add(_status);

        _month.MonthChanged += m =>
        {
            _day = null;
            CalendarFeed.Ensure(m);
            Refresh();
        };
        _month.DayClicked += d =>
        {
            _day = _day == d ? null : d; // второй клик по тому же дню — снова ближайшие
            Refresh();
        };
    }

    /// <summary>Высоту тянут ручкой — список событий длиннее или короче.</summary>
    public void FitHeight(double height) => _rows = height > 0 ? Math.Clamp((int)((height - 300) / 22), 2, 30) : MaxRows;

    protected override void Subscribe()
    {
        CalendarFeed.Changed += OnFeed;
        CalendarFeed.Ensure(_month.Month);
    }

    protected override void Unsubscribe() => CalendarFeed.Changed -= OnFeed;

    private void OnFeed() => Dispatcher.BeginInvoke(Refresh);

    protected override void Refresh()
    {
        IReadOnlyList<FeedEvent> all = CalendarFeed.Events;
        _month.SetMarks(d => all.FirstOrDefault(e => e.On(d)) is { } ev ? ev.ColorHex ?? "" : null, _day);

        _list.Children.Clear();
        List<FeedEvent> shown;
        string header;
        if (_day is { } day)
        {
            shown = all.Where(e => e.On(day)).ToList();
            header = LivePanel.Capitalize(day.ToString("dddd, d MMMM", Ru));
        }
        else
        {
            DateTime now = DateTime.Now;
            shown = all.Where(e => e.AllDay ? e.End.Date > now.Date || e.Start.Date == now.Date : e.End > now)
                .Where(e => e.Start < now.Date.AddDays(14)).ToList();
            header = "Ближайшие";
        }
        var title = Text(header, 12.5, sub: true, weight: FontWeights.SemiBold);
        title.Margin = new Thickness(2, 0, 0, 4);
        _list.Children.Add(title);
        if (shown.Count == 0)
            _list.Children.Add(Text(_day != null ? "Событий нет" : CalendarFeed.Ready ? "Ближайших событий нет" : "", 12.5, sub: true));
        foreach (FeedEvent e in shown.Take(_rows)) _list.Children.Add(Row(e, _day == null));
        if (shown.Count > _rows) _list.Children.Add(Text($"и ещё {shown.Count - _rows}", 11.5, sub: true));

        _status.Text = CalendarFeed.Error ??
                       (CalendarFeed.LastUpdate == default ? "Загружаю события…" : $"{CalendarFeed.SourceName} · обновлено в {CalendarFeed.LastUpdate:HH:mm}");
    }

    private FrameworkElement Row(FeedEvent e, bool withDate)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), ToolTip = Tip(e) };
        Brush color = (Brush)Application.Current.Resources["AccentBrush"];
        if (!string.IsNullOrEmpty(e.ColorHex))
            try { color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(e.ColorHex)); } catch { /* акцент */ }
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = color, Margin = new Thickness(0, 1, 8, 1) };
        DockPanel.SetDock(bar, Dock.Left);
        row.Children.Add(bar);
        string when = e.AllDay ? "весь день" : e.Start.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (withDate && e.Start.Date != DateTime.Today)
            when = (e.Start.Date == DateTime.Today.AddDays(1) ? "завтра" : e.Start.ToString("d MMM", Ru)) + (e.AllDay ? "" : ", " + when);
        var time = Text(when, 12, sub: true);
        time.Width = 92;
        DockPanel.SetDock(time, Dock.Left);
        row.Children.Add(time);
        var name = Text(e.Title, 12.5);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(name);
        return row;
    }

    private static string Tip(FeedEvent e)
    {
        string D(DateTime t) => t.ToString("d MMM", Ru);
        string when = e.AllDay
            ? (e.End.Date > e.Start.Date.AddDays(1) ? $"{D(e.Start)} – {D(e.End.AddDays(-1))}, весь день" : $"{D(e.Start)}, весь день")
            : $"{D(e.Start)}, {e.Start:HH:mm} – {e.End:HH:mm}";
        return e.Title + "\n" + when + (e.Calendar.Length > 0 ? "\n" + e.Calendar : "") + (string.IsNullOrEmpty(e.Location) ? "" : "\n" + e.Location);
    }
}
