using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WikarIsland.Services.Learning;

/// <summary>Выученное правило: когда (слова-триггер) и что делать. Хранится строкой «- когда …: …» в «Память/Правила.md».</summary>
public sealed record LearnedRule(string When, string Do)
{
    public string Line => When.Length > 0 ? $"Когда «{When}» — {Do}" : Do;
}

/// <summary>
/// Обучение в общении — чистая логика (покрыта тестами): поправки, «не понял» и переформулировка, просьбы «короче/подробнее»,
/// выбор правил, подходящих к команде.
/// </summary>
public static partial class LearningRules
{
    [GeneratedRegex(@"^(?:нет|не|не так|не то|неправильно|неверно|опять не то)?[\s,]*(?:я\s+)?(?:же\s+)?(?:имел|имела|имею|хотел|хотела)\s+в\s+виду\b|^(?:нет|не то|не так)[\s,]+(?:а\s+)?(?:надо|нужно|я\s+просил|я\s+просила)\b|делай\s+(?:по\s*-?\s*другому|иначе|по\s+другому)|в\s+следующий\s+раз\s+(?:делай|открывай|включай|запускай|отвечай|говори)|(?:впредь|всегда)\s+(?:делай|открывай|включай|запускай|отвечай|говори)\b|никогда\s+(?:не\s+)?(?:делай|открывай|включай|запускай|говори)\b|не\s+так\s+делай|^не\s+то[\s,]")]
    private static partial Regex CorrectionRegex();

    [GeneratedRegex(@"не понял|не поняла|не расслышал|не расслышала|не получилось|не вышло|не нашел|не нашла|нет такого|нет такой|не знаю так|не могу найти|не удалось|не смог|не смогла|что именно|уточните|повторите|я ничего не сделал")]
    private static partial Regex FailureRegex();

    [GeneratedRegex(@"^(?:короче|покороче|кратко|коротко|а короче|еще короче)$|отвечай\s+(?:коротко|кратко|короче|покороче)|(?:слишком|очень)\s+(?:длинно|много\s+слов|долго)|говори\s+(?:короче|меньше)|хватит\s+(?:болтать|болтовни)")]
    private static partial Regex ShorterRegex();

    [GeneratedRegex(@"^(?:подробнее|поподробнее|а подробнее|подробно)$|отвечай\s+(?:подробно|подробнее|развернуто)|(?:расскажи|объясни)\s+(?:мне\s+)?(?:подробнее|поподробнее|подробно|развернуто)|слишком\s+(?:коротко|кратко)")]
    private static partial Regex LongerRegex();

