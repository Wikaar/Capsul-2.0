using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WikarIsland.Services;

/// <summary>
/// Имя голосового помощника — оно же слово-активатор. По умолчанию «Капсулка» (и Капсуль, Капсула, Капс, Capsule).
/// Своё имя («Джарвис», «Алиса») превращается в шаблон, терпимый к распознаванию: буквы можно разорвать пробелом
/// («джар вис»), окончание любое («Алису», «Алисе»), плюс латиница — для немецкого распознавания и Whisper.
/// Без зависимостей от программы — проверяется тестами.
/// </summary>
public static class AssistantName
{
    public const string Default = "Капсулка";

    /// <summary>Встроенное имя: Капсулка, Капсуль, Капсула, Капс; Whisper иногда пишет Capsule, Kapsulka, Kapsel.</summary>
    public const string BuiltInPattern = @"к[ао][пб]\s?сул\w*|(?<!\w)капс(?!\w)|(?<!\w)capsul\w*|(?<!\w)kapsul\w*|(?<!\w)kapsel\w*";

    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static Regex _wake = new(BuiltInPattern, Opt);
    private static Regex _leading = Leading(BuiltInPattern);
    private static Regex _edges = Edges(BuiltInPattern);

    /// <summary>Как зовут помощника (для подсказки мозгу и подписей).</summary>
    public static string Name { get; private set; } = Default;

    /// <summary>Своё имя задано (не «Капсулка»).</summary>
    public static bool IsCustom { get; private set; }

    /// <summary>Слово-активатор в распознанной речи.</summary>
    public static Regex Wake => _wake;

    // Conversational matching can be fuzzy. Only an exact address may start a session.
    public static Regex Address { get; private set; } = AddressFor(Default);
    public static Regex AddressFor(string? name)
    {
        string value = string.IsNullOrWhiteSpace(name) ? Default : name.Trim();
        string words = string.Join(@"\s+", Regex.Split(value, @"\s+").Select(Regex.Escape));
        return new Regex(@"^\s*" + words + @"(?=$|[\s,.:;!?…—])", Opt);
    }

    /// <summary>Имя в начале команды с запятой или точкой после него: «Джарвис, открой …».</summary>
    public static Regex LeadingName => _leading;

    /// <summary>Имя в начале или в конце короткой фразы («Засыпай, Джарвис»).</summary>
    public static Regex EdgeName => _edges;

    /// <summary>
    /// Задать имя. keepBuiltIn — откликаться и на «Капсулка» (на случай, если офлайн-распознавание своё имя не слышит).
    /// </summary>
    public static void Configure(string? name, bool keepBuiltIn)
    {
        string n = (name ?? "").Trim();
        string pattern = Pattern(n, keepBuiltIn);
        IsCustom = n.Length > 0 && !IsBuiltInName(n);
        Name = n.Length == 0 ? Default : n;
        Address = AddressFor(Name);
        _wake = new Regex(pattern, Opt);
        _leading = Leading(pattern);
        _edges = Edges(pattern);
    }

    /// <summary>Шаблон слова-активатора для имени (пустое или встроенное — стандартный).</summary>
    public static string Pattern(string? name, bool keepBuiltIn)
    {
        string n = (name ?? "").Trim();
        if (n.Length == 0 || IsBuiltInName(n)) return BuiltInPattern;
        var parts = new List<string>();
        foreach (string variant in Variants(n))
        {
            string p = WordPattern(variant);
            if (p.Length > 0 && !parts.Contains(p)) parts.Add(p);
        }
        if (parts.Count == 0) return BuiltInPattern;
        if (keepBuiltIn) parts.Add(BuiltInPattern);
        return string.Join("|", parts);
    }

    /// <summary>Имя — одно из встроенных («Капсулка», «Капс», «Capsule»).</summary>
    public static bool IsBuiltInName(string name) =>
        Regex.IsMatch(Normalize(name), "^(?:" + BuiltInPattern + ")$", Opt);

