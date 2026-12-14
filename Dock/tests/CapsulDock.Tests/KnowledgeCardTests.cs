using System.Linq;
using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

public class KnowledgeCardTests
{
    private const string Pushkin = """
    {
      "type": "standard",
      "title": "Пушкин, Александр Сергеевич",
      "description": "русский поэт, драматург и прозаик (1799—1837)",
      "extract": "Алекса́ндр Серге́евич Пу́шкин (26 мая [6 июня] 1799, Москва — 29 января [10 февраля] 1837, Санкт-Петербург) — русский поэт, драматург и прозаик.",
      "thumbnail": { "source": "https://upload.wikimedia.org/thumb/Pushkin_320px.jpg", "width": 320, "height": 400 },
      "originalimage": { "source": "https://upload.wikimedia.org/Pushkin.jpg", "width": 2400, "height": 3000 },
      "content_urls": { "desktop": { "page": "https://ru.wikipedia.org/wiki/Пушкин,_Александр_Сергеевич" } }
    }
    """;

    [Fact]
    public void Parse_Standard_FillsAllFields()
    {
        var c = KnowledgeCardParser.ParseSummary(Pushkin);
        Assert.NotNull(c);
        Assert.Equal("Пушкин, Александр Сергеевич", c!.Title);
        Assert.Equal("русский поэт, драматург и прозаик (1799—1837)", c.Description);
        Assert.StartsWith("Алекса́ндр", c.Extract);
        // оригинал шире 1200 — берём миниатюру
        Assert.Equal("https://upload.wikimedia.org/thumb/Pushkin_320px.jpg", c.ImageUrl);
        Assert.Equal("https://ru.wikipedia.org/wiki/Пушкин,_Александр_Сергеевич", c.PageUrl);
        Assert.Empty(c.FollowUps);
    }

    [Fact]
    public void Parse_SmallOriginal_PrefersOriginalImage()
    {
        const string json = """
        { "type": "standard", "title": "Тесла", "extract": "Никола Тесла — изобретатель.",
          "thumbnail": { "source": "https://x/t.jpg", "width": 320 },
          "originalimage": { "source": "https://x/o.jpg", "width": 800 } }
        """;
        Assert.Equal("https://x/o.jpg", KnowledgeCardParser.ParseSummary(json)!.ImageUrl);
    }

    [Fact]
    public void Parse_SvgOriginal_PrefersPngThumbnail()
    {
        const string json = """
        { "type": "standard", "title": "Python", "extract": "Python — язык программирования.",
          "thumbnail": { "source": "https://x/320px-Python-logo.svg.png", "width": 320 },
          "originalimage": { "source": "https://x/Python-logo.svg", "width": 512 } }
        """;
        Assert.Equal("https://x/320px-Python-logo.svg.png", KnowledgeCardParser.ParseSummary(json)!.ImageUrl);
    }

    [Fact]
    public void Parse_SvgOnly_NoImage()
    {
        const string json = """
        { "type": "standard", "title": "Флаг", "extract": "Флаг — полотнище.",
          "originalimage": { "source": "https://x/Flag.svg", "width": 900 } }
        """;
        Assert.Null(KnowledgeCardParser.ParseSummary(json)!.ImageUrl);
    }

    [Fact]
    public void Parse_NoThumbnail_CardWithoutImage()
    {
        const string json = """
        { "type": "standard", "title": "Капсула", "description": "", "extract": "Капсула — оболочка.",
          "content_urls": { "desktop": { "page": "https://ru.wikipedia.org/wiki/Капсула" } } }
        """;
        var c = KnowledgeCardParser.ParseSummary(json);
        Assert.NotNull(c);
        Assert.Null(c!.ImageUrl);
        Assert.Equal("Капсула — оболочка.", c.Extract);
    }

    [Fact]
    public void Parse_Disambiguation_ReturnsNull()
    {
        const string json = """
        { "type": "disambiguation", "title": "Меркурий", "extract": "Меркурий: Меркурий — планета; Меркурий — бог." }
        """;
        Assert.Null(KnowledgeCardParser.ParseSummary(json));
    }

