using System.Threading.Tasks;
using CapsulDock.Plugins;

namespace CapsulDock.Services;

/// <summary>
/// Встроенный плагин «Что у меня на экране?». Только голосовые команды — инструмента для мозга нет намеренно:
/// снимок экрана уходит в ChatGPT лишь тогда, когда человек сам попросил.
/// </summary>
public sealed class ScreenPlugin : ICapsulPlugin
{
    public string Id => "dock-screen";
    public string Name => "Что у меня на экране";
    public string Description => "Снимок активного окна или монитора и вопрос про него ChatGPT — только по команде.";

    public void Start(IPluginHost host)
    {
        host.AddCommand(new[]
        {
            "что у меня на экране", "что на экране", "что у меня на мониторе", "что у меня в окне", "что в этом окне",
            "посмотри на экран", "посмотри на весь экран", "посмотри на окно", "глянь на экран", "что тут написано",
            "посмотри на экран *", "посмотри на весь экран *", "посмотри на окно *", "глянь на экран *",
        }, c =>
        {
            if (ScreenAsk.Unavailable() is { } why) return Task.FromResult<string?>(why);
            ScreenAsk.Start(c.Phrase, ScreenAskRules.Question(c.Text));
            return Task.FromResult<string?>("Смотрю.");
        }, "Что у меня на экране");
    }

    public void Stop() { }
}
