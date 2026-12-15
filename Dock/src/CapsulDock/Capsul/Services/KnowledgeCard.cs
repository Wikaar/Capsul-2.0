using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WikarIsland.Services;

/// <summary>Карточка знаний «кто такой / что такое …» для Капс-экрана.</summary>
public sealed record KnowledgeCard(string Title, string Description, string Extract, string? ImageUrl, string? PageUrl)
{
    /// <summary>Ответы на уточнения («а когда он умер?») — строками под описанием.</summary>
    public List<string> FollowUps { get; } = new();
}

/// <summary>Разбор ответов Википедии и подготовка текста для голоса — чистая логика без WPF.</summary>
public static class KnowledgeCardParser
{
    private const int MaxOriginalWidth = 1200;

    /// <summary>JSON ответа /api/rest_v1/page/summary/{title}. Неоднозначность или пустая выдержка — null.</summary>
    public static KnowledgeCard? ParseSummary(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o) return null;
            if (Str(o["type"]) == "disambiguation") return null;
            string extract = Str(o["extract"]).Trim();
            if (extract.Length == 0) return null;

            string? image = null;
            string original = Str(o["originalimage"]?["source"]);
            int origWidth = Int(o["originalimage"]?["width"]);
            // SVG картинкой WPF не открыть — тогда берём PNG-миниатюру
            if (original.Length > 0 && origWidth > 0 && origWidth <= MaxOriginalWidth && !IsSvg(original)) image = original;
            if (image == null)
            {
                string thumb = Str(o["thumbnail"]?["source"]);
                if (thumb.Length > 0 && !IsSvg(thumb)) image = thumb;
            }

            string page = Str(o["content_urls"]?["desktop"]?["page"]);
            return new KnowledgeCard(Str(o["title"]).Trim(), Str(o["description"]).Trim(), extract,
                image, page.Length > 0 ? page : null);
        }
        catch { return null; }
    }

    /// <summary>Статьи нет — карточка из ответа мозга, без картинки и ссылки. Пустой ответ — null.</summary>
    public static KnowledgeCard? FromAnswer(string query, string answer)
    {
        string text = (answer ?? "").Trim();
        if (text.Length == 0) return null;
        string title = (query ?? "").Trim();
        if (title.Length > 0) title = char.ToUpper(title[0]) + title[1..];
        return new KnowledgeCard(title, "", text, null, null);
    }

    /// <summary>JSON ответа /w/rest.php/v1/search/page — ключ первой страницы или null.</summary>
    public static string? FirstSearchTitle(string json)
    {
        var all = SearchTitles(json);
        return all.Count > 0 ? all[0] : null;
    }

    /// <summary>Ключи всех страниц поисковой выдачи по порядку (без ключа — пропускаются).</summary>
    public static List<string> SearchTitles(string json)
    {
        var result = new List<string>();
        try
        {
            if (JsonNode.Parse(json)?["pages"] is not JsonArray pages) return result;
            foreach (JsonNode? page in pages)
            {
                string key = Str(page?["key"]);
                if (key.Length > 0) result.Add(key);
            }
        }
        catch { }
        return result;
    }

    private static readonly Regex Square = new(@"\s*\[[^\[\]]*\]", RegexOptions.Compiled);
    private static readonly Regex Round = new(@"\s*\([^()]*\)", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex SpaceBeforePunct = new(@"\s+([,.;:!?])", RegexOptions.Compiled);

    /// <summary>Сокращения, после точки которых предложение не кончается (одиночные буквы — всегда).</summary>
    private static readonly HashSet<string> Abbrev = new(StringComparer.OrdinalIgnoreCase)
    {
        "гг", "вв", "др", "пр", "им", "св", "ок", "см", "род", "ум", "тыс", "млн", "млрд", "ул", "пер", "проф", "акад",
    };

    /// <summary>
    /// Текст для голоса: без знаков ударения и скобок, не больше <paramref name="maxSentences"/>
    /// предложений и <paramref name="maxChars"/> символов.
    /// </summary>
    public static string SpeakText(string extract, int maxSentences = 3, int maxChars = 350)
    {
        string s = (extract ?? "").Replace("́", "").Replace("̀", "");
        string prev;
        do
        {
            prev = s;
            s = Square.Replace(s, "");
            s = Round.Replace(s, "");
        } while (s != prev);
        s = Spaces.Replace(s, " ").Trim();
        s = SpaceBeforePunct.Replace(s, "$1");
        if (s.Length == 0) return "";

        var sentences = Split(s);
        var sb = new StringBuilder();
        int count = 0;
        foreach (string sentence in sentences)
        {
            if (count >= maxSentences) break;
            int add = sentence.Length + (sb.Length > 0 ? 1 : 0);
            if (sb.Length + add > maxChars)
            {
                if (sb.Length == 0) return CutAtWord(sentence, maxChars);
                break;
            }
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(sentence);
            count++;
        }
        return sb.ToString();
    }

    private static List<string> Split(string s)
    {
        var result = new List<string>();
        int start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '.' && c != '!' && c != '?') continue;
            if (i + 2 >= s.Length || s[i + 1] != ' ' || !char.IsUpper(s[i + 2])) continue;
            if (c == '.' && IsAbbreviation(s, i)) continue;
            result.Add(s.Substring(start, i + 1 - start).Trim());
            start = i + 2;
        }
        if (start < s.Length) result.Add(s.Substring(start).Trim());
        return result;
    }

    /// <summary>Слово перед точкой на позиции <paramref name="dot"/> — инициал или сокращение.</summary>
    private static bool IsAbbreviation(string s, int dot)
    {
        int b = dot;
        while (b > 0 && char.IsLetter(s[b - 1])) b--;
        int len = dot - b;
        if (len == 0) return false;
        if (len == 1) return true; // инициалы «А.», «т.», «е.», «г.»
        return Abbrev.Contains(s.Substring(b, len));
    }

    private static string CutAtWord(string sentence, int maxChars)
    {
        int limit = Math.Max(1, maxChars - 1);
        int cut = sentence.LastIndexOf(' ', Math.Min(limit, sentence.Length - 1));
        if (cut <= 0) cut = limit;
        return sentence.Substring(0, cut).TrimEnd(' ', ',', ';', ':', '—', '-') + "…";
    }

    private static bool IsSvg(string url)
    {
        int q = url.IndexOfAny(new[] { '?', '#' });
        return (q >= 0 ? url[..q] : url).EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
    }

    private static string Str(JsonNode? n)
    {
        try { return n?.GetValue<string>() ?? ""; } catch { return ""; }
    }

    private static int Int(JsonNode? n)
    {
        try { return n?.GetValue<int>() ?? 0; } catch { return 0; }
    }
}
