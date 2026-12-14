using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CapsulDock.Services;

/// <summary>
/// Подбор результатов быстрого поиска (Alt+Пробел): насколько название подходит к запросу, вопрос ли это,
/// и запрос, набранный не в той раскладке («ntktuhfv» → «телеграм»). Чистая логика, проверяется тестами.
/// </summary>
public static class QuickSearch
{
    private const string En = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`";
    private const string Ru = "йцукенгшщзхъфывапролджэячсмитьбюё";

    /// <summary>Тот же текст в другой раскладке (ru ↔ en), если он целиком набран в одной из них.</summary>
    public static string? SwapLayout(string text)
    {
        string t = text.ToLowerInvariant();
        if (t.Length < 2) return null;
        bool allEn = t.All(c => En.Contains(c) || c == ' ');
        bool allRu = t.All(c => Ru.Contains(c) || c == ' ');
        if (allEn == allRu) return null;
        var sb = new StringBuilder(t.Length);
        foreach (char c in t)
        {
            if (c == ' ') { sb.Append(c); continue; }
            sb.Append(allEn ? Ru[En.IndexOf(c)] : En[Ru.IndexOf(c)]);
        }
        return sb.ToString();
    }

    private static readonly Dictionary<char, string> Translit = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "e", ['ж'] = "zh", ['з'] = "z",
        ['и'] = "i", ['й'] = "i", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r",
        ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "c", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sh",
        ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "u", ['я'] = "a",
        ['ä'] = "a", ['ö'] = "o", ['ü'] = "u", ['ß'] = "ss",
    };

    /// <summary>Для сравнения: нижний регистр, кириллица и умляуты — латиницей, без знаков; «ск»/«c»/«k» не различаем.</summary>
    public static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s.ToLowerInvariant())
        {
            if (Translit.TryGetValue(ch, out string? lat)) sb.Append(lat);
            else if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else sb.Append(' ');
        }
        string f = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        // «телеграм» → telegram, «скайп» → skaip ~ skype: c/k/q, y/i, w/v, ph/f — одинаково
        f = f.Replace("ph", "f").Replace("ea", "i").Replace("ee", "i").Replace('c', 'k').Replace('q', 'k').Replace('y', 'i').Replace('w', 'v').Replace("kk", "k");
        return f;
    }

    /// <summary>
    /// Насколько название подходит: 0 — не подходит; больше — лучше. Начало названия важнее начала слова,
    /// начало слова важнее вхождения; первые буквы слов («vs» → Visual Studio) — в конце.
    /// </summary>
    public static int Score(string query, string name)
    {
        string q = Fold(query), n = Fold(name);
        if (q.Length == 0 || n.Length == 0) return 0;
        if (n == q) return 100;
        if (n.StartsWith(q, StringComparison.Ordinal)) return 90 - Math.Min(20, n.Length - q.Length);
        string[] words = n.Split(' ');
        if (words.Any(w => w.StartsWith(q, StringComparison.Ordinal))) return 70;
        // все слова запроса — начала слов названия («vis stu»)
        string[] qw = q.Split(' ');
        if (qw.Length > 1 && qw.All(x => words.Any(w => w.StartsWith(x, StringComparison.Ordinal)))) return 65;
        if (q.Length >= 3 && n.Contains(q, StringComparison.Ordinal)) return 50;
        string initials = new(words.Where(w => w.Length > 0).Select(w => w[0]).ToArray());
        if (q.Length >= 2 && !q.Contains(' ') && initials.StartsWith(q, StringComparison.Ordinal)) return 40;
        return 0;
    }

    private static readonly Regex QuestionWords = new(
        @"^(что|чем|чего|как|какой|какая|какое|какие|каков|почему|зачем|кто|кого|где|куда|откуда|когда|сколько|можно ли|правда ли|объясни|расскажи|переведи|придумай|напиши|" +
        @"was|wie|warum|wieso|weshalb|wer|wo|wohin|woher|wann|welche\w*|wieviel\w*|kann|erkläre|übersetze|" +
        @"what|how|why|who|where|when|which|can|is|are|does|do|explain|translate)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Похоже на вопрос к помощнику: знак вопроса или вопросительное слово в начале.</summary>
    public static bool IsQuestion(string text)
    {
        string t = text.Trim();
        if (t.Length < 3) return false;
        return t.EndsWith('?') || (t.Contains(' ') && QuestionWords.IsMatch(t));
    }
}
