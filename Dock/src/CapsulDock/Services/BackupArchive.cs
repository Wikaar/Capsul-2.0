using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace CapsulDock.Services;

/// <summary>Сведения о копии: когда и где сделана. Лежит в архиве как backup.json.</summary>
public sealed class BackupManifest
{
    public int Format { get; set; } = 1;
    public string AppVersion { get; set; } = "";
    public DateTime Created { get; set; }
    public string Machine { get; set; } = "";
    /// <summary>Отпечаток учётной записи Windows (хэш SID): ключи DPAPI расшифровываются только под ней.</summary>
    public string UserTag { get; set; } = "";
    public int Files { get; set; }
}

/// <summary>
/// Резервная копия папки настроек (%AppData%\CapsulDock) в один .zip — чистая логика без окон, проверяется тестами.
/// Берём только настройки (json, md, txt…): без журналов, кэшей, DLL плагинов и входа в ChatGPT (codex-home —
/// там токены в открытом виде). Ключи и пароли в настройках уже зашифрованы DPAPI и в копии остаются зашифрованными.
/// </summary>
public static class BackupArchive
{
    public const string ManifestName = "backup.json";

    /// <summary>Самый большой файл, который кладём в копию.</summary>
    public const long MaxFileSize = 20L * 1024 * 1024;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".json", ".md", ".txt", ".ini", ".csv", ".xml" };

    /// <summary>Папки, которые в копию не идут: вход в ChatGPT (токены), скачанный Codex, DLL плагинов, кэши.</summary>
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
        { "codex-home", "codex-package", "codex", "plugins", "cache", "Cache", "WebView2", "logs", "tmp", "temp" };

    private static readonly HashSet<string> SkipFiles = new(StringComparer.OrdinalIgnoreCase)
        { "log.txt", "error.log", "voice.log", "update.log", ManifestName };

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Брать ли файл в копию. relative — путь от корня настроек.</summary>
    public static bool Include(string relative, long size)
    {
        string[] parts = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        string name = parts[^1];
        if (parts.Take(parts.Length - 1).Any(d => SkipDirs.Contains(d) || d.StartsWith('.'))) return false;
        if (SkipFiles.Contains(name) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) return false;
        if (!Extensions.Contains(Path.GetExtension(name))) return false;
        return size <= MaxFileSize;
    }

    /// <summary>Собрать копию папки root в zipPath. Пишем во временный файл и подменяем — недописанной копии не бывает.</summary>
    public static int Create(string root, string zipPath, BackupManifest manifest)
    {
        string tmp = zipPath + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);
        int count = 0;
        using (ZipArchive zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file);
                long size;
                try { size = new FileInfo(file).Length; }
                catch { continue; }
                if (!Include(rel, size)) continue;
                try
                {
                    // файл может быть открыт программой — читаем с общим доступом
                    using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    ZipArchiveEntry entry = zip.CreateEntry(rel.Replace('\\', '/'), CompressionLevel.Optimal);
                    entry.LastWriteTime = File.GetLastWriteTime(file);
                    using Stream dst = entry.Open();
                    src.CopyTo(dst);
                    count++;
                }
                catch (IOException)
                {
                    // занятый файл — без него
                }
            }
            manifest.Files = count;
            ZipArchiveEntry m = zip.CreateEntry(ManifestName);
            using (var w = new StreamWriter(m.Open()))
                w.Write(JsonSerializer.Serialize(manifest, Json));
        }
        File.Move(tmp, zipPath, overwrite: true);
        return count;
    }

    /// <summary>Прочитать сведения о копии (null — в архиве их нет: старая копия Капсулы или не наша).</summary>
    public static BackupManifest? ReadManifest(string zipPath)
    {
        using ZipArchive zip = ZipFile.OpenRead(zipPath);
        ZipArchiveEntry? e = zip.GetEntry(ManifestName);
        if (e == null) return null;
        using var r = new StreamReader(e.Open());
        return JsonSerializer.Deserialize<BackupManifest>(r.ReadToEnd());
    }

    /// <summary>Распаковать копию в root поверх текущих файлов. Только допустимые файлы и только внутрь root.</summary>
    public static int Restore(string zipPath, string root)
    {
        using ZipArchive zip = ZipFile.OpenRead(zipPath);
        if (zip.GetEntry(ManifestName) == null)
            throw new InvalidDataException("Это не резервная копия Capsul Dock — в ней нет backup.json");
        string full = Path.GetFullPath(root);
        string prefix = full.EndsWith(Path.DirectorySeparatorChar) ? full : full + Path.DirectorySeparatorChar;
        int count = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName == ManifestName || entry.FullName.EndsWith('/')) continue;
            if (!Include(entry.FullName, entry.Length)) continue;
            string target = Path.GetFullPath(Path.Combine(full, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue; // «../» в архиве — мимо
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            count++;
        }
        return count;
    }

    /// <summary>Имя автокопии: по ним же чистим старые.</summary>
    public static string AutoName(DateTime at) => $"CapsulDock-auto-{at:yyyy-MM-dd_HHmm}.zip";

    /// <summary>Какие автокопии удалить, чтобы осталось keep самых новых (ручные копии не трогаем).</summary>
    public static List<string> OldAutoCopies(IEnumerable<string> files, int keep) =>
        files.Where(f => Path.GetFileName(f).StartsWith("CapsulDock-auto-", StringComparison.OrdinalIgnoreCase)
                         && f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
             .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
             .Skip(keep)
             .ToList();
}
