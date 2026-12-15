using System.Collections.Generic;
using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

public class CommandMatcherTests
{
    [Theory]
    [InlineData("открой почту", "Открой почту!", "")]
    [InlineData("найди на озоне *", "найди на озоне зимние шины", "зимние шины")]
    [InlineData("найди на озоне *", "найди на озоне", "")]
    public void Matches(string phrase, string spoken, string rest) => Assert.Equal(rest, CommandMatcher.Match(phrase, spoken));

    [Theory]
    [InlineData("открой почту", "открой почту гмейл")]
    [InlineData("найди на озоне *", "найди на авито шины")]
    [InlineData("*", "что угодно")]
    public void NoMatch(string phrase, string spoken) => Assert.Null(CommandMatcher.Match(phrase, spoken));

    [Fact]
    public void ExactBeatsWildcard_AndDisabledSkipped()
    {
        var wild = new UserCommand { Name = "wild", Phrases = new List<string> { "включи *" } };
        var exact = new UserCommand { Name = "exact", Phrases = new List<string> { "включи свет" } };
        var off = new UserCommand { Name = "off", Enabled = false, Phrases = new List<string> { "включи свет" } };
        var found = CommandMatcher.Find(new[] { off, wild, exact }, "включи свет");
        Assert.NotNull(found);
        Assert.Equal("exact", found!.Value.cmd.Name);
        Assert.Equal("музыку", CommandMatcher.Find(new[] { wild }, "включи музыку")!.Value.rest);
    }

    [Fact]
    public void Fill_ReplacesText() =>
        Assert.Equal("https://x/?q=шины", CommandMatcher.Fill("https://x/?q={текст}", "шины"));
}
