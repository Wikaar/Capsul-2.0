using System.Collections.Generic;
using System.Threading.Tasks;
using CapsulDock.Plugins;

namespace CapsulDock.Services.Phone;

/// <summary>Встроенный плагин «Телефон»: «найди телефон», «сколько заряда на телефоне»; для мозга — find_phone и phone_battery.</summary>
public sealed class PhonePlugin : ICapsulPlugin
{
    public string Id => "dock-phone";
    public string Name => "Телефон";
    public string Description => "Телефон через KDE Connect: позвонить, чтобы найти, и узнать заряд.";

    public void Start(IPluginHost host)
    {
        host.AddCommand(new[]
        {
            "найди телефон", "найди мой телефон", "где мой телефон", "где телефон", "позвони на телефон", "позвони на мой телефон",
            "найди мобильник", "где мобильник",
        }, async _ => await PhoneService.RingAsync(), "Найти телефон");
        host.AddCommand(new[]
        {
            "сколько заряда на телефоне", "заряд телефона", "какой заряд на телефоне", "сколько процентов на телефоне", "батарея телефона",
        }, _ => Task.FromResult<string?>(PhoneService.BatterySpeech()), "Заряд телефона");
        host.AddBrainTool("find_phone", "Позвонить на телефон пользователя (KDE Connect), чтобы он его нашёл. Вызывай, когда просят найти телефон.",
            new Dictionary<string, string>(), async _ => await PhoneService.RingAsync());
        host.AddBrainTool("phone_battery", "Узнать заряд телефона пользователя (KDE Connect).",
            new Dictionary<string, string>(), _ => Task.FromResult(PhoneService.BatterySpeech()));
    }

    public void Stop() { }
}
