using System.Collections.Generic;
using WikarIsland.Services.Habits;
using Xunit;

namespace CapsulDock.Tests;

public class HabitPhrasesTests
{
    private static readonly IReadOnlyList<string> Apps = new[] { "Valheim", "Discord" };

    [Theory]
    [InlineData("да", HabitAnswerKind.Accept)]
    [InlineData("Давай!", HabitAnswerKind.Accept)]
    [InlineData("нет", HabitAnswerKind.Decline)]
    [InlineData("не сейчас", HabitAnswerKind.Decline)]
    [InlineData("не предлагай больше", HabitAnswerKind.Disable)]
    [InlineData("больше не предлагай", HabitAnswerKind.Disable)]
    [InlineData("только дискорд", HabitAnswerKind.Partial)]
    [InlineData("нет, только Discord", HabitAnswerKind.Partial)]
    public void Answers(string text, HabitAnswerKind kind) => Assert.Equal(kind, HabitPhrases.ParseAnswer(text, Apps)!.Kind);

    [Fact]
    public void Partial_PicksNamedApp()
    {
        HabitAnswer a = HabitPhrases.ParseAnswer("только дискорд", Apps)!;
        Assert.Equal(new[] { "Discord" }, a.Apps);
        Assert.Equal(new[] { "Valheim" }, HabitPhrases.ParseAnswer("давай вальхейм", Apps)!.Apps);
        Assert.Equal(2, HabitPhrases.ParseAnswer("да", Apps)!.Apps.Count);
    }

    [Theory]
    [InlineData("какая погода")]
    [InlineData("открой телеграм")]
    public void NotAnAnswer(string text) => Assert.Null(HabitPhrases.ParseAnswer(text, Apps));

    [Fact]
    public void Phrases()
    {
        var p = new HabitPattern("time|5|3", "time", 5, 3, "", new[] { "valheim", "discord" }, 0.9, 4);
        Assert.Equal("Сэр, пятница, вечер. Запустить Valheim и Discord?", HabitPhrases.Spoken(p, Apps));
        Assert.Equal(("Пятница, вечер", "Запустить Valheim и Discord?"), HabitPhrases.Card(p, Apps));
        Assert.Equal("A, B и C", HabitPhrases.JoinApps(new[] { "A", "B", "C" }));
    }

    [Theory]
    [InlineData("что я обычно делаю в это время?", true)]
    [InlineData("Что я обычно делаю сейчас", true)]
    [InlineData("что я делаю", false)]
    public void Usual(string text, bool yes) => Assert.Equal(yes, HabitPhrases.IsUsualQuestion(text));

    [Theory]
    [InlineData("не предлагай мне это больше", true)]
    [InlineData("больше не предлагай", true)]
    [InlineData("не предлагай музыку", false)]
    public void StopSuggesting(string text, bool yes) => Assert.Equal(yes, HabitPhrases.IsStopSuggesting(text));

    [Fact]
    public void UsualAnswer()
    {
        var t = new HabitPattern("time|5|3", "time", 5, 3, "", new[] { "valheim" }, 0.9, 4);
        var v = new HabitPattern("voice|5|3|включи музыку", "voice", 5, 3, "", new[] { "включи музыку" }, 0.8, 3);
        Assert.Equal("Обычно в пятницу вечером вы запускаете Valheim и часто говорите мне «включи музыку», сэр.",
            HabitPhrases.Usual(new[] { t }, new[] { v }, a => a == "valheim" ? "Valheim" : a));
        Assert.StartsWith("Пока не заметил", HabitPhrases.Usual(new HabitPattern[0], new HabitPattern[0], a => a));
    }
}
