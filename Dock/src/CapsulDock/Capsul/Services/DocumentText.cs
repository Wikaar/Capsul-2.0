using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WikarIsland.Services;

/// <summary>
/// Текст из прикреплённого к чату файла — чтобы мозг мог его изучить, сравнить или перевести:
/// обычный текст и код, Word (.docx), Excel (.xlsx), PowerPoint (.pptx), OpenDocument (.odt) и PDF (простой, с текстовым слоем).
/// Без сторонних библиотек: офисные файлы — это zip с XML, PDF — сжатые потоки с командами вывода текста.
/// </summary>
public static class DocumentText
{
    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp" };

    private static readonly HashSet<string> PlainExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv", ".tsv", ".json", ".xml", ".html", ".htm", ".log", ".ini", ".cfg", ".yaml", ".yml", ".srt",
        ".cs", ".xaml", ".js", ".ts", ".py", ".kt", ".java", ".cpp", ".c", ".h", ".ps1", ".bat", ".sql", ".css", ".rtf",
    };

    public static bool IsImage(string path) => ImageExt.Contains(Path.GetExtension(path));

    /// <summary>Что можно прикрепить: картинки и документы (для окна выбора файла).</summary>
    public const string DialogFilter =
        "Картинки и документы|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.txt;*.md;*.csv;*.json;*.xml;*.html;*.log;*.docx;*.xlsx;*.pptx;*.odt;*.pdf;*.cs;*.py;*.js;*.srt|" +
        "Все файлы|*.*";

    /// <summary>Текст файла, не длиннее maxChars. Пустая строка — текста в файле не нашлось.</summary>
    public static string Extract(string path, int maxChars)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string text = ext switch
            {
                ".docx" => OfficeXml(path, e => e.StartsWith("word/document", StringComparison.Ordinal), "p"),
                ".pptx" => OfficeXml(path, e => e.StartsWith("ppt/slides/slide", StringComparison.Ordinal), "p"),
                ".odt" => OfficeXml(path, e => e == "content.xml", "p"),
                ".xlsx" => Excel(path),
                ".pdf" => Pdf(path),
                _ when PlainExt.Contains(ext) => ReadText(path),
                _ => LooksLikeText(path) ? ReadText(path) : "",
            };
            text = Regex.Replace(text, @"[ \t]+", " ");
            text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
            return text.Length > maxChars ? text[..maxChars] + "\n[…файл длиннее — дальше обрезано]" : text;
        }
        catch (Exception ex)
        {
            App.LogError(new InvalidOperationException("Не прочитался файл " + Path.GetFileName(path), ex));
            return "";
        }
    }

    private static string ReadText(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        char[] buf = new char[400_000];
        int n = reader.ReadBlock(buf, 0, buf.Length);
        return new string(buf, 0, n);
    }

    /// <summary>Неизвестное расширение: текст ли это (нет нулевых байтов в начале).</summary>
    private static bool LooksLikeText(string path)
    {
        using FileStream f = File.OpenRead(path);
        byte[] head = new byte[4096];
        int n = f.Read(head, 0, head.Length);
        return n > 0 && !head.Take(n).Contains((byte)0);
    }

    /// <summary>Word, PowerPoint, OpenDocument: все абзацы из нужных XML-частей архива, по порядку.</summary>
    private static string OfficeXml(string path, Func<string, bool> part, string paragraph)
    {
        var sb = new StringBuilder();
        using ZipArchive zip = ZipFile.OpenRead(path);
        foreach (ZipArchiveEntry entry in zip.Entries.Where(e => part(e.FullName)).OrderBy(e => NaturalKey(e.FullName)))
        {
            using Stream s = entry.Open();
            XDocument doc = XDocument.Load(s);
            foreach (XElement p in doc.Descendants().Where(e => e.Name.LocalName == paragraph))
            {
                string line = string.Concat(p.Descendants().Where(e => e.Name.LocalName is "t" or "span" or "s" && !e.HasElements).Select(e => e.Value));
                if (line.Length == 0) line = p.Value;
                if (line.Trim().Length > 0) sb.AppendLine(line.Trim());
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>slide2 раньше slide10.</summary>
    private static string NaturalKey(string name) => Regex.Replace(name, @"\d+", m => m.Value.PadLeft(6, '0'));

    /// <summary>Excel: значения ячеек по строкам, общие строки — из sharedStrings.</summary>
    private static string Excel(string path)
    {
        using ZipArchive zip = ZipFile.OpenRead(path);
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
        {
            using Stream s = ss.Open();
            foreach (XElement si in XDocument.Load(s).Descendants().Where(e => e.Name.LocalName == "si"))
                shared.Add(string.Concat(si.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value)));
        }
        var sb = new StringBuilder();
        foreach (ZipArchiveEntry sheet in zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal))
                     .OrderBy(e => NaturalKey(e.FullName)))
        {
            sb.AppendLine("Лист " + Path.GetFileNameWithoutExtension(sheet.FullName).Replace("sheet", "") + ":");
            using Stream s = sheet.Open();
            foreach (XElement row in XDocument.Load(s).Descendants().Where(e => e.Name.LocalName == "row"))
            {
                var cells = new List<string>();
                foreach (XElement c in row.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    string v = c.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value
                               ?? string.Concat(c.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
                    if ((string?)c.Attribute("t") == "s" && int.TryParse(v, out int i) && i >= 0 && i < shared.Count) v = shared[i];
                    cells.Add(v);
                }
                if (cells.Any(x => x.Length > 0)) sb.AppendLine(string.Join(" | ", cells));
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>
    /// PDF с текстовым слоем: распаковать потоки (FlateDecode) и собрать строки из команд Tj/TJ.
    /// Сканы без текста и PDF со сложными шрифтами дадут мало — тогда честно скажем, что текста нет.
    /// </summary>
    private static string Pdf(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        string raw = Encoding.Latin1.GetString(data);
        var sb = new StringBuilder();
        int pos = 0;
        while (sb.Length < 400_000)
        {
            int start = raw.IndexOf("stream", pos, StringComparison.Ordinal);
            if (start < 0) break;
            int dataStart = start + 6;
            if (dataStart < raw.Length && raw[dataStart] == '\r') dataStart++;
            if (dataStart < raw.Length && raw[dataStart] == '\n') dataStart++;
            int end = raw.IndexOf("endstream", dataStart, StringComparison.Ordinal);
            if (end < 0) break;
            pos = end + 9;
            string dict = raw[Math.Max(0, start - 300)..start];
            byte[] chunk = data[dataStart..end];
            string content;
            if (dict.Contains("/FlateDecode", StringComparison.Ordinal))
            {
                try
                {
                    using var z = new ZLibStream(new MemoryStream(chunk), CompressionMode.Decompress);
                    using var ms = new MemoryStream();
                    z.CopyTo(ms);
                    content = Encoding.Latin1.GetString(ms.ToArray());
                }
                catch
                {
                    continue; // картинка или повреждённый поток
                }
            }
            else if (dict.Contains("/Filter", StringComparison.Ordinal)) continue;
            else content = Encoding.Latin1.GetString(chunk);
            if (!content.Contains("BT", StringComparison.Ordinal)) continue;
            foreach (Match m in Regex.Matches(content, @"\[(.*?)\]\s*TJ|\((.*?)(?<!\\)\)\s*Tj|(T\*|Td|TD|')", RegexOptions.Singleline))
            {
                if (m.Groups[3].Success)
                {
                    sb.Append('\n');
                    continue;
                }
                string part = m.Groups[1].Success
                    ? string.Concat(Regex.Matches(m.Groups[1].Value, @"\((.*?)(?<!\\)\)").Select(x => x.Groups[1].Value))
                    : m.Groups[2].Value;
                sb.Append(Unescape(part));
            }
            sb.Append('\n');
        }
        string text = sb.ToString();
        // много «мусора» вместо букв — шрифт с подменой кодов, такой текст мозгу не поможет
        int letters = text.Count(char.IsLetter);
        return letters < text.Length / 4 ? "" : text;
    }

    private static string Unescape(string s) =>
        Regex.Replace(s, @"\\([nrtbf()\\]|[0-7]{1,3})", m => m.Groups[1].Value switch
        {
            "n" => "\n", "r" => "", "t" => " ", "b" => "", "f" => "",
            "(" => "(", ")" => ")", "\\" => "\\",
            string oct => ((char)Convert.ToInt32(oct, 8)).ToString(),
        });
}
