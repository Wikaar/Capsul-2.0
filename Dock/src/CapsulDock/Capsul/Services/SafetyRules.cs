using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WikarIsland.Services;

/// <summary>
/// Чистые правила безопасности (без WPF — проверяются тестами):
/// контрольная сумма скачанного файла, какие адреса можно открывать по просьбе ИИ,
/// и какой запрос Codex действительно относится к инструментам Капсулки.
/// </summary>
public static class SafetyRules
{
    // ---------- контрольная сумма ----------

    /// <summary>
    /// SHA-256 из поля digest GitHub («sha256:ab12…») или просто 64 hex-символа. null — суммы нет или она не SHA-256.
    /// </summary>
    public static string? ParseSha256(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        string d = digest.Trim();
        if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) d = d[7..];
        return d.Length == 64 && d.All(Uri.IsHexDigit) ? d.ToLowerInvariant() : null;
    }

    /// <summary>Совпадает ли SHA-256 файла с ожидаемой суммой. Нет суммы — false (не доверяем вслепую).</summary>
    public static bool FileMatches(string file, string? digest)
    {
        string? expected = ParseSha256(digest);
        if (expected == null) return false;
        using FileStream stream = File.OpenRead(file);
        string actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(actual), System.Text.Encoding.ASCII.GetBytes(expected));
    }

    // ---------- адреса от ИИ ----------

    /// <summary>
    /// Схемы, через которые «открыть адрес» превращается в запуск программы или чужого кода:
    /// локальные и сетевые файлы, диагностика (Follina), поиск Windows по удалённой папке, установщики, офисные обработчики, скрипты.
    /// </summary>
    private static readonly string[] BlockedSchemes =
    {
        "file", "javascript", "vbscript", "data", "shell", "ms-msdt", "search-ms", "search", "ms-search",
        "ms-officecmd", "ms-appinstaller", "ms-cxh", "ms-cxh-full", "ms-word", "ms-excel", "ms-powerpoint", "ms-access",
        "ms-visio", "ms-project", "ms-publisher", "ms-infopath", "ms-spd", "ofe", "ofv", "ms-its", "mk", "its", "hcp",
        "ldap", "res", "jar", "vscode", "ms-distributed-execution",
    };

    /// <summary>
    /// Можно ли открыть такой адрес по просьбе мозга (open_url). Сайты, mailto:, ms-settings:, steam:// и т. п. — да;
    /// локальные пути (C:\…), сетевые папки (\\сервер\…) и опасные схемы — нет.
    /// </summary>
    public static bool IsSafeToOpen(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        string u = uri.Trim();
        if (u.StartsWith(@"\\", StringComparison.Ordinal) || u.StartsWith("//", StringComparison.Ordinal)) return false; // сетевая папка
        if (Regex.IsMatch(u, @"^[a-z]:", RegexOptions.IgnoreCase)) return false; // диск: C:\…, C:file
        Match scheme = Regex.Match(u, @"^([a-z][a-z0-9+.\-]*):", RegexOptions.IgnoreCase);
        if (!scheme.Success) return false;
        string s = scheme.Groups[1].Value.ToLowerInvariant();
        if (BlockedSchemes.Contains(s)) return false;
        if (s is "http" or "https")
            return Uri.TryCreate(u, UriKind.Absolute, out Uri? parsed) && !parsed.IsUnc && !parsed.IsFile && parsed.Host.Length > 0;
        return true;
    }

    // ---------- Codex ----------

    /// <summary>
    /// Запрос Codex касается инструмента MCP-сервера Капсулки (а не команды оболочки или правки файла):
    /// в параметрах есть поле с «server» в имени, равное имени нашего сервера. Раньше хватало подстроки «"capsul"»
    /// где угодно в JSON — её мог подложить и текст команды.
    /// </summary>
    public static bool IsOwnMcpRequest(string method, JsonObject? @params, string serverName)
    {
        if (@params == null) return false;
        if (method.Contains("commandExecution", StringComparison.OrdinalIgnoreCase)
            || method.Contains("fileChange", StringComparison.OrdinalIgnoreCase)
            || method.Contains("execCommand", StringComparison.OrdinalIgnoreCase)
            || method.Contains("applyPatch", StringComparison.OrdinalIgnoreCase))
            return false;
        return HasServer(@params, serverName, 0, underServer: false);
    }

    /// <summary>Поле «serverName»/«server»/«mcpServer»… = имя, или «server»: { "name": имя }.</summary>
    private static bool HasServer(JsonObject o, string serverName, int depth, bool underServer)
    {
        if (depth > 4) return false;
        foreach ((string key, JsonNode? value) in o)
        {
            bool serverKey = key.Contains("server", StringComparison.OrdinalIgnoreCase);
            if ((serverKey || (underServer && key == "name"))
                && value is JsonValue v && v.TryGetValue(out string? s) && string.Equals(s, serverName, StringComparison.Ordinal))
                return true;
            if (value is JsonObject child && HasServer(child, serverName, depth + 1, serverKey)) return true;
        }
        return false;
    }

    /// <summary>Сравнение секретов за постоянное время (токен MCP-сервера и т. п.).</summary>
    public static bool SecretEquals(string? a, string? b)
    {
        if (a == null || b == null) return false;
        return CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
    }
}
