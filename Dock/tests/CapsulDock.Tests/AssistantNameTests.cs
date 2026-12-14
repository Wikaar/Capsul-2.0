using WikarIsland.Services;
using Xunit;

namespace CapsulDock.Tests;

// имя помощника — общее состояние: тесты имени не идут параллельно с тестами фраз сна
[Collection("AssistantName")]
public class AssistantNameTests
{
    [Theory]
    [InlineData(null, "Капсулка, сколько времени?", true)]
    [InlineData("", "капсула", false)]
    [InlineData("Капсула", "Капсула", true)]
    [InlineData("Алиса", "  АЛИСА включи музыку", true)]
    [InlineData("Алиса", "алисам", false)]
    [InlineData("Алиса", "Капсулка, открой", false)]
    [InlineData("Алиса", "скажи Алиса", false)]
    [InlineData("Звёздный свет", "Звёздный  свет!", true)]
    [InlineData("Джарвис", "стоп", false)]
    [InlineData("Джарвис", "", false)]
    public void WakeRequiresExactLeadingName(string? name, string phrase, bool expected) =>
        Assert.Equal(expected, AssistantName.AddressFor(name).IsMatch(phrase));

    [Theory]
    [InlineData("капсулка открой браузер")]
    [InlineData("Капсула, который час")]
    [InlineData("капс")]
    [InlineData("capsule")]
    public void BuiltIn_Wakes(string text)
    {
        AssistantName.Configure("", keepBuiltIn: true);
        Assert.Matches(AssistantName.Wake, text);
    }

    [Theory]
    [InlineData("джарвис открой браузер")]
    [InlineData("джар вис, который час")]
    [InlineData("jarvis")]
    public void CustomName_Wakes(string text)
    {
        AssistantName.Configure("Джарвис", keepBuiltIn: false);
        Assert.Matches(AssistantName.Wake, text);
        Assert.Equal("Джарвис", AssistantName.Name);
        AssistantName.Configure("", true);
    }

    [Fact]
    public void CustomName_EndingsAndNoBuiltIn()
    {
        AssistantName.Configure("Алиса", keepBuiltIn: false);
        Assert.Matches(AssistantName.Wake, "алиса включи музыку");
        Assert.Matches(AssistantName.Wake, "спасибо алисе");
        Assert.DoesNotMatch(AssistantName.Wake, "капсулка включи музыку");
        Assert.DoesNotMatch(AssistantName.Wake, "а лиса бежала");
        AssistantName.Configure("Алиса", keepBuiltIn: true);
        Assert.Matches(AssistantName.Wake, "капсулка включи музыку");
        AssistantName.Configure("", true);
    }

    [Fact]
    public void ShortName_WholeWordOnly()
    {
        AssistantName.Configure("Ева", keepBuiltIn: false);
        Assert.Matches(AssistantName.Wake, "ева который час");
        Assert.DoesNotMatch(AssistantName.Wake, "евангелие");
        AssistantName.Configure("", true);
    }

    [Fact]
    public void LeadingName_Stripped()
    {
        AssistantName.Configure("Джарвис", keepBuiltIn: true);
        Assert.Equal("открой браузер", AssistantName.LeadingName.Replace("джарвис, открой браузер", ""));
        Assert.Equal("засыпай", SleepPhrases.Normalize("Засыпай, Джарвис!"));
        Assert.True(SleepPhrases.IsAssistantSleep("джарвис засыпай"));
        AssistantName.Configure("", true);
    }

    [Theory]
    [InlineData("Капсулка", true)]
    [InlineData("капс", true)]
    [InlineData("Джарвис", false)]
    public void BuiltInNames(string name, bool builtIn) => Assert.Equal(builtIn, AssistantName.IsBuiltInName(name));
}

// формы слова-активатора: падежи встроенного имени и своего имени
[Collection("AssistantName")]
public class AssistantNameFormsTests
{
    [Theory]
    [InlineData("капсулка")]
    [InlineData("капсулку попроси")]
    [InlineData("спасибо капсулке")]
    [InlineData("капсула включи музыку")]
    [InlineData("Капсулька, привет")]
    public void BuiltIn_Forms(string text)
    {
        AssistantName.Configure("", keepBuiltIn: true);
        Assert.Matches(AssistantName.Wake, text);
    }

    [Theory]
    [InlineData("джарвис")]
    [InlineData("джарвиса позови")]
    [InlineData("спасибо джарвису")]
    [InlineData("Джарвис, который час")]
    public void Custom_Forms(string text)
    {
        AssistantName.Configure("Джарвис", keepBuiltIn: false);
        try { Assert.Matches(AssistantName.Wake, text); }
        finally { AssistantName.Configure("", true); }
    }

    [Theory]
    [InlineData("капсулы нет")]
    [InlineData("включи музыку")]
    public void Custom_NoBuiltInWhenOff(string text)
    {
        AssistantName.Configure("Джарвис", keepBuiltIn: false);
        try { Assert.DoesNotMatch(AssistantName.Wake, text); }
        finally { AssistantName.Configure("", true); }
    }
}
