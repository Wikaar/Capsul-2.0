using System.Collections.Generic;
using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

/// <summary>Разбор голосовых команд: громкость, музыка, «закрой всё, кроме …».</summary>
public class VoiceParseTests
{
    [Theory]
    [InlineData("громкость музыки на 20%", "музыки", 0.20f)]
    [InlineData("громкость музыки на 20 процентов", "музыки", 0.20f)]
    [InlineData("громкость браузера 30", "браузера", 0.30f)]
    [InlineData("громкость дискорда на 150", "дискорда", 1.00f)]
    [InlineData("сделай музыку на 40", "музыку", 0.40f)]
    [InlineData("поставь дискорд на 15%", "дискорд", 0.15f)]
    public void AppVolume_Level(string phrase, string app, float level)
    {
        AppVolumeRequest? r = VoiceParse.AppVolume(phrase);
        Assert.NotNull(r);
        Assert.Equal(app, r!.App);
        Assert.Equal(level, r.Level!.Value, 3);
        Assert.Null(r.Delta);
        Assert.Null(r.Mute);
    }

    [Theory]
    [InlineData("сделай дискорд потише", "дискорд", -0.15f)]
    [InlineData("сделай музыку погромче", "музыку", 0.15f)]
    [InlineData("потише в дискорде", "дискорде", -0.15f)]
    [InlineData("приглуши браузер", "браузер", -0.3f)]
    public void AppVolume_Step(string phrase, string app, float delta)
    {
        AppVolumeRequest? r = VoiceParse.AppVolume(phrase);
        Assert.NotNull(r);
        Assert.Equal(app, r!.App);
        Assert.Equal(delta, r.Delta!.Value, 3);
    }

    [Theory]
    [InlineData("выключи звук в дискорде", "дискорде", true)]
    [InlineData("верни звук в браузере", "браузере", false)]
    [InlineData("заглуши игру", "игру", true)]
    public void AppVolume_Mute(string phrase, string app, bool mute)
    {
        AppVolumeRequest? r = VoiceParse.AppVolume(phrase);
        Assert.NotNull(r);
        Assert.Equal(app, r!.App);
        Assert.Equal(mute, r.Mute);
    }

    [Theory]
    [InlineData("сделай чуть потише")]   // общая громкость, а не программа
    [InlineData("давай погромче")]
    [InlineData("громкость 40")]
    [InlineData("какая погода")]
    public void AppVolume_NotAnApp(string phrase) => Assert.Null(VoiceParse.AppVolume(phrase));

    [Theory]
    [InlineData("музыка", true)]
    [InlineData("всю музыку", true)]
    [InlineData("радио", true)]
    [InlineData("громкость музыки", true)]
    [InlineData("дискорд", false)]
    public void IsMusic(string words, bool music) => Assert.Equal(music, VoiceParse.IsMusic(words));

    [Theory]
    [InlineData("громкость 40", 40)]
    [InlineData("звук на 70", 70)]
    [InlineData("громкость 250", 100)]
    public void SystemVolume(string phrase, int volume) => Assert.Equal(volume, VoiceParse.SystemVolume(phrase));

    [Fact]
    public void SystemVolume_None() => Assert.Null(VoiceParse.SystemVolume("сделай погромче"));

    [Theory]
    [InlineData("пауза", "pause")]
    [InlineData("поставь на паузу", "pause")]
    [InlineData("продолжи", "play")]
    [InlineData("следующий трек", "next")]
    [InlineData("дальше", "next")]
    [InlineData("предыдущая песня", "previous")]
    [InlineData("включи музыку погромче", null)]
    public void MediaCommand(string phrase, string? command) => Assert.Equal(command, VoiceParse.MediaCommand(phrase));

    [Fact]
    public void CloseAll_Plain()
    {
        CloseAllRequest? r = VoiceParse.CloseAllExcept("закрой все программы");
        Assert.NotNull(r);
        Assert.Empty(r!.Except);
        Assert.False(r.Games);
    }

    [Fact]
    public void CloseAll_Except()
    {
        CloseAllRequest? r = VoiceParse.CloseAllExcept("закрой все кроме телеграма, хрома и дискорда");
        Assert.NotNull(r);
        Assert.Equal(new List<string> { "телеграма", "хрома", "дискорда" }, r!.Except);
        Assert.False(r.Games);
    }

    [Fact]
    public void CloseAll_WithGames()
    {
        CloseAllRequest? r = VoiceParse.CloseAllExcept("закрой все и игры тоже кроме стима");
        Assert.NotNull(r);
        Assert.True(r!.Games);
        Assert.Equal(new List<string> { "стима" }, r.Except);
    }

    [Theory]
    [InlineData("закрой окно")]
    [InlineData("закрой браузер")]
    public void CloseAll_NotThis(string phrase) => Assert.Null(VoiceParse.CloseAllExcept(phrase));

    [Fact]
    public void SplitNames_AndAlso() =>
        Assert.Equal(new List<string> { "телеграм", "хром", "дискорд" }, VoiceParse.SplitNames("телеграм, хром а также дискорд"));
}
