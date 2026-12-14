using System;
using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

public class CalendarWriteTests
{
    [Fact]
    public void Parse_TimeWithoutDuration_LastsOneHour()
    {
        CalendarDraft? d = CalendarWrite.Parse("стоматолог", "2026-12-05T10:00", null, null);
        Assert.NotNull(d);
        Assert.Equal(new DateTime(2026, 12, 5, 10, 0, 0), d!.Start);
        Assert.Equal(new DateTime(2026, 12, 5, 11, 0, 0), d.End);
        Assert.False(d.AllDay);
        Assert.Equal("стоматолог", d.Title);
    }

    [Fact]
    public void Parse_DateOnly_IsAllDay()
    {
        CalendarDraft? d = CalendarWrite.Parse("Отпуск", "2026-12-05", null, null);
        Assert.NotNull(d);
        Assert.True(d!.AllDay);
        Assert.Equal(new DateTime(2026, 12, 5), d.Start);
        Assert.Equal(new DateTime(2026, 12, 6), d.End);
    }

    [Fact]
    public void Parse_OffsetAndDuration_ConvertsToLocalTime()
    {
        CalendarDraft? d = CalendarWrite.Parse("x", "2026-12-05T10:00:00+01:00", null, 30);
        Assert.NotNull(d);
        DateTime expected = DateTimeOffset.Parse("2026-12-05T10:00:00+01:00").LocalDateTime;
        Assert.Equal(expected, d!.Start);
        Assert.Equal(expected.AddMinutes(30), d.End);
    }

    [Fact]
    public void Parse_EndBeforeStart_FallsBackToOneHour()
    {
        CalendarDraft? d = CalendarWrite.Parse("x", "2026-12-05T10:00", "2026-12-05T09:00", null);
        Assert.NotNull(d);
        Assert.Equal(d!.Start.AddMinutes(60), d.End);
    }

    [Fact]
    public void Parse_ZeroDuration_FallsBackToOneHour()
    {
        CalendarDraft? d = CalendarWrite.Parse("x", "2026-12-05T10:00", null, 0);
        Assert.Equal(d!.Start.AddMinutes(60), d.End);
    }

    [Theory]
    [InlineData("", "2026-12-05")]
    [InlineData("  ", "2026-12-05")]
    [InlineData("x", "завтра")]
    [InlineData("x", null)]
    public void Parse_BadInput_ReturnsNull(string? title, string? start)
    {
        Assert.Null(CalendarWrite.Parse(title, start, null, null));
    }

    [Fact]
    public void MatchCalendar_ReadOnlyCalendar_IsNotChosen()
    {
        var cals = new[] { ("a", "FAM.ZA", "reader"), ("b", "Работа", "owner") };
        Assert.Null(CalendarWrite.MatchCalendar(cals, "fam.za"));
    }

    [Fact]
    public void MatchCalendar_WritableByNameIgnoringCaseAndSpaces()
    {
        var cals = new[] { ("b", "Работа", "owner"), ("a", " FAM.ZA ", "writer") };
        Assert.Equal("a", CalendarWrite.MatchCalendar(cals, "fam.za"));
    }

    [Fact]
    public void Confirmation_TimedTomorrow()
    {
        var d = new CalendarDraft("стоматолог", new DateTime(2026, 12, 5, 10, 0, 0), new DateTime(2026, 12, 5, 11, 0, 0), false);
        Assert.Equal("Записал в FAM.ZA: стоматолог, завтра в 10:00",
            CalendarWrite.Confirmation("FAM.ZA", d, new DateTime(2026, 12, 4)));
    }

    [Fact]
    public void Confirmation_AllDayLaterDate()
    {
        var d = new CalendarDraft("Отпуск", new DateTime(2026, 12, 7), new DateTime(2026, 12, 8), true);
        Assert.Equal("Записал в FAM.ZA: Отпуск, 7 декабря, на весь день",
            CalendarWrite.Confirmation("FAM.ZA", d, new DateTime(2026, 12, 4)));
    }

    [Fact]
    public void Confirmation_Today()
    {
        var d = new CalendarDraft("Звонок", new DateTime(2026, 12, 4, 18, 30, 0), new DateTime(2026, 12, 4, 19, 30, 0), false);
        Assert.Equal("Записал в FAM.ZA: Звонок, сегодня в 18:30",
            CalendarWrite.Confirmation("FAM.ZA", d, new DateTime(2026, 12, 4)));
    }

    [Theory]
    [InlineData("openid https://www.googleapis.com/auth/calendar.readonly", false)]
    [InlineData("openid https://www.googleapis.com/auth/calendar https://www.googleapis.com/auth/tasks", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void HasWriteScope(string? scopes, bool expected)
    {
        Assert.Equal(expected, CalendarWrite.HasWriteScope(scopes));
    }
}

public class CalendarPhrasesTests
{
    [Theory]
    [InlineData("запиши в календарь на завтра в десять стоматолог")]
    [InlineData("добавь в календарь встречу в пятницу")]
    [InlineData("внеси в календарь день рождения мамы 12 марта")]
    [InlineData("запиши в календарь fam.za ужин")]
    public void WriteRequest_Recognized(string t) => Assert.True(CalendarWrite.IsWriteRequest(t));

    [Theory]
    [InlineData("что у меня сегодня в календаре")]
    [InlineData("какие планы на завтра")]
    [InlineData("открой календарь")]
    [InlineData("запиши в задачи купить хлеб")]
    public void WriteRequest_NotForReading(string t) => Assert.False(CalendarWrite.IsWriteRequest(t));

    [Theory]
    [InlineData("отмени последнюю запись")]
    [InlineData("отмени запись")]
    [InlineData("удали последнюю запись")]
    [InlineData("убери последнюю запись из календаря")]
    public void Undo_Recognized(string t) => Assert.True(CalendarWrite.IsUndo(t));

    [Theory]
    [InlineData("отмени выключение")]
    [InlineData("удали задачу купить хлеб")]
    public void Undo_NotForOtherCommands(string t) => Assert.False(CalendarWrite.IsUndo(t));
}

public class CalendarPhrasesReviewTests
{
    [Theory]
    [InlineData("отмени запись, капс")]
    [InlineData("отмени последнюю запись из календаря")]
    public void Undo_WithCommaOrCalendar(string t) => Assert.True(CalendarWrite.IsUndo(t));

    [Theory]
    [InlineData("удали запись экрана")]
    [InlineData("отмени запись звука")]
    public void Undo_NotForRecordings(string t) => Assert.False(CalendarWrite.IsUndo(t));

    [Fact]
    public void WriteRequest_WithComma() => Assert.True(CalendarWrite.IsWriteRequest("запиши, пожалуйста, в календарь ужин"));
}
