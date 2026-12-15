using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CapsulDock.Plugins;

namespace CapsulDock.Services.EWeLink;

/// <summary>
/// Встроенный плагин «Умный дом eWeLink»: голосом и в чате — «включи свет на кухне», «выключи чайник», «горит ли бра»,
/// «что включено»; для мозга — инструменты smart_home_status и smart_home_control (их видят Gemini Live, Groq, Claude
/// и ChatGPT). Вход и список устройств — «Центр Капсулы» → «Устройства и дом» (и «Плагины» → «Настройки»).
/// </summary>
public sealed class EWeLinkPlugin : ICapsulPlugin, ICapsulPluginSettings
{
    private DispatcherTimer? _timer;

    public string Id => "ewelink";
    public string Name => "Умный дом eWeLink";
    public string Description => "Устройства eWeLink (Sonoff и др.): включить, выключить, узнать состояние — голосом, в чате и мозгом помощника.";

    private static EWeLinkService Svc => EWeLinkService.Instance;

    /// <summary>Своя страница в «Центре Капсулы» → «Плагины» — та же, что в разделе «Устройства и дом».</summary>
    public FrameworkElement CreateSettingsPage() => new Views.EWeLinkPage();

    public void Start(IPluginHost host)
    {
        // «включи …» и т. п. — если такого устройства нет, фраза идёт дальше (музыка, программы, мозг)
        host.AddCommand(new[]
        {
            "включи *", "включите *", "вруби *", "зажги *",
            "выключи *", "выключите *", "выруби *", "погаси *", "отключи *",
            "включен ли *", "включена ли *", "включено ли *", "горит ли *", "работает ли *",
        }, ctx => HandleAsync(ctx.Phrase), "Включить, выключить, узнать состояние устройства");

        host.AddCommand(new[]
        {
            "что включено", "что включено дома", "что горит", "умный дом", "мои устройства", "какие устройства",
            "какие устройства включены", "статус умного дома", "что с умным домом",
        }, async _ =>
        {
            if (!Svc.SignedIn) return "Умный дом не подключён, сэр. «Центр Капсулы» → «Устройства и дом».";
            await Svc.RefreshAsync(force: true);
            return Svc.LastError ?? SmartHomeVoice.Summary(Svc.Targets);
        }, "Сводка по устройствам");

        host.AddCommand(new[] { "настрой умный дом", "настройки умного дома", "настрой ewelink", "открой ewelink" }, _ =>
        {
            Application.Current.Dispatcher.BeginInvoke(() => Views.CenterWindow.Open("devices", "ПРИЛОЖЕНИЕ EWELINK"));
            return Task.FromResult<string?>("Открываю настройки умного дома, сэр.");
        });

        host.AddBrainTool("smart_home_status",
            "Устройства умного дома eWeLink (Sonoff и др.): что включено, что не в сети, показания датчиков. " +
            "Вызывай, когда спрашивают про свет, розетки, реле, чайник, обогреватель, датчики температуры и т. п. дома.",
            new Dictionary<string, string> { ["device"] = "Название устройства, как сказал пользователь; пусто — все устройства" },
            async args => await StatusAsync(args.TryGetValue("device", out string? d) ? d : ""));

        host.AddBrainTool("smart_home_control",
            "Включить или выключить устройство умного дома eWeLink (свет, розетку, реле, канал) по названию. " +
            "«весь свет», «все устройства» — сразу несколько. Если ответ спрашивает «какое именно» — переспроси пользователя.",
            new Dictionary<string, string>
            {
                ["device"] = "Название устройства, как сказал пользователь («свет на кухне», «бра», «весь свет»)",
                ["action"] = "on — включить, off — выключить",
            },
            async args =>
            {
                if (!Svc.SignedIn) return "Умный дом eWeLink не подключён: «Центр Капсулы» → «Устройства и дом».";
                if (!Svc.Settings.BrainControl)
                    return "Управление устройствами для мозга выключено в настройках eWeLink. Пользователь может сказать «включи …» напрямую.";
                string device = args.TryGetValue("device", out string? d) ? d : "";
                string action = (args.TryGetValue("action", out string? a) ? a : "").Trim().ToLowerInvariant();
                bool? on = action switch { "on" or "вкл" or "включить" or "true" => true, "off" or "выкл" or "выключить" or "false" => false, _ => null };
                if (on == null) return "action — on или off";
                return await ControlAsync(device, on.Value) ?? $"Устройство «{device}» не найдено. Есть: {Names()}.";
            });

        // список устройств держим свежим — голосу не приходится ждать облако
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _timer.Tick += (_, _) => _ = Svc.RefreshAsync();
        _timer.Start();
        _ = Svc.RefreshAsync(force: true);
        host.Log(Svc.SignedIn ? "запущен, вход: " + Svc.Account : "запущен, вход в eWeLink ещё не выполнен");
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>Голосовая команда. null — не про умный дом (нет такого устройства), пусть разбирается помощник.</summary>
    private static async Task<string?> HandleAsync(string phrase)
    {
        HomeIntent? intent = SmartHomeVoice.Parse(phrase);
        if (intent == null || !Svc.SignedIn) return null;
        if (intent.Action == HomeAction.Status)
        {
            IReadOnlyList<EWeLinkTarget> all = await Svc.TargetsForVoiceAsync();
            HomeMatch m = SmartHomeVoice.Find(all, intent.Target, switchableOnly: false);
            if (m.Ambiguous.Count > 0) return SmartHomeVoice.Which(m.Ambiguous);
            return m.Targets.Count == 0 ? null : string.Join(" ", m.Targets.Select(SmartHomeVoice.State));
        }
        return await ControlAsync(intent.Target, intent.Action == HomeAction.On);
    }

    /// <summary>Включить/выключить по названию. null — ничего похожего нет.</summary>
    private static async Task<string?> ControlAsync(string name, bool on)
    {
        IReadOnlyList<EWeLinkTarget> all = await Svc.TargetsForVoiceAsync();
        HomeMatch m = SmartHomeVoice.Find(all, name, switchableOnly: true);
        if (m.Ambiguous.Count > 0) return SmartHomeVoice.Which(m.Ambiguous);
        if (m.Targets.Count == 0) return null;
        (List<EWeLinkTarget> done, List<(EWeLinkTarget t, string error)> failed) = await Svc.SetPowerAsync(m.Targets, on);
        return SmartHomeVoice.Done(done, on, failed);
    }

    private static async Task<string> StatusAsync(string device)
    {
        if (!Svc.SignedIn) return "Умный дом eWeLink не подключён: «Центр Капсулы» → «Устройства и дом».";
        await Svc.RefreshAsync();
        if (Svc.LastError != null && Svc.Targets.Count == 0) return Svc.LastError;
        if (string.IsNullOrWhiteSpace(device)) return SmartHomeVoice.Summary(Svc.Targets);
        HomeMatch m = SmartHomeVoice.Find(Svc.Targets, device, switchableOnly: false);
        if (m.Ambiguous.Count > 0) return SmartHomeVoice.Which(m.Ambiguous);
        return m.Targets.Count == 0
            ? $"Устройство «{device}» не найдено. Есть: {Names()}."
            : string.Join(" ", m.Targets.Select(SmartHomeVoice.State));
    }

    private static string Names() =>
        Svc.Targets.Count == 0 ? "ничего (список пуст)" : string.Join(", ", Svc.Targets.Select(t => t.Name).Take(30));
}
