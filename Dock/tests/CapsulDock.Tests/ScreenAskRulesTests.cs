using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class ScreenAskRulesTests
{
    [Theory]
    [InlineData("что у меня на экране", false, false)]
    [InlineData("что у меня на экране", true, true)]
    [InlineData("посмотри на весь экран", false, true)]
    [InlineData("что в этом окне", true, false)]
    [InlineData("что на втором мониторе", false, true)]
    public void Scope(string phrase, bool setting, bool whole) =>
        Assert.Equal(whole, ScreenAskRules.WholeMonitor(phrase, setting));

    [Theory]
    [InlineData("", ScreenAskRules.DefaultQuestion)]
    [InlineData("и скажи где ошибка", "Скажи где ошибка?")]
    [InlineData(", переведи текст.", "Переведи текст.")]
    [InlineData("ок", ScreenAskRules.DefaultQuestion)]
    public void Question(string rest, string expected) => Assert.Equal(expected, ScreenAskRules.Question(rest));

    [Fact]
    public void Fit_keeps_ratio()
    {
        Assert.Equal((1600, 900), ScreenAskRules.Fit(3840, 2160, 1600));
        Assert.Equal((800, 600), ScreenAskRules.Fit(800, 600, 1600));
        Assert.Equal((900, 1600), ScreenAskRules.Fit(1080, 1920, 1600));
        Assert.Equal((0, 0), ScreenAskRules.Fit(0, 10, 1600));
    }

    [Fact]
    public void Sentences_split_stream()
    {
        var s = new ScreenAskRules.Sentences();
        Assert.Empty(s.Push("На экране открыт брау"));
        Assert.Equal(new[] { "На экране открыт браузер." }, s.Push("зер. В нём ст"));
        Assert.Empty(s.Push("атья про Python"));
        Assert.Equal("В нём статья про Python", s.Flush());
    }
}
