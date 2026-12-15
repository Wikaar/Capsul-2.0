using System.Collections.Generic;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class LayoutRulesTests
{
    private static readonly List<WindowLayout> Layouts = new()
    {
        new WindowLayout { Name = "Работа", Phrases = "за работу, рабочий режим" },
        new WindowLayout { Name = "Игры" },
        new WindowLayout { Name = "Кино вечером" },
    };

    [Theory]
    [InlineData("работа", "Работа")]
    [InlineData("для работы", "Работа")]
    [InlineData("Рабочий режим", "Работа")]
    [InlineData("за работу!", "Работа")]
    [InlineData("для игр", "Игры")]
    [InlineData("игры", "Игры")]
    [InlineData("кино вечером", "Кино вечером")]
    [InlineData("для кино вечером", "Кино вечером")]
    public void Finds_layout(string spoken, string expected) =>
        Assert.Equal(expected, LayoutRules.Find(Layouts, spoken)?.Name);

    [Theory]
    [InlineData("музыки")]
    [InlineData("кино")]
    [InlineData("")]
    [InlineData("работа с почтой и календарём сегодня")]
    public void Ignores_unknown(string spoken) => Assert.Null(LayoutRules.Find(Layouts, spoken));

    [Fact]
    public void Place_halves_and_thirds()
    {
        Assert.Equal((0, 0, 960, 1040), LayoutRules.Place("left", default, 0, 0, 1920, 1040));
        Assert.Equal((960, 0, 960, 1040), LayoutRules.Place("right", default, 0, 0, 1920, 1040));
        Assert.Equal((2560, 0, 640, 1400), LayoutRules.Place("center-third", default, 1920, 0, 1920, 1400));
        Assert.Equal((0, 0, 1920, 1040), LayoutRules.Place("full", default, 0, 0, 1920, 1040));
        Assert.Equal((480, 260, 960, 520), LayoutRules.Place("custom", new Frac(0.25, 0.25, 0.5, 0.5), 0, 0, 1920, 1040));
    }

    [Fact]
    public void Detect_recognises_areas()
    {
        Assert.Equal("left", LayoutRules.Detect(0, 0, 955, 1040, 0, 0, 1920, 1040).Area);
        Assert.Equal("right-third", LayoutRules.Detect(3200, 0, 640, 1040, 1920, 0, 1920, 1040).Area);
        Assert.Equal("full", LayoutRules.Detect(0, 0, 1920, 1040, 0, 0, 1920, 1040).Area);
        var (area, f) = LayoutRules.Detect(200, 100, 800, 600, 0, 0, 2000, 1000);
        Assert.Equal("custom", area);
        Assert.Equal(new Frac(0.1, 0.1, 0.4, 0.6), f);
    }

    [Fact]
    public void Clamp_keeps_inside()
    {
        Frac f = LayoutRules.Clamp(new Frac(0.9, -1, 2, double.NaN));
        Assert.Equal(0.9, f.X);
        Assert.Equal(0, f.Y);
        Assert.Equal(0.1, f.W, 6);
        Assert.Equal(1, f.H);
    }

    [Fact]
    public void New_name_skips_taken()
    {
        var list = new List<WindowLayout> { new() { Name = "Раскладка 1" } };
        Assert.Equal("Раскладка 2", LayoutRules.NewName(list));
    }

    [Fact]
    public void Phrases_split()
    {
        Assert.Equal(new[] { "за работу", "рабочий режим" }, LayoutRules.PhrasesOf(Layouts[0]));
    }
}
