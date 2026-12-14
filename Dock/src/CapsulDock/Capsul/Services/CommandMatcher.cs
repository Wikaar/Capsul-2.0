using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WikarIsland.Services;

/// <summary>Своя команда помощника: фразы, что сделать и что ответить. Хранится в commands.json.</summary>
public sealed class UserCommand
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    /// <summary>Название для списка («Открыть почту»).</summary>
    public string Name { get; set; } = "";
    /// <summary>Фразы-триггеры. «*» в конце — дальше любые слова, они подставляются вместо {текст}.</summary>
    public List<string> Phrases { get; set; } = new();
    /// <summary>phrase — сказать помощнику другие фразы (по строке), open — открыть программу/файл/папку, url — сайт,
    /// powershell — выполнить команду, say — только ответить.</summary>
    public string Action { get; set; } = "phrase";
    public string Value { get; set; } = "";
    /// <summary>Что сказать после (пусто — короткое подтверждение или итог команды).</summary>
    public string Reply { get; set; } = "";
    /// <summary>Капсулка выучила сама: команда не распозналась, а переформулировка сработала («мои слова → действие»).</summary>
    public bool Learned { get; set; }
}

/// <summary>Все свои команды и выключенные встроенные группы — файл %AppData%\CapsulDock\Capsul\commands.json.</summary>
public sealed class CommandsFile
{
    public List<UserCommand> Commands { get; set; } = new();
    /// <summary>Выключенные встроенные группы (music, video, radio…).</summary>
    public List<string> DisabledGroups { get; set; } = new();
}

/// <summary>Сопоставление сказанного с фразами своих команд — чистая логика, проверяется тестами.</summary>
public static class CommandMatcher
{
    /// <summary>Как HandleAsync готовит фразу: нижний регистр, ё → е, без знаков препинания и лишних пробелов.</summary>
    public static string Normalize(string s)
    {
        string t = (s ?? "").ToLowerInvariant().Replace('ё', 'е');
        t = Regex.Replace(t, @"[^\w\s*]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>
    /// Подходит ли фраза: точное совпадение или «шаблон *» — начало совпало, остаток — {текст}.
    /// Возвращает остаток ("" для точного совпадения) или null.
    /// </summary>
    public static string? Match(string phrase, string spoken)
    {
        string p = Normalize(phrase);
        string t = Normalize(spoken);
        if (p.Length == 0 || t.Length == 0) return null;
        if (p.EndsWith('*'))
        {
            string head = p.TrimEnd('*').Trim();
            if (head.Length == 0) return null;
            if (t == head) return "";
            return t.StartsWith(head + " ", StringComparison.Ordinal) ? t[(head.Length + 1)..].Trim() : null;
        }
        return p == t ? "" : null;
    }

    /// <summary>Первая включённая команда, чья фраза подошла (точные совпадения важнее шаблонов).</summary>
    public static (UserCommand cmd, string rest)? Find(IEnumerable<UserCommand> commands, string spoken)
    {
        (UserCommand, string)? wildcard = null;
        foreach (UserCommand c in commands.Where(c => c.Enabled))
            foreach (string phrase in c.Phrases)
            {
                string? rest = Match(phrase, spoken);
                if (rest == null) continue;
                if (!phrase.TrimEnd().EndsWith('*')) return (c, rest);
                wildcard ??= (c, rest);
            }
        return wildcard;
    }

    /// <summary>Подставить {текст} (и {text}) в значение команды.</summary>
    public static string Fill(string value, string rest) =>
        value.Replace("{текст}", rest, StringComparison.OrdinalIgnoreCase).Replace("{text}", rest, StringComparison.OrdinalIgnoreCase);
}
