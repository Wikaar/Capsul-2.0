using System.Collections.Generic;
using System.Linq;
using CapsulDock.Services.EWeLink;
using Xunit;

namespace CapsulDock.Tests;

public class SmartHomeVoiceTests
{
    private static readonly List<EWeLinkTarget> Home = EWeLinkApi.ParseThings(EWeLinkApiTests.Things());

    [Theory]
    [InlineData("включи свет на кухне", HomeAction.On, "свет на кухне")]
    [InlineData("Вруби, пожалуйста, чайник!", HomeAction.On, "пожалуйста чайник")]
    [InlineData("пожалуйста включи лампу", HomeAction.On, "лампу")]
    [InlineData("зажги бра", HomeAction.On, "бра")]
    [InlineData("включи-ка люстру", HomeAction.On, "люстру")]
    [InlineData("выключи свет в спальне", HomeAction.Off, "свет в спальне")]
    [InlineData("погаси весь свет", HomeAction.Off, "весь свет")]
    [InlineData("отключи чайник пожалуйста", HomeAction.Off, "чайник")]
    [InlineData("горит ли бра", HomeAction.Status, "бра")]
    [InlineData("включен ли чайник", HomeAction.Status, "чайник")]
    public void Parse(string text, HomeAction action, string target)
    {
        HomeIntent? i = SmartHomeVoice.Parse(text);
        Assert.NotNull(i);
        Assert.Equal(action, i!.Action);
        Assert.Equal(target, i.Target);
    }

    [Theory]
    [InlineData("включи")]
    [InlineData("какая погода")]
    [InlineData("свет на кухне")]
    public void NotACommand(string text) => Assert.Null(SmartHomeVoice.Parse(text));

    private static string[] Names(HomeMatch m) => m.Targets.Select(t => t.Name).OrderBy(n => n).ToArray();

    [Theory]
    [InlineData("свет на кухне", "Свет кухня")]
    [InlineData("кухню", "Свет кухня")]
    [InlineData("чайник", "Чайник")]
    [InlineData("лампу", "Lamp")]
    [InlineData("бра", "Спальня Бра")]
    [InlineData("люстру в спальне", "Спальня Люстра")]
    [InlineData("спальню", "Спальня")]
    [InlineData("пожалуйста чайник", "Чайник")]
    public void FindsByNameAndCase(string said, string name) =>
        Assert.Equal(new[] { name }, Names(SmartHomeVoice.Find(Home, said, switchableOnly: true)));

    [Theory]
    [InlineData("музыку")]
    [InlineData("компьютер")]
    [InlineData("свет в ванной")]
    [InlineData("")]
    public void UnknownGoesToAssistant(string said)
    {
        HomeMatch m = SmartHomeVoice.Find(Home, said, switchableOnly: true);
        Assert.Empty(m.Targets);
        Assert.Empty(m.Ambiguous);
    }

    [Fact]
    public void SensorNotSwitchableButHasStatus()
    {
        Assert.Empty(SmartHomeVoice.Find(Home, "датчик", switchableOnly: true).Targets);
        EWeLinkTarget s = SmartHomeVoice.Find(Home, "датчик в зале", switchableOnly: false).Targets.Single();
        Assert.Equal("«Датчик зал»: 22,5°, влажность 41%.", SmartHomeVoice.State(s));
    }

    [Fact]
    public void AmbiguousAsks()
    {
        var two = new List<EWeLinkTarget>
        {
            new("a", "Свет кухня", true, false, null, false, "switch", 1, null),
            new("b", "Свет спальня", true, false, null, false, "switch", 1, null),
        };
        HomeMatch m = SmartHomeVoice.Find(two, "свет", switchableOnly: true);
        Assert.Empty(m.Targets);
        Assert.Equal(2, m.Ambiguous.Count);
        Assert.Equal("Какое именно, сэр: Свет кухня, Свет спальня?", SmartHomeVoice.Which(m.Ambiguous));
        // «весь свет» — оба
        Assert.Equal(new[] { "Свет кухня", "Свет спальня" }, Names(SmartHomeVoice.Find(two, "весь свет", switchableOnly: true)));
    }

    [Fact]
    public void AllDevices()
    {
        HomeMatch m = SmartHomeVoice.Find(Home, "все устройства", switchableOnly: true);
        Assert.Equal(new[] { "Lamp", "Свет кухня", "Спальня", "Чайник" }, Names(m));
    }

    [Fact]
    public void NumbersSpokenAsWords()
    {
        var sockets = new List<EWeLinkTarget>
        {
            new("a", "Розетка 1", true, false, null, false, "switch", 1, null),
            new("b", "Розетка 2", true, false, null, false, "switch", 1, null),
        };
        Assert.Equal(new[] { "Розетка 2" }, Names(SmartHomeVoice.Find(sockets, "розетку два", switchableOnly: true)));
        Assert.Equal(new[] { "Розетка 1" }, Names(SmartHomeVoice.Find(sockets, "первую розетку", switchableOnly: true)));
    }

    [Theory]
    [InlineData("кухне", "кухня", true)]
    [InlineData("лампу", "lamp", true)]
    [InlineData("спальне", "спальня", true)]
    [InlineData("бра", "бар", false)]
    [InlineData("свет", "сад", false)]
    [InlineData("чайник", "чайника", true)]
    public void SimilarWords(string a, string b, bool same) =>
        Assert.Equal(same, SmartHomeVoice.Similar(SmartHomeVoice.Translit(a), SmartHomeVoice.Translit(b)));

    [Fact]
    public void Answers()
    {
        EWeLinkTarget k = Home.Single(t => t.Name == "Свет кухня");
        Assert.Equal("«Свет кухня» — выключено, сэр.", SmartHomeVoice.Done(new[] { k }, false, new List<(EWeLinkTarget, string)>()));
        Assert.Equal("«Чайник» не в сети, сэр.", SmartHomeVoice.State(Home.Single(t => t.Name == "Чайник")));
        string sum = SmartHomeVoice.Summary(Home);
        Assert.Equal("Включено: Свет кухня, Спальня Бра. Датчик зал: 22,5°, влажность 41%. Не в сети: Чайник.", sum);
    }
}
