using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CapsulDock.Plugins;

namespace CapsulDock.Services;

/// <summary>
/// Встроенный плагин «Раскладки окон»: «разложи окна для работы», «рабочий режим» (имя раскладки или своя фраза),
/// «запомни раскладку как …», «какие есть раскладки»; для мозга — инструмент window_layout.
/// </summary>
public sealed class LayoutsPlugin : ICapsulPlugin
{
    public const string PluginId = "dock-layouts";
    private const string DynamicKey = "Раскладки окон: имена и свои фразы";
    private static bool _started;

    public string Id => PluginId;
    public string Name => "Раскладки окон";
    public string Description => "Запуск программ и расстановка окон по мониторам одной фразой: «разложи окна для работы».";

    public void Start(IPluginHost host)
    {
        _started = true;
        host.AddCommand(new[]
        {
            "разложи окна для *", "разложи окна *", "расставь окна для *", "расставь окна *",
            "включи раскладку *", "раскладка *", "раскладку *", "включи режим *",
        }, c => ApplyByName(c.Text), "Раскладки окон");
        host.AddCommand(new[] { "какие есть раскладки", "какие раскладки", "список раскладок", "мои раскладки" },
            _ => Task.FromResult<string?>(List()), "Список раскладок");
        host.AddCommand(new[] { "запомни раскладку *", "запомни раскладку окон *", "сохрани раскладку *", "запомни раскладку" },
            c => Task.FromResult<string?>(Remember(c.Text)), "Запомнить раскладку");
        host.AddBrainTool("window_layout",
            "Разложить окна по сохранённой раскладке: запускает нужные программы и расставляет окна по мониторам. " +
            "name — имя раскладки или фраза пользователя («работа», «кино»). Пустое name — вернуть список раскладок.",
            new Dictionary<string, string> { ["name"] = "имя раскладки" },
            async args =>
            {
                string name = args.TryGetValue("name", out string? n) ? n ?? "" : "";
                if (name.Trim().Length == 0) return List();
                return await ApplyByName(name) ?? $"Раскладки «{name}» нет. {List()}";
            });
        Refresh();
    }

    public void Stop()
    {
        _started = false;
        PluginHost.ReplaceCommands(PluginId, DynamicKey, Array.Empty<string>(), _ => Task.FromResult<string?>(null));
    }

    /// <summary>Имена раскладок и свои фразы — точными командами (после изменения в настройках).</summary>
    public static void Refresh()
    {
        if (!_started) return;
        string[] phrases = App.Config.LayoutsEnabled
            ? App.Config.WindowLayouts.SelectMany(l => LayoutRules.PhrasesOf(l).Prepend(l.Name.Trim()))
                .Where(p => LayoutRules.Normalize(p).Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : Array.Empty<string>();
        PluginHost.ReplaceCommands(PluginId, DynamicKey, phrases, c => ApplyByName(c.Phrase));
    }

    private static async Task<string?> ApplyByName(string spoken)
    {
        if (!App.Config.LayoutsEnabled) return null;
        WindowLayout? layout = LayoutRules.Find(App.Config.WindowLayouts, spoken);
        if (layout == null) return null; // не наша фраза — пусть разбирают другие
        if (layout.Slots.Count == 0) return $"В раскладке «{layout.Name}» пока нет программ. Добавьте их в настройках дока.";
        string result = await WindowLayouts.ApplyAsync(layout);
        return result.Length == 0 ? $"Раскладка «{layout.Name}» готова." : result;
    }

    private static string List()
    {
        if (!App.Config.LayoutsEnabled) return "Раскладки окон выключены в настройках дока.";
        List<string> names = App.Config.WindowLayouts.Select(l => l.Name.Trim()).Where(n => n.Length > 0).ToList();
        return names.Count == 0
            ? "Раскладок пока нет. Скажите «запомни раскладку как работа» или настройте их в доке."
            : "Раскладки: " + string.Join(", ", names) + ".";
    }

    private static string Remember(string name)
    {
        if (!App.Config.LayoutsEnabled) return "Раскладки окон выключены в настройках дока.";
        name = name.Trim();
        if (name.StartsWith("как ", StringComparison.OrdinalIgnoreCase)) name = name[4..].Trim();
        if (name.Length == 0) name = LayoutRules.NewName(App.Config.WindowLayouts);
        else name = char.ToUpper(name[0]) + name[1..];
        WindowLayout layout = System.Windows.Application.Current.Dispatcher.Invoke(() => WindowLayouts.Capture(name));
        if (layout.Slots.Count == 0) return "Не вижу открытых окон, запоминать нечего.";
        int existing = App.Config.WindowLayouts.FindIndex(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            layout.Phrases = App.Config.WindowLayouts[existing].Phrases;
            App.Config.WindowLayouts[existing] = layout;
        }
        else App.Config.WindowLayouts.Add(layout);
        App.Config.Save();
        Refresh();
        return $"Запомнила раскладку «{name}»: программ — {layout.Slots.Count}.";
    }
}