    public static string Normalize(string s)
    {
        string t = (s ?? "").ToLowerInvariant().Replace('ё', 'е');
        t = Regex.Replace(t, @"[^\w\s\-]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>«нет, я имел в виду…», «делай по-другому», «в следующий раз открывай…».</summary>
    public static bool IsCorrection(string text) => CorrectionRegex().IsMatch(Normalize(text));

    /// <summary>Ответ помощника означает, что команда не распозналась или не выполнилась.</summary>
    public static bool IsFailureReply(string reply) => FailureRegex().IsMatch(Normalize(reply));

    /// <summary>-1 — «короче», +1 — «подробнее», 0 — ни то ни другое.</summary>
    public static int StyleVote(string text)
    {
        string t = Normalize(text);
        if (ShorterRegex().IsMatch(t)) return -1;
        if (LongerRegex().IsMatch(t)) return 1;
        return 0;
    }

    /// <summary>Стиль ответов по накопленным просьбам: −5..5. Строка для мозга или пусто, пока перевес меньше двух.</summary>
    public static string StyleRule(int score) => score switch
    {
        <= -2 => "Пользователь не раз просил отвечать короче: отвечай одной короткой фразой, без вступлений. ",
        >= 2 => "Пользователь не раз просил подробнее: на вопросы отвечай развёрнуто, 3–5 предложений (действия по-прежнему подтверждай коротко). ",
        _ => "",
    };

    public static int AddVote(int score, int vote) => Math.Clamp(score + vote, -5, 5);

    /// <summary>
    /// Стоит ли разбирать пару «не распозналось → переформулировал»: обе фразы короткие (до 8 слов), разные,
    /// вторая сработала, между ними не больше 90 секунд.
    /// </summary>
    public static bool IsRephraseCandidate(string failed, string failedReply, string next, string nextReply, TimeSpan gap)
    {
        if (gap > TimeSpan.FromSeconds(90) || gap < TimeSpan.Zero) return false;
        string a = Normalize(failed), b = Normalize(next);
        if (a.Length < 3 || b.Length < 3 || a == b) return false;
        if (Words(a) > 8 || Words(b) > 8) return false;
        if (!IsFailureReply(failedReply) || IsFailureReply(nextReply)) return false;
        if (IsCorrection(b)) return false; // поправка — это отдельный случай
        return true;
    }

    private static int Words(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>Основы слов (первые 5 букв) без служебных — для поиска похожих команд.</summary>
    public static HashSet<string> Stems(string s) =>
        Normalize(s).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 3 && !Stop.Contains(w))
            .Select(w => w.Length > 5 ? w[..5] : w)
            .ToHashSet();

    private static readonly HashSet<string> Stop = new()
    {
        "что", "это", "как", "так", "мне", "меня", "мой", "моя", "мое", "мои", "для", "при", "про", "или", "уже", "еще",
        "пожалуйста", "когда", "надо", "нужно", "капсулка", "капсула",
    };

    /// <summary>
    /// Правила, которые относятся к команде: общих основ слов с «когда» правила не меньше половины (минимум одна).
    /// Правила без «когда» (общие) подходят всегда. Не больше max, свежие (в конце списка) важнее.
    /// Без команды (живой разговор Gemini строит подсказку заранее) — просто последние max правил.
    /// </summary>
    public static List<LearnedRule> Relevant(IReadOnlyList<LearnedRule> rules, string utterance, int max = 5)
    {
        if (string.IsNullOrWhiteSpace(utterance)) return rules.Reverse().Take(max).Reverse().ToList();
        HashSet<string> u = Stems(utterance);
        var picked = new List<LearnedRule>();
        foreach (LearnedRule r in rules.Reverse())
        {
            if (picked.Count >= max) break;
            HashSet<string> w = Stems(r.When);
            if (w.Count == 0) { picked.Add(r); continue; }
            int common = w.Count(u.Contains);
            if (common >= Math.Max(1, (int)Math.Ceiling(w.Count / 2.0))) picked.Add(r);
        }
        picked.Reverse();
        return picked;
    }

    /// <summary>Строка файла правил → правило: «Когда «включи музыку» — включай Яндекс Музыку» или просто текст.</summary>
    public static LearnedRule? ParseLine(string line)
    {
        string l = line.Trim();
        if (l.StartsWith("- ", StringComparison.Ordinal) || l.StartsWith("* ", StringComparison.Ordinal)) l = l[2..].Trim();
        l = Regex.Replace(l, @"\s*\(\d{2}\.\d{2}\.\d{4}\)\s*$", "").Trim();
        if (l.Length == 0) return null;
        Match m = Regex.Match(l, @"^Когда\s+«(.+?)»\s+[—-]\s+(.+)$");
        return m.Success ? new LearnedRule(m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim()) : new LearnedRule("", l);
    }

    /// <summary>Похоже ли новое правило на уже известное (те же основы слов) — тогда не дублируем.</summary>
    public static bool SameRule(LearnedRule a, LearnedRule b)
    {
        HashSet<string> x = Stems(a.When + " " + a.Do), y = Stems(b.When + " " + b.Do);
        if (x.Count == 0 || y.Count == 0) return false;
        int common = x.Count(y.Contains);
        return common >= (int)Math.Ceiling(Math.Min(x.Count, y.Count) * 0.8);
    }

    /// <summary>
    /// Сводка контекста для мозга: «Сейчас открыто: Chrome, Discord. Обычно в это время: Valheim.» Не длиннее maxChars;
    /// пусто, если сказать нечего.
    /// </summary>
    public static string ContextLine(IReadOnlyList<string> open, IReadOnlyList<string> usual, IReadOnlyList<string> usualVoice, int maxChars = 300)
    {
        var parts = new List<string>();
        if (open.Count > 0) parts.Add("Сейчас открыто: " + string.Join(", ", open.Take(6)) + ".");
        if (usual.Count > 0) parts.Add("Обычно в это время пользователь запускает: " + string.Join(", ", usual.Take(4)) + ".");
        if (usualVoice.Count > 0) parts.Add("Часто просит в это время: " + string.Join("; ", usualVoice.Take(2).Select(v => $"«{v}»")) + ".");
        if (parts.Count == 0) return "";
        string line = "Контекст (только для понимания, не пересказывай): " + string.Join(" ", parts);
        return line.Length > maxChars ? line[..maxChars].TrimEnd() + "…" : line;
    }
}
