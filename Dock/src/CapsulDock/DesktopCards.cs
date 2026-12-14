using System;
using System.Linq;
using System.Threading.Tasks;
using Capsule.Desktop;
using CapsulDock.Services;

namespace CapsulDock;

public partial class App
{
    private static async Task<LocalCard> ReadDesktopCard(CardKind kind, bool ru)
    {
        string unavailable = ru ? "Нет данных" : "No data";
        if (kind == CardKind.Today)
        {
            string calendar = ru ? "Календарь" : "Calendar";
            if (!CalendarFeed.Ready)
                return new(calendar, [("", ru ? "Подключите календарь" : "Connect your calendar")],
                    (calendar, () => ShowSettings("calendar")));
            var day = DateTime.Today;
            var events = await CalendarFeed.DayAsync(day);
            var rows = events.OrderBy(item => item.Start)
                .Select(item => (item.AllDay ? (ru ? "Весь день" : "All day") : item.Start.ToString("HH:mm"), item.Title)).ToList();
            if (rows.Count == 0) rows.Add(("", ru ? "Нет событий" : "No events"));
            return new($"{calendar}  ·  {day:dd.MM}", rows,
                (ru ? "Настройки календаря" : "Calendar settings", () => ShowSettings("calendar")));
        }
        if (kind == CardKind.Weather)
        {
            var forecast = Weather?.Current;
            if (forecast == null) return new(ru ? "Погода" : "Weather", [("", unavailable)]);
            return new($"{forecast.City}  ·  {forecast.TempText}  ·  {forecast.Updated:HH:mm}",
                [(ru ? "Ощущается" : "Feels like", $"{forecast.Feels:0} °C"),
                 (ru ? "Влажность" : "Humidity", $"{forecast.Humidity:0}%")]);
        }
        var media = Media?.Current;
        string music = ru ? "Музыка" : "Music";
        if (media == null) return new(music, [("", unavailable)]);
        return new(music, [(media.Artist, media.Title)],
            (ru ? "Назад" : "Previous", () => Media?.Previous()),
            (ru ? "Пуск / пауза" : "Play / pause", () => Media?.PlayPause()),
            (ru ? "Далее" : "Next", () => Media?.Next()));
    }
}
