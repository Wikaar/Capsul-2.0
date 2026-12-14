using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WikarIsland.Services.Habits;

/// <summary>Ответ на подсказку привычки.</summary>
public enum HabitAnswerKind { Accept, Decline, Partial, Disable }

public sealed record HabitAnswer(HabitAnswerKind Kind, IReadOnlyList<string> Apps);

/// <summary>
/// Фразы подсказок привычек и разбор ответов — чистая логика (покрыта тестами).
/// «Сэр, пятница, вечер. Запустить Valheim и Discord?» → «да» / «нет» / «только Discord» / «не предлагай больше».
/// </summary>
public static partial class HabitPhrases
{
    [GeneratedRegex(@"^(?:нет\s+)?(?:больше\s+)?(?:не\s+предлагай|не\s+надо\s+предлагать|хватит\s+предлагать|перестань\s+предлагать|не\s+спрашивай\s+(?:больше|об\s+этом))\b")]
    private static partial Regex DisableRegex();

    [GeneratedRegex(@"^(?:нет|не сейчас|не надо|не нужно|не хочу|потом|позже|отмена|не стоит|неа|ни за что)\b")]
    private static partial Regex DeclineRegex();

    [GeneratedRegex(@"^(?:да|давай|давайте|запускай|запусти|запускайте|конечно|ага|угу|можно|го|поехали|включай|открывай|так точно|ок|окей)\b")]
    private static partial Regex AcceptRegex();

    [GeneratedRegex(@"^(?:(?:да|давай|нет)[,\s]+)?(?:только|лишь|одн\w*)\s+(.+)$|^(.+?)\s+только$")]
    private static partial Regex PartialRegex();

    [GeneratedRegex(@"^(?:что|чем)\s+я\s+(?:обычно|как правило|всегда)\s+(?:делаю|занимаюсь|запускаю|открываю)(?:\s+в\s+это\s+время|\s+сейчас|\s+в\s+такое\s+время)?$")]
    private static partial Regex UsualRegex();

    [GeneratedRegex(@"^(?:больше\s+)?не\s+предлагай(?:\s+мне)?(?:\s+это|\s+этого)?(?:\s+больше)?$")]
    private static partial Regex StopSuggestingRegex();

    public static string Normalize(string s)
    {
        string t = (s ?? "").ToLowerInvariant().Replace('ё', 'е');
        t = Regex.Replace(t, @"[^\w\s]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>«что я обычно делаю в это время?»</summary>
    public static bool IsUsualQuestion(string text) => UsualRegex().IsMatch(Normalize(text));

    /// <summary>«не предлагай мне это больше» — без активной подсказки отключает последнюю показанную.</summary>
    public static bool IsStopSuggesting(string text) => StopSuggestingRegex().IsMatch(Normalize(text));

    /// <summary>Разобрать ответ на подсказку. null — это не ответ, а новая команда.</summary>
    public static HabitAnswer? ParseAnswer(string text, IReadOnlyList<string> apps)
    {
        string t = Normalize(text);
        if (t.Length == 0) return null;
        if (DisableRegex().IsMatch(t)) return new HabitAnswer(HabitAnswerKind.Disable, Array.Empty<string>());
        Match m = PartialRegex().Match(t);
        if (m.Success)
        {
            string rest = m.Groups[1].Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : m.Groups[2].Value;
            List<string> picked = PickApps(rest, apps);
            if (picked.Count > 0) return new HabitAnswer(HabitAnswerKind.Partial, picked);
        }
        if (DeclineRegex().IsMatch(t)) return new HabitAnswer(HabitAnswerKind.Decline, Array.Empty<string>());
        if (AcceptRegex().IsMatch(t))
        {
            // «давай Discord» — тоже частичный запуск, если назвали программу из предложенных
            string after = AcceptRegex().Replace(t, "").Trim();
            List<string> named = after.Length > 0 ? PickApps(after, apps) : new List<string>();
            return named.Count > 0 && named.Count < apps.Count
                ? new HabitAnswer(HabitAnswerKind.Partial, named)
                : new HabitAnswer(HabitAnswerKind.Accept, apps.ToList());
        }
        return null;
    }

    /// <summary>Какие из предложенных программ названы в ответе («дискорд и стим» → Discord, Steam).</summary>
    public static List<string> PickApps(string spoken, IReadOnlyList<string> apps)
    {
        string[] words = Normalize(spoken).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("и" or "а" or "еще" or "тоже" or "запусти" or "открой" or "включи")).ToArray();
        var picked = new List<string>();
        foreach (string app in apps)
        {
            string a = Latin(app);
            if (a.Length == 0) continue;
            // название может быть из нескольких слов — сравниваем и с парами слов подряд
            var candidates = words.Select(Latin).ToList();
            for (int i = 0; i + 1 < words.Length; i++) candidates.Add(Latin(words[i] + words[i + 1]));
            if (candidates.Any(c => Similar(c, a))) picked.Add(app);
        }
        return picked;
    }

    /// <summary>Похожи ли слово и название (после транслита): совпадает начало или почти всё слово.</summary>
    public static bool Similar(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2) return false;
        if (a == b) return true;
        int n = Math.Min(4, Math.Min(a.Length, b.Length));
        if (n >= 4 && a[..n] == b[..n]) return true;
        int d = Levenshtein(a, b);
        return 1 - (double)d / Math.Max(a.Length, b.Length) >= 0.7;
    }

