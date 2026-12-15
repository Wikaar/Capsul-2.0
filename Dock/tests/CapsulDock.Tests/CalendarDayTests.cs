using System;
using System.Collections.Generic;
using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

public class CalendarDayTests
{
    // четверг, 10 декабря 2026
    private static readonly DateTime Today = new(2026, 12, 10);

    [Theory]
    [InlineData("что у меня сегодня", "2026-12-10")]
    [InlineData("какие планы на завтра", "2026-12-11")]
    [InlineData("что в календаре на послезавтра", "2026-12-12")]
    [InlineData("что у меня было вчера", "2026-12-09")]
    [InlineData("что у меня было позавчера", "2026-12-08")]
    [InlineData("что записано на 15 декабря", "2026-12-15")]
    [InlineData("что у меня 15-го декабря", "2026-12-15")]
    [InlineData("что у меня пятнадцатого декабря", "2026-12-15")]
    [InlineData("что в календаре на двадцать первое декабря", "2026-12-21")]
    [InlineData("что у меня третьего января", "2027-01-03")]
    [InlineData("что было 3 ноября", "2026-11-03")]
    [InlineData("что записано на 1 мая 2027 года", "2027-05-01")]
    [InlineData("что у меня 24.12", "2026-12-24")]
    [InlineData("что у меня 05.01.2027", "2027-01-05")]
    [InlineData("что у меня 20-го числа", "2026-12-20")]
    [InlineData("что у меня через 3 дня", "2026-12-13")]
    [InlineData("что у меня через неделю", "2026-12-17")]
    [InlineData("что в календаре через две недели", "2026-12-24")]
    [InlineData("что у меня в пятницу", "2026-12-11")]
    [InlineData("что у меня в четверг", "2026-12-10")]
    [InlineData("что у меня в следующий четверг", "2026-12-17")]
    [InlineData("что у меня во вторник", "2026-12-15")]
    [InlineData("что у меня в среду", "2026-12-16")]
    [InlineData("что было в прошлую среду", "2026-12-09")]
    [InlineData("что у меня в воскресенье", "2026-12-13")]
    public void Parse_FindsDay(string text, string expected) =>
        Assert.Equal(DateTime.Parse(expected), CalendarDay.Parse(text, Today));

    [Theory]
    [InlineData("что у меня в календаре")]
    [InlineData("включи музыку")]
    [InlineData("что у меня 31 февраля")]
    public void Parse_NoDay(string text) => Assert.Null(CalendarDay.Parse(text, Today));

    [Theory]
    [InlineData("today", "2026-12-10")]
    [InlineData("tomorrow", "2026-12-11")]
    [InlineData("", "2026-12-10")]
    [InlineData("2027-02-14", "2027-02-14")]
    [InlineData("2027-02-14T09:00", "2027-02-14")]
    [InlineData("в пятницу", "2026-12-11")]
    public void FromArgument(string value, string expected) =>
        Assert.Equal(DateTime.Parse(expected), CalendarDay.FromArgument(value, Today));

    [Theory]
    [InlineData("что у меня в пятницу")]
    [InlineData("что записано на 15 декабря")]
    [InlineData("что у меня сегодня")]
    [InlineData("какие у меня планы на выходные")]
    [InlineData("что у меня в календаре на 3 января")]
    [InlineData("что запланировано на завтра")]
    [InlineData("покажи расписание на понедельник")]
    [InlineData("Капсулка, что у меня через неделю?")]
    public void ReadRequest_Recognized(string text) => Assert.True(CalendarDay.IsReadRequest(text.Replace("Капсулка, ", ""), Today));

    [Theory]
    [InlineData("запиши в календарь встречу на пятницу")]
    [InlineData("открой календарь")]
    [InlineData("что у меня с погодой")]
    [InlineData("что было вчера в новостях")]
    [InlineData("включи музыку")]
    public void ReadRequest_NotForOtherPhrases(string text) => Assert.False(CalendarDay.IsReadRequest(text, Today));

    private static readonly List<CalendarDayItem> Events = new()
    {
        new("Стоматолог", new DateTime(2026, 12, 11, 10, 0, 0), new DateTime(2026, 12, 11, 11, 0, 0), false),
        new("Отпуск", new DateTime(2026, 12, 11), new DateTime(2026, 12, 14), true),
        new("Ужин", new DateTime(2026, 12, 11, 19, 30, 0), new DateTime(2026, 12, 11, 21, 0, 0), false),
        new("Созвон", new DateTime(2026, 12, 10, 9, 0, 0), new DateTime(2026, 12, 10, 9, 30, 0), false),
        new("День рождения", new DateTime(2026, 12, 24), new DateTime(2026, 12, 25), true),
    };

    [Fact]
    public void Describe_ListsDayInOrder() =>
        Assert.Equal("Завтра: Отпуск — весь день; в 10:00 Стоматолог; в 19:30 Ужин.",
            CalendarDay.Describe(new DateTime(2026, 12, 11), Events, Today.AddHours(8)));

    [Fact]
    public void Describe_MultiDayAllDayEvent_CoversMiddleDays() =>
        Assert.Equal("В воскресенье, 13 декабря: Отпуск — весь день.", CalendarDay.Describe(new DateTime(2026, 12, 13), Events, Today.AddHours(8)));

    [Fact]
    public void Describe_AllDayEndIsExclusive() =>
        Assert.Equal("В понедельник, 14 декабря в календаре ничего нет, сэр.",
            CalendarDay.Describe(new DateTime(2026, 12, 14), Events, Today.AddHours(8)));

    [Fact]
    public void Describe_FarDay_UsesDate() =>
        Assert.Equal("24 декабря: День рождения — весь день.", CalendarDay.Describe(new DateTime(2026, 12, 24), Events, Today.AddHours(8)));

    [Fact]
    public void Describe_OtherYear_ShowsYear() =>
        Assert.Equal("1 мая 2027 в календаре ничего нет, сэр.", CalendarDay.Describe(new DateTime(2027, 5, 1), Events, Today.AddHours(8)));

    [Fact]
    public void Describe_Today_SkipsFinished()
    {
        Assert.Equal("Сегодня: в 09:00 Созвон.", CalendarDay.Describe(Today, Events, Today.AddHours(8)));
        Assert.Equal("Сегодня в календаре больше ничего нет, сэр.", CalendarDay.Describe(Today, Events, Today.AddHours(12)));
    }

    [Fact]
    public void Describe_Past_KeepsFinished() =>
        Assert.Equal("Вчера в календаре ничего нет, сэр.", CalendarDay.Describe(Today.AddDays(-1), Events, Today.AddHours(8)));

    [Fact]
    public void Describe_TooMany_SaysHowManyMore()
    {
        var many = new List<CalendarDayItem>();
        for (int i = 0; i < 10; i++)
            many.Add(new($"Дело {i}", Today.AddDays(1).AddHours(8 + i), Today.AddDays(1).AddHours(8 + i).AddMinutes(30), false));
        Assert.EndsWith("И ещё 2.", CalendarDay.Describe(Today.AddDays(1), many, Today.AddHours(8)));
    }
}
