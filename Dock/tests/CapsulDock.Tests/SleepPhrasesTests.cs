using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

[Collection("AssistantName")]
public class SleepPhrasesTests
{
    [Theory]
    [InlineData("засыпай")]
    [InlineData("спи")]
    [InlineData("иди спать")]
    [InlineData("засыпай капс")]
    [InlineData("можешь засыпать")]
    public void AssistantSleep_Recognized(string t) => Assert.True(SleepPhrases.IsAssistantSleep(t));

    [Theory]
    [InlineData("усыпи компьютер")]
    [InlineData("спящий режим")]
    [InlineData("включи музыку")]
    public void AssistantSleep_NotForOtherPhrases(string t) => Assert.False(SleepPhrases.IsAssistantSleep(t));

    [Theory]
    [InlineData("спящий режим")]
    [InlineData("усыпи компьютер")]
    [InlineData("в сон")]
    [InlineData("усыпи пк")]
    [InlineData("переведи компьютер в сон")]
    public void ComputerSleep_Recognized(string t) => Assert.True(SleepPhrases.IsComputerSleep(t));

    [Theory]
    [InlineData("засыпай")]
    [InlineData("спи")]
    [InlineData("иди спать")]
    public void ComputerSleep_NotForAssistantPhrases(string t) => Assert.False(SleepPhrases.IsComputerSleep(t));
}

[Collection("AssistantName")]
public class SleepPhrasesReviewTests
{
    [Theory]
    [InlineData("засыпай, капсулка")]
    [InlineData("спи, капс")]
    [InlineData("усни")]
    [InlineData("капсулка, засыпай")]
    public void AssistantSleep_WithCommasAndUsni(string t) => Assert.True(SleepPhrases.IsAssistantSleep(t));

    [Fact]
    public void ComputerSleep_UsniIsForAssistant() => Assert.False(SleepPhrases.IsComputerSleep("усни"));

    [Theory]
    [InlineData("усыпи, пожалуйста, компьютер")]
    [InlineData("Капсулка, переведи ПК в спящий режим.")]
    [InlineData("отправь комп в сон")]
    public void MentionsComputerSleep_True(string t) => Assert.True(SleepPhrases.MentionsComputerSleep(t));

    [Theory]
    [InlineData("засыпай")]
    [InlineData("Капсулка, иди спать")]
    [InlineData("")]
    public void MentionsComputerSleep_False(string t) => Assert.False(SleepPhrases.MentionsComputerSleep(t));
}
