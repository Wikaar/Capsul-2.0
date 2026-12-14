using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class QuickCalcTests
{
    [Theory]
    [InlineData("2+2*3", 8)]
    [InlineData("(2+2)*3", 12)]
    [InlineData("2^10", 1024)]
    [InlineData("2^3^2", 512)]
    [InlineData("-3+5", 2)]
    [InlineData("10/4", 2.5)]
    [InlineData("1,5*2", 3)]
    [InlineData("200*10%", 20)]
    [InlineData("15% от 200", 30)]
    [InlineData("15 % von 200", 30)]
    [InlineData("sqrt(16)+1", 5)]
    [InlineData("2(3+4)", 14)]
    [InlineData("6 × 7", 42)]
    [InlineData("= 1 + 1", 2)]
    public void Evaluate(string expr, double expected) => Assert.Equal(expected, QuickCalc.Evaluate(expr)!.Value, 6);

    [Theory]
    [InlineData("2026")]
    [InlineData("телеграм")]
    [InlineData("hello world")]
    [InlineData("2+")]
    [InlineData("(1+2")]
    public void Evaluate_NotExpression(string text) => Assert.Null(QuickCalc.Evaluate(text));

    [Fact]
    public void Answer_FormatsRussian() => Assert.Equal("= 12 345,5", QuickCalc.Answer("12345 + 0,5")!.Replace(' ', ' ').Replace(' ', ' '));

    [Theory]
    [InlineData("5 км в милях", "5 км = 3,1069 мили")]
    [InlineData("10 kg in lb", "10 кг = 22,0462 фунт.")]
    [InlineData("100 f to c", "100 °F = 37,7778 °C")]
    [InlineData("0 градусов цельсия в фаренгейтах", "0 °C = 32 °F")]
    [InlineData("3 Meilen nach km", "3 мили = 4,828 км")]
    [InlineData("2 часа в минутах", "2 ч = 120 мин")]
    [InlineData("1 гб в мб", "1 ГБ = 1 024 МБ")]
    [InlineData("90 км/ч в м/с", "90 км/ч = 25 м/с")]
    [InlineData("12 дюймов в см", "12 дюйм. = 30,48 см")]
    public void Convert(string query, string expected) =>
        Assert.Equal(expected, QuickCalc.Convert(query)!.Replace(' ', ' ').Replace(' ', ' '));

    [Theory]
    [InlineData("5 км в кг")]          // разные величины
    [InlineData("5 яблок в грушах")]
    [InlineData("открой браузер в окне")]
    public void Convert_None(string query) => Assert.Null(QuickCalc.Convert(query));
}

public class QuickSearchTests
{
    [Theory]
    [InlineData("ntktuhfv", "телеграм")]
    [InlineData("руддщ", "hello")]
    [InlineData("tele gram", null)] // смешанное с пробелом — тоже en, но и так en
    public void SwapLayout(string typed, string? expected)
    {
        if (expected == null) Assert.Equal("еуду пкфь", QuickSearch.SwapLayout(typed));
        else Assert.Equal(expected, QuickSearch.SwapLayout(typed));
    }

    [Fact]
    public void SwapLayout_Mixed_Null() => Assert.Null(QuickSearch.SwapLayout("telegram и хром"));

    [Theory]
    [InlineData("телеграм", "Telegram")]
    [InlineData("tele", "Telegram Desktop")]
    [InlineData("стим", "Steam")]
    [InlineData("vis stu", "Visual Studio Code")]
    [InlineData("vsc", "Visual Studio Code")]
    [InlineData("rechner", "Rechner")]
    public void Score_Matches(string query, string name) => Assert.True(QuickSearch.Score(query, name) > 0, $"{query} → {name}");

    [Theory]
    [InlineData("xyz", "Telegram")]
    [InlineData("te", "Steam")] // короткое вхождение не в начале — нет
    public void Score_NoMatch(string query, string name) => Assert.Equal(0, QuickSearch.Score(query, name));

    [Fact]
    public void Score_PrefixBeatsContains() =>
        Assert.True(QuickSearch.Score("note", "Notepad++") > QuickSearch.Score("note", "OneNote"));

    [Theory]
    [InlineData("какая погода завтра", true)]
    [InlineData("сколько весит слон?", true)]
    [InlineData("wie spät ist es", true)]
    [InlineData("how far is the moon", true)]
    [InlineData("телеграм", false)]
    [InlineData("как", false)]
    public void IsQuestion(string text, bool question) => Assert.Equal(question, QuickSearch.IsQuestion(text));
}
