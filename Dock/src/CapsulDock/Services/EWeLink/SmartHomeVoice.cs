using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CapsulDock.Services.EWeLink;

public enum HomeAction
{
    On,
    Off,
    Status,
}

/// <summary>Что попросили: включить, выключить или узнать состояние — и что именно («свет на кухне»).</summary>
public sealed record HomeIntent(HomeAction Action, string Target);

/// <summary>Кого нашли по названию: подходящие цели или, если непонятно какую, варианты для переспроса.</summary>
public sealed record HomeMatch(IReadOnlyList<EWeLinkTarget> Targets, IReadOnlyList<EWeLinkTarget> Ambiguous)
{
    public static readonly HomeMatch None = new(Array.Empty<EWeLinkTarget>(), Array.Empty<EWeLinkTarget>());
}

/// <summary>
/// Голосовое управление умным домом: разбор «включи свет на кухне», «выруби розетку», «горит ли люстра»
/// и поиск устройства по названию из приложения eWeLink. Падежи и латиница не мешают: «лампу» найдёт «Лампа»,
/// «кухне» — «Кухня», «лампу» — «Lamp». Чистая логика, проверяется тестами.
/// </summary>
public static class SmartHomeVoice
{
    private static readonly Regex OnRx = new(@"^(?:включи|включите|включить|вруби|врубите|зажги|зажгите)\s+(?:ка\s+)?(.+)$");
    private static readonly Regex OffRx = new(@"^(?:выключи|выключите|выключить|выруби|вырубите|погаси|погасите|отключи|отключите)\s+(?:ка\s+)?(.+)$");
    private static readonly Regex StatusRx = new(@"^(?:включен|включена|включено|включены|горит|горят|работает|работают)\s+ли\s+(.+)$");

    /// <summary>Служебные слова, которые не часть названия.</summary>
    private static readonly HashSet<string> Stop = new()
    {
        "в", "во", "на", "у", "с", "со", "и", "по", "пожалуйста", "ка", "мне", "нам", "мой", "мою", "мое", "мои",
        "моя", "свой", "свою", "это", "эту", "этот", "тот", "ту", "the", "a", "please", "сейчас", "там",
    };

    /// <summary>Слова «всё сразу».</summary>
    private static readonly HashSet<string> AllWords = new() { "все", "всё", "весь", "всю", "вся" };

    /// <summary>Общие слова: «все устройства», «всё в доме».</summary>
    private static readonly HashSet<string> Generic = new() { "устройства", "устройство", "дом", "доме", "умный", "умном", "приборы", "квартире", "квартира" };

    private static readonly Dictionary<string, string> Numbers = new()
    {
        ["один"] = "1", ["одна"] = "1", ["первый"] = "1", ["первая"] = "1", ["первую"] = "1", ["первое"] = "1",
        ["два"] = "2", ["две"] = "2", ["второй"] = "2", ["вторая"] = "2", ["вторую"] = "2", ["второе"] = "2",
        ["три"] = "3", ["третий"] = "3", ["третья"] = "3", ["третью"] = "3", ["третье"] = "3",
        ["четыре"] = "4", ["четвертый"] = "4", ["четвертая"] = "4", ["четвертую"] = "4", ["четвертое"] = "4",
    };

    /// <summary>Разобрать фразу. null — это не про включение/выключение.</summary>
    public static HomeIntent? Parse(string text)
    {
        string t = Normalize(text);
        if (t.StartsWith("пожалуйста ", StringComparison.Ordinal)) t = t["пожалуйста ".Length..];
        Match m;
        if ((m = OnRx.Match(t)).Success) return Intent(HomeAction.On, m.Groups[1].Value);
        if ((m = OffRx.Match(t)).Success) return Intent(HomeAction.Off, m.Groups[1].Value);
        if ((m = StatusRx.Match(t)).Success) return Intent(HomeAction.Status, m.Groups[1].Value);
        return null;
    }

    private static HomeIntent? Intent(HomeAction a, string target)
    {
        string rest = Regex.Replace(target, @"\s+пожалуйста$", "").Trim();
        return rest.Length == 0 ? null : new HomeIntent(a, rest);
    }

    /// <summary>
    /// Найти цели по названию. switchableOnly — для «включи/выключи» датчики не подходят.
    /// «весь свет», «все розетки» — все подходящие; «все устройства» — все, что включаются.
    /// </summary>
    public static HomeMatch Find(IReadOnlyList<EWeLinkTarget> targets, string spoken, bool switchableOnly)
    {
        List<string> words = Words(spoken);
        bool all = words.Any(AllWords.Contains);
        words.RemoveAll(AllWords.Contains);
        IEnumerable<EWeLinkTarget> pool = switchableOnly ? targets.Where(t => t.Switchable) : targets;

        if (all && words.All(Generic.Contains))
        {
            // «выключи все устройства» — каждое устройство целиком (без отдельных каналов) и без групп (они повторяют устройства)
            var whole = pool.Where(t => t.Channel == null && !t.IsGroup).ToList();
            return new HomeMatch(whole, Array.Empty<EWeLinkTarget>());
        }
        List<string> said = words.Where(w => !Generic.Contains(w)).Select(Translit).ToList();
        if (said.Count == 0) return HomeMatch.None;

        var scored = new List<(EWeLinkTarget t, int score)>();
        foreach (EWeLinkTarget t in pool)
        {
            List<string> name = Words(t.Name).Select(Translit).ToList();
            if (name.Count == 0) continue;
            int saidHit = said.Count(s => name.Any(n => Similar(s, n)));
            int nameHit = name.Count(n => said.Any(s => Similar(s, n)));
            if (saidHit == 0) continue;
            bool saidCovered = saidHit == said.Count;
            bool nameCovered = nameHit == name.Count;
            if (!saidCovered && !nameCovered) continue;
            int score = (saidCovered && nameCovered ? 300 : nameCovered ? 200 : 100) + nameHit * 10 - name.Count;
            scored.Add((t, score));
        }
        if (scored.Count == 0) return HomeMatch.None;
        int best = scored.Max(s => s.score);
        var top = scored.Where(s => s.score == best).Select(s => s.t).ToList();
        if (all)
        {
            // «весь свет» — все подходящие, но канал не дублирует своё устройство
            var picked = scored.Where(s => s.score >= 100).Select(s => s.t).ToList();
            picked.RemoveAll(c => c.Channel != null && picked.Any(p => p.Channel == null && p.DeviceId == c.DeviceId));
            return new HomeMatch(picked, Array.Empty<EWeLinkTarget>());
        }
        if (top.Count == 1) return new HomeMatch(top, Array.Empty<EWeLinkTarget>());
        // всё устройство и его каналы — значит, всё устройство
        if (top.Select(t => t.DeviceId).Distinct().Count() == 1 && top.FirstOrDefault(t => t.Channel == null) is { } whole1)
            return new HomeMatch(new[] { whole1 }, Array.Empty<EWeLinkTarget>());
        return new HomeMatch(Array.Empty<EWeLinkTarget>(), top);
    }