    /// <summary>Нижний регистр, кириллица → латиница, только буквы и цифры, похожие звуки сглажены.</summary>
    public static string Latin(string s)
    {
        var sb = new StringBuilder();
        foreach (char ch in (s ?? "").ToLowerInvariant())
        {
            sb.Append(ch switch
            {
                'а' => "a", 'б' => "b", 'в' => "v", 'г' => "g", 'д' => "d", 'е' or 'ё' or 'э' => "e", 'ж' => "zh", 'з' => "z",
                'и' or 'й' or 'ы' => "i", 'к' => "k", 'л' => "l", 'м' => "m", 'н' => "n", 'о' => "o", 'п' => "p", 'р' => "r",
                'с' => "s", 'т' => "t", 'у' => "u", 'ф' => "f", 'х' => "h", 'ц' => "c", 'ч' => "ch", 'ш' => "sh", 'щ' => "sh",
                'ю' => "u", 'я' => "a", 'ь' or 'ъ' => "",
                'y' => "i", 'w' => "v", 'q' => "k", 'x' => "ks", 'j' => "zh",
                _ when char.IsLetterOrDigit(ch) => ch.ToString(),
                _ => "",
            });
        }
        string r = sb.ToString();
        r = r.Replace("ck", "k").Replace("ph", "f").Replace("th", "t").Replace("ee", "i").Replace("oo", "u");
        r = r.Replace("c", "k");
        return r;
    }

    private static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    /// <summary>«Valheim», «Valheim и Discord», «Valheim, Steam и Discord».</summary>
    public static string JoinApps(IReadOnlyList<string> apps) => apps.Count switch
    {
        0 => "",
        1 => apps[0],
        _ => string.Join(", ", apps.Take(apps.Count - 1)) + " и " + apps[^1],
    };

    /// <summary>Заголовок карточки и вопрос: «Пятница, вечер» + «Запустить Valheim и Discord?».</summary>
    public static (string title, string question) Card(HabitPattern p, IReadOnlyList<string> apps)
    {
        if (p.Type == "chain")
            return ($"После {p.After}", $"Запустить {JoinApps(apps)}?");
        return (HabitAnalyzer.DayTitle(p.Day, p.Slot), $"Запустить {JoinApps(apps)}?");
    }

    /// <summary>Что сказать голосом: «Сэр, пятница, вечер. Запустить Valheim и Discord?» («Сэр» потом заменится на обращение).</summary>
    public static string Spoken(HabitPattern p, IReadOnlyList<string> apps)
    {
        (string title, string question) = Card(p, apps);
        if (p.Type == "chain")
            return $"Сэр, после {p.After} вы обычно открываете {JoinApps(apps)}. Запустить?";
        return $"Сэр, {char.ToLowerInvariant(title[0])}{title[1..]}. {question}";
    }

    /// <summary>Ответ на «что я обычно делаю в это время?».</summary>
    public static string Usual(IReadOnlyList<HabitPattern> timeNow, IReadOnlyList<HabitPattern> voiceNow, Func<string, string> display)
    {
        var parts = new List<string>();
        if (timeNow.Count > 0)
        {
            HabitPattern p = timeNow[0];
            parts.Add($"Обычно {HabitAnalyzer.DayWhen(p.Day, p.Slot)} вы запускаете {JoinApps(p.Apps.Select(display).ToList())}");
        }
        if (voiceNow.Count > 0)
        {
            string cmds = string.Join(", ", voiceNow.Take(2).Select(v => $"«{v.Apps[0]}»"));
            parts.Add(timeNow.Count > 0 ? $"и часто говорите мне {cmds}" : $"Обычно в это время вы говорите мне {cmds}");
        }
        if (parts.Count == 0) return "Пока не заметил устойчивых привычек на это время, сэр.";
        return string.Join(" ", parts) + ", сэр.";
    }
}