    [Fact]
    public void Parse_EmptyExtract_ReturnsNull() =>
        Assert.Null(KnowledgeCardParser.ParseSummary("""{ "type": "standard", "title": "X", "extract": "" }"""));

    [Fact]
    public void Parse_Garbage_ReturnsNull() =>
        Assert.Null(KnowledgeCardParser.ParseSummary("<html>not json</html>"));

    [Fact]
    public void FirstSearchTitle_ReturnsKey()
    {
        const string json = """
        { "pages": [ { "id": 1, "key": "Меркурий_(планета)", "title": "Меркурий (планета)" } ] }
        """;
        Assert.Equal("Меркурий_(планета)", KnowledgeCardParser.FirstSearchTitle(json));
    }

    [Fact]
    public void FirstSearchTitle_Empty_ReturnsNull() =>
        Assert.Null(KnowledgeCardParser.FirstSearchTitle("""{ "pages": [] }"""));

    [Fact]
    public void SearchTitles_ReturnsAllKeysInOrder()
    {
        const string json = """
        { "pages": [ { "key": "Пушкин" }, { "key": "Пушкин,_Александр_Сергеевич" }, { "title": "без ключа" } ] }
        """;
        Assert.Equal(new[] { "Пушкин", "Пушкин,_Александр_Сергеевич" }, KnowledgeCardParser.SearchTitles(json));
    }

    [Fact]
    public void SearchTitles_Garbage_Empty() =>
        Assert.Empty(KnowledgeCardParser.SearchTitles("oops"));

    [Fact]
    public void FromAnswer_BuildsCardWithoutImage()
    {
        var c = KnowledgeCardParser.FromAnswer("капсульный кофе", " Кофе в одноразовых капсулах для кофемашин. ");
        Assert.NotNull(c);
        Assert.Equal("Капсульный кофе", c!.Title);
        Assert.Equal("Кофе в одноразовых капсулах для кофемашин.", c.Extract);
        Assert.Null(c.ImageUrl);
        Assert.Null(c.PageUrl);
    }

    [Fact]
    public void FromAnswer_EmptyAnswer_ReturnsNull() =>
        Assert.Null(KnowledgeCardParser.FromAnswer("что-то", "  "));

    [Fact]
    public void SpeakText_StripsStressAndBrackets() =>
        Assert.Equal("Александр Сергеевич Пушкин — русский поэт.",
            KnowledgeCardParser.SpeakText("Алекса́ндр Серге́евич Пу́шкин (26 мая [6 июня] 1799 — 29 января [10 февраля] 1837) — русский поэт."));

    [Fact]
    public void SpeakText_InitialsDoNotSplitSentence() =>
        Assert.Equal("Работы А. С. Пушкина известны. Второе. Третье.",
            KnowledgeCardParser.SpeakText("Работы А. С. Пушкина известны. Второе. Третье. Четвёртое."));

    [Fact]
    public void SpeakText_AbbreviationsDoNotSplitSentence() =>
        Assert.Equal("Родился в 1856 г. В Смилянах, т. е. в Австрийской империи. Второе. Третье.",
            KnowledgeCardParser.SpeakText("Родился в 1856 г. В Смилянах, т. е. в Австрийской империи. Второе. Третье. Четвёртое."));

    [Fact]
    public void SpeakText_RespectsMaxChars()
    {
        string s = string.Concat(Enumerable.Repeat("Это довольно длинное предложение про изобретателя и его великие работы в области электричества. ", 6));
        string r = KnowledgeCardParser.SpeakText(s);
        Assert.True(r.Length <= 350, $"длина {r.Length}");
        Assert.EndsWith(".", r);
        Assert.Equal(3, r.Split(". ").Length); // ровно три предложения по ~96 символов
    }

    [Fact]
    public void SpeakText_FirstSentenceTooLong_CutAtWord()
    {
        string s = string.Join(" ", Enumerable.Repeat("слово", 100)) + ".";
        string r = KnowledgeCardParser.SpeakText(s);
        Assert.True(r.Length <= 350, $"длина {r.Length}");
        Assert.EndsWith("…", r);
        Assert.DoesNotContain("сло…", r);
    }
}
