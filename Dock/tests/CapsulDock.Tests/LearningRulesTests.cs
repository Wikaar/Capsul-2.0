using System;
using System.Collections.Generic;
using WikarIsland.Services.Learning;
using Xunit;

namespace CapsulDock.Tests;

public class LearningRulesTests
{
    [Theory]
    [InlineData("нет, я имел в виду Яндекс Музыку", true)]
    [InlineData("я имела в виду другое окно", true)]
    [InlineData("делай по-другому", true)]
    [InlineData("в следующий раз открывай в Firefox", true)]
    [InlineData("не то, надо было громче", true)]
    [InlineData("открой телеграм", false)]
    [InlineData("нет", false)]
    public void Corrections(string text, bool yes) => Assert.Equal(yes, LearningRules.IsCorrection(text));

    [Theory]
    [InlineData("Не понял, сэр. Повторите?", true)]
    [InlineData("Не вышло, сэр: я ничего не сделал.", true)]
    [InlineData("Готово, сэр.", false)]
    public void Failures(string reply, bool yes) => Assert.Equal(yes, LearningRules.IsFailureReply(reply));

    [Theory]
    [InlineData("короче", -1)]
    [InlineData("отвечай покороче", -1)]
    [InlineData("подробнее", 1)]
    [InlineData("расскажи подробнее", 1)]
    [InlineData("какая погода", 0)]
    public void Style(string text, int vote) => Assert.Equal(vote, LearningRules.StyleVote(text));

    [Fact]
    public void StyleScore_ClampsAndNeedsTwoVotes()
    {
        int s = 0;
        s = LearningRules.AddVote(s, -1);
        Assert.Equal("", LearningRules.StyleRule(s));
        s = LearningRules.AddVote(s, -1);
        Assert.Contains("короче", LearningRules.StyleRule(s));
        for (int i = 0; i < 10; i++) s = LearningRules.AddVote(s, -1);
        Assert.Equal(-5, s);
        for (int i = 0; i < 7; i++) s = LearningRules.AddVote(s, 1);
        Assert.Contains("подробнее", LearningRules.StyleRule(s));
    }

    [Fact]
    public void Rephrase()
    {
        Assert.True(LearningRules.IsRephraseCandidate("врубай тунец", "Не понял, сэр.", "включи музыку", "Готово, сэр.", TimeSpan.FromSeconds(20)));
        Assert.False(LearningRules.IsRephraseCandidate("врубай тунец", "Не понял, сэр.", "включи музыку", "Готово, сэр.", TimeSpan.FromMinutes(3)));
        Assert.False(LearningRules.IsRephraseCandidate("врубай тунец", "Готово.", "включи музыку", "Готово, сэр.", TimeSpan.FromSeconds(20)));
        Assert.False(LearningRules.IsRephraseCandidate("врубай тунец", "Не понял.", "включи музыку", "Не получилось, сэр.", TimeSpan.FromSeconds(20)));
        Assert.False(LearningRules.IsRephraseCandidate("включи музыку", "Не понял.", "включи музыку", "Готово.", TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Relevant_ByWords()
    {
        var rules = new List<LearnedRule>
        {
            new("включи музыку", "включай Яндекс Музыку, а не Spotify"),
            new("открой браузер", "открывай Firefox"),
            new("", "обращайся ко мне на «ты»"),
        };
        List<LearnedRule> r = LearningRules.Relevant(rules, "Капсулка, включи музыку погромче");
        Assert.Equal(2, r.Count);
        Assert.Equal("включи музыку", r[0].When);
        Assert.Equal(3, LearningRules.Relevant(rules, "").Count);
    }

    [Fact]
    public void ParseLine_RoundTrip()
    {
        var rule = new LearnedRule("включи музыку", "включай Яндекс Музыку");
        Assert.Equal(rule, LearningRules.ParseLine("- " + rule.Line + " (11.12.2026)"));
        Assert.Equal(new LearnedRule("", "отвечай на «ты»"), LearningRules.ParseLine("- отвечай на «ты»"));
        Assert.True(LearningRules.SameRule(rule, new LearnedRule("включи музыку", "включай Яндекс Музыку всегда")));
    }

    [Fact]
    public void ContextLine_CompactAndEmpty()
    {
        Assert.Equal("", LearningRules.ContextLine(new string[0], new string[0], new string[0]));
        string line = LearningRules.ContextLine(new[] { "Chrome", "Discord" }, new[] { "Valheim" }, new string[0]);
        Assert.Contains("Сейчас открыто: Chrome, Discord.", line);
        Assert.Contains("Valheim", line);
        Assert.True(LearningRules.ContextLine(new[] { new string('x', 500) }, new string[0], new string[0], 120).Length <= 121);
    }
}
