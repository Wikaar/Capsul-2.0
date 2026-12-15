using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

[Collection("AssistantName")]
public class DrawPhrasesTests
{
    [Theory]
    [InlineData("нарисуй кота в шляпе", "кота в шляпе")]
    [InlineData("Нарисуй картинку с закатом.", "с закатом")]
    [InlineData("нарисуйте дракона", "дракона")]
    [InlineData("нарисуй-ка мне море", "море")]
    [InlineData("пожалуйста нарисуй лес", "лес")]
    [InlineData("можешь нарисовать замок на горе", "замок на горе")]
    [InlineData("можешь мне нарисовать собаку", "собаку")]
    [InlineData("сгенерируй картинку с горами", "с горами")]
    [InlineData("сгенерируй изображение космоса", "космоса")]
    [InlineData("создай обои с северным сиянием", "с северным сиянием")]
    [InlineData("сделай мне аватарку с котом", "с котом")]
    [InlineData("можешь сгенерировать постер для вечеринки", "для вечеринки")]
    [InlineData("хочу картинку: море на рассвете", "море на рассвете")]
    [InlineData("капсулка, нарисуй робота", "робота")]
    [InlineData("zeichne einen Hund", "einen hund")]
    [InlineData("erstelle ein Bild vom Meer", "vom meer")]
    public void Recognized(string text, string what) => Assert.Equal(what, DrawPhrases.Request(text));

    [Theory]
    [InlineData("нарисуй")]
    [InlineData("нарисуй пожалуйста")]
    [InlineData("сгенерируй картинку")]
    [InlineData("сделай скриншот")]
    [InlineData("сделай громче")]
    [InlineData("создай папку отчёты")]
    [InlineData("включи музыку")]
    [InlineData("что ты умеешь рисовать")]
    public void NotADrawRequest(string text) => Assert.Null(DrawPhrases.Request(text));
}
