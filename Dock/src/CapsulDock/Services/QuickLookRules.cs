using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CapsulDock.Services;

/// <summary>
/// Быстрый просмотр по пробелу — правила без окон: чем показывать файл и можно ли забрать пробел
/// у Проводника (не во время переименования и не в поле ввода). Проверяется тестами.
/// </summary>
public static class QuickLookRules
{
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic", ".heif", ".jfif", ".avif" };

    private static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".mpg", ".mpeg", ".3gp", ".ts" };

    private static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".ogg", ".opus" };

    private static readonly HashSet<string> Text = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".ini", ".cfg", ".conf", ".json", ".xml", ".yml", ".yaml", ".csv", ".tsv", ".toml",
        ".cs", ".csproj", ".sln", ".xaml", ".js", ".ts", ".jsx", ".tsx", ".py", ".java", ".kt", ".go", ".rs", ".c", ".h", ".cpp", ".hpp",
        ".css", ".scss", ".html", ".htm", ".sql", ".ps1", ".psm1", ".bat", ".cmd", ".sh", ".php", ".rb", ".lua", ".swift", ".gradle",
        ".gitignore", ".editorconfig", ".props", ".targets", ".reg", ".srt", ".vtt", ".nfo",
    };

    /// <summary>image, pdf, video, audio, text, other (превью Проводника) или folder.</summary>
    public static string KindOf(string path, bool isFolder = false)
    {
        if (isFolder) return "folder";
        string ext = Path.GetExtension(path);
        if (ext.Length == 0) ext = Path.GetFileName(path); // «.gitignore» без имени
        if (Images.Contains(ext)) return "image";
        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return "pdf";
        if (Videos.Contains(ext)) return "video";
        if (Audio.Contains(ext)) return "audio";
        if (Text.Contains(ext)) return "text";
        return "other";
    }

    /// <summary>Похоже на текст: нет нулевых байтов и мало управляющих символов (для файлов без известного расширения).</summary>
    public static bool LooksLikeText(ReadOnlySpan<byte> head)
    {
        if (head.Length == 0) return true;
        int control = 0;
        foreach (byte b in head)
        {
            if (b == 0) return false;
            if (b < 9 || (b > 13 && b < 32)) control++;
        }
        return control <= head.Length / 50;
    }

    /// <summary>
    /// Забрать ли пробел у Проводника. foreground — класс активного окна, focus — класс окна с фокусом клавиатуры,
    /// focusParents — классы его родителей (снизу вверх). Только список файлов: не поле переименования (Edit),
    /// не адресная строка и поиск, не меню; без Ctrl/Alt/Shift/Win.
    /// </summary>
    public static bool ShouldIntercept(string foreground, string focus, IReadOnlyList<string> focusParents, bool modifiers, bool inMenu)
    {
        if (modifiers || inMenu) return false;
        bool explorer = foreground == "CabinetWClass";
        bool desktop = foreground is "Progman" or "WorkerW";
        if (!explorer && !desktop) return false;
        if (!focusParents.Contains("SHELLDLL_DefView")) return false;
        // список файлов: DirectUIHWND в Проводнике, SysListView32 на рабочем столе (и в старом виде папок)
        return focus is "DirectUIHWND" or "SysListView32";
    }
}