    /// <summary>Нижний регистр, ё → е, только буквы, цифры и пробелы.</summary>
    public static string Normalize(string s)
    {
        string t = s.ToLowerInvariant().Replace('ё', 'е');
        t = Regex.Replace(t, @"[^\p{L}\p{Nd}\s]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>Как имя могут записать распознаватели: как введено и латиницей (или кириллицей, если введено латиницей).</summary>
    private static IEnumerable<string> Variants(string name)
    {
        string n = Normalize(name);
        if (n.Length == 0) yield break;
        yield return n;
        bool cyr = n.Any(c => c is >= 'а' and <= 'я');
        bool lat = n.Any(c => c is >= 'a' and <= 'z');
        if (cyr) yield return ToLatin(n);
        if (lat && !cyr) yield return ToCyrillic(n);
    }

    /// <summary>
    /// Шаблон одного написания: каждое слово имени — основа (без конечной гласной) с любым окончанием,
    /// длинную основу распознавание может разорвать пробелом. Короткие имена (до 3 букв) — только целым словом.
    /// </summary>
    private static string WordPattern(string normalized)
    {
        string[] words = normalized.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "";
        var sb = new StringBuilder(@"(?<!\w)");
        for (int w = 0; w < words.Length; w++)
        {
            string word = words[w];
            bool last = w == words.Length - 1;
            if (w > 0) sb.Append(@"\s+");
            if (word.Length <= 3)
            {
                sb.Append(Regex.Escape(word));
                if (last) sb.Append(@"(?!\w)");
                continue;
            }
            string stem = Stem(word);
            bool split = stem.Length >= 6; // короткую основу не рвём: «а лис…» — это не «Алиса»
            for (int i = 0; i < stem.Length; i++)
            {
                if (i > 0 && split) sb.Append(@"\s?");
                sb.Append(Regex.Escape(stem[i].ToString()));
            }
            sb.Append(@"\w*");
        }
        return sb.ToString();
    }

    /// <summary>Основа слова: без конечных гласных и мягкого знака (Алиса → алис, Ева-Мария → …), но не короче 3 букв.</summary>
    public static string Stem(string word)
    {
        const string soft = "аяоеиыуюэйьaeiouy";
        string s = word;
        while (s.Length > 3 && soft.Contains(s[^1])) s = s[..^1];
        return s;
    }

    private static readonly Dictionary<char, string> Lat = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ж'] = "zh", ['з'] = "z",
        ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p",
        ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch",
        ['ш'] = "sh", ['щ'] = "sch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
    };

    public static string ToLatin(string s)
    {
        // «дж» в именах — английское J (Джарвис → Jarvis)
        string t = s.Replace("дж", "j");
        var sb = new StringBuilder();
        foreach (char c in t) sb.Append(Lat.TryGetValue(c, out string? l) ? l : c.ToString());
        return sb.ToString();
    }

    public static string ToCyrillic(string s)
    {
        string t = s;
        foreach ((string from, string to) in new[]
                 {
                     ("sch", "щ"), ("sh", "ш"), ("ch", "ч"), ("zh", "ж"), ("ts", "ц"), ("ya", "я"), ("yu", "ю"),
                     ("j", "дж"), ("w", "в"), ("x", "кс"), ("q", "к"), ("c", "к"),
                 })
            t = t.Replace(from, to);
        var back = Lat.Where(p => p.Value.Length == 1).GroupBy(p => p.Value[0]).ToDictionary(g => g.Key, g => g.First().Key);
        var sb = new StringBuilder();
        foreach (char c in t) sb.Append(back.TryGetValue(c, out char k) ? k : c);
        return sb.ToString();
    }

    private static Regex Leading(string pattern) => new(@"^(?:" + pattern + @")[\s,.:!\-]*", Opt);

    private static Regex Edges(string pattern) => new(@"^(?:" + pattern + @")(?: |$)|(?: |^)(?:" + pattern + @")$", Opt);
}
