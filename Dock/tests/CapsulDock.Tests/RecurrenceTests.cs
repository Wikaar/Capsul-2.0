using System;
using System.Linq;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class RecurrenceTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    [Fact]
    public void Weekly_ByDay()
    {
        var rule = Recurrence.Parse("FREQ=WEEKLY;BYDAY=MO,WE")!;
        // начало — понедельник 7 декабря 2026, 09:00 UTC
        var starts = Recurrence.Timed(rule, new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc), Utc,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc), TimeSpan.FromHours(1))
            .Select(x => x.startUtc.Day).ToArray();
        Assert.Equal(new[] { 7, 9, 14, 16 }, starts);
    }

    [Fact]
    public void Count_And_Key()
    {
        var rule = Recurrence.Parse("RRULE:FREQ=DAILY;COUNT=3")!;
        var list = Recurrence.Timed(rule, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), Utc,
            new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), TimeSpan.FromMinutes(30)).ToList();
        Assert.Equal(3, list.Count);
        Assert.Equal("2026-12-02T08:00:00.000Z", list[1].key);
    }

    [Fact]
    public void Monthly_SkipsShortMonths()
    {
        var rule = Recurrence.Parse("FREQ=MONTHLY")!;
        var days = Recurrence.AllDay(rule, new DateOnly(2027, 1, 31), 1, new DateOnly(2027, 1, 1), new DateOnly(2027, 6, 1))
            .Select(x => x.start.Month).ToArray();
        Assert.Equal(new[] { 1, 3, 5 }, days);
    }

    [Fact]
    public void Until_Date()
    {
        var rule = Recurrence.Parse("FREQ=DAILY;UNTIL=20261203")!;
        var n = Recurrence.AllDay(rule, new DateOnly(2026, 12, 1), 1, new DateOnly(2026, 11, 1), new DateOnly(2027, 1, 1)).Count();
        Assert.Equal(3, n);
    }

    [Theory]
    [InlineData("FREQ=HOURLY")]
    [InlineData("FREQ=MONTHLY;BYDAY=MO")]
    [InlineData("")]
    public void Unsupported(string rule) => Assert.Null(Recurrence.Parse(rule));
}