    // ---------- ответы ----------

    public static string Done(IReadOnlyList<EWeLinkTarget> changed, bool on, IReadOnlyList<(EWeLinkTarget t, string error)> failed)
    {
        var parts = new List<string>();
        if (changed.Count == 1) parts.Add($"«{changed[0].Name}» — {(on ? "включено" : "выключено")}, сэр.");
        else if (changed.Count > 1) parts.Add($"{(on ? "Включено" : "Выключено")}, сэр: {string.Join(", ", changed.Select(c => c.Name))}.");
        foreach ((EWeLinkTarget t, string error) in failed)
            parts.Add($"«{t.Name}»: {error}.");
        return parts.Count == 0 ? "Нечего переключать, сэр." : string.Join(" ", parts);
    }

    public static string Which(IReadOnlyList<EWeLinkTarget> options) =>
        "Какое именно, сэр: " + string.Join(", ", options.Take(6).Select(o => o.Name)) + "?";

    public static string State(EWeLinkTarget t)
    {
        if (!t.Online && !t.IsGroup) return $"«{t.Name}» не в сети, сэр.";
        var parts = new List<string>();
        if (t.On is { } on) parts.Add(on ? "включено" : "выключено");
        if (t.Reading != null) parts.Add(t.Reading);
        return parts.Count == 0 ? $"«{t.Name}» в сети, сэр." : $"«{t.Name}»: {string.Join(", ", parts)}.";
    }

    /// <summary>Сводка: что включено, что не в сети, показания датчиков.</summary>
    public static string Summary(IReadOnlyList<EWeLinkTarget> targets)
    {
        if (targets.Count == 0) return "В аккаунте eWeLink нет устройств, сэр.";
        // многоканальное устройство — по каналам, иначе целиком
        var shown = targets.Where(t => !(t.Channel == null && t.ChannelCount > 1 && targets.Any(c => c.DeviceId == t.DeviceId && c.Channel != null)))
            .Where(t => !t.IsGroup).ToList();
        var on = shown.Where(t => t.Online && t.On == true).Select(t => t.Name).ToList();
        var offline = shown.Where(t => !t.Online).Select(t => t.Name).Distinct().ToList();
        var sensors = shown.Where(t => t.Online && t.Reading != null).Select(t => $"{t.Name}: {t.Reading}").ToList();
        var parts = new List<string> { on.Count == 0 ? "Всё выключено" : "Включено: " + string.Join(", ", on) };
        if (sensors.Count > 0) parts.Add(string.Join("; ", sensors));
        if (offline.Count > 0) parts.Add("Не в сети: " + string.Join(", ", offline));
        return string.Join(". ", parts) + ".";
    }

    // ---------- слова ----------

    public static string Normalize(string s)
    {
        string t = (s ?? "").ToLowerInvariant().Replace('ё', 'е');
        t = Regex.Replace(t, @"[^\w\s]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    private static List<string> Words(string s) =>
        Normalize(s).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !Stop.Contains(w))
            .Select(w => Numbers.TryGetValue(w, out string? d) ? d : w)
            .ToList();

    /// <summary>Одно слово в разных падежах или в латинице: общее начало, окончание — до двух букв.</summary>
    public static bool Similar(string a, string b)
    {
        if (a == b) return true;
        int min = Math.Min(a.Length, b.Length);
        if (min < 3) return false;
        int cp = 0;
        while (cp < min && a[cp] == b[cp]) cp++;
        return cp >= Math.Max(3, min - 2);
    }

    private static readonly Dictionary<char, string> Lat = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
        ['й'] = "i", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s",
        ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "c", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sh", ['ъ'] = "",
        ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
    };

    /// <summary>Кириллица → латиница, а латиница упрощается так же (kh → h, w → v): «лампа» и «lamp» совпадут.</summary>
    public static string Translit(string word)
    {
        var sb = new StringBuilder(word.Length + 4);
        foreach (char c in word) sb.Append(Lat.TryGetValue(c, out string? l) ? l : c.ToString());
        return sb.ToString().Replace("kh", "h").Replace("w", "v").Replace("ck", "k").Replace("x", "ks").Replace("q", "k");
    }
}
