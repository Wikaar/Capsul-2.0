using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CapsulDock.Services;

/// <summary>Файл или папка в стопке.</summary>
public sealed record StackEntry(string Path, string Name, bool IsFolder, DateTime Added, string Kind);

/// <summary>
/// Стопка в доке (как в macOS): закреплённая папка, по клику — веер или сетка её файлов.
/// Здесь — чистая логика (какие файлы, в каком порядке, какой вид), без окон; проверяется тестами.
/// </summary>
public static class Stacks
{
    /// <summary>Веер показывает не больше стольких файлов; больше — сетка.</summary>
    public const int FanMax = 12;

    /// <summary>Сколько файлов вообще показывать в сетке (остальное — «Открыть в Проводнике»).</summary>
    public const int GridMax = 200;

    public static readonly string[] Views = { "auto", "fan", "grid" };
    public static readonly string[] Sorts = { "added", "name", "kind" };

    /// <summary>Недокачанные и служебные файлы — в стопке не показываем.</summary>
    private static readonly HashSet<string> SkipExt = new(StringComparer.OrdinalIgnoreCase)
        { ".crdownload", ".part", ".partial", ".download", ".tmp", ".opdownload" };

    public static bool Skip(string name, FileAttributes attributes) =>
        name.StartsWith('.') || name.StartsWith("~$", StringComparison.Ordinal)
        || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
        || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)
        || (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0
        || SkipExt.Contains(Path.GetExtension(name));

    /// <summary>Содержимое папки для стопки. «Дата добавления» — время появления файла в папке (CreationTime).</summary>
    public static List<StackEntry> Read(string folder)
    {
        var list = new List<StackEntry>();
        try
        {
            var dir = new DirectoryInfo(folder);
            foreach (FileSystemInfo fs in dir.EnumerateFileSystemInfos())
            {
                try
                {
                    if (Skip(fs.Name, fs.Attributes)) continue;
                    bool isFolder = fs is DirectoryInfo;
                    // скачанный или скопированный файл: CreationTime — когда он появился в этой папке
                    DateTime added = fs.CreationTime.Year > 1980 ? fs.CreationTime : fs.LastWriteTime;
                    list.Add(new StackEntry(fs.FullName, fs.Name, isFolder, added, isFolder ? "" : fs.Extension.ToLowerInvariant()));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>Порядок: added — новые сверху; name — по алфавиту; kind — по типу (папки первыми), внутри по имени.</summary>
    public static List<StackEntry> Sort(IEnumerable<StackEntry> entries, string sort)
    {
        var cmp = StringComparer.CurrentCultureIgnoreCase;
        return sort switch
        {
            "name" => entries.OrderBy(e => e.Name, cmp).ToList(),
            "kind" => entries.OrderBy(e => e.IsFolder ? 0 : 1).ThenBy(e => e.Kind, cmp).ThenBy(e => e.Name, cmp).ToList(),
            _ => entries.OrderByDescending(e => e.Added).ThenBy(e => e.Name, cmp).ToList(),
        };
    }

    /// <summary>Какой вид показать: веер — если файлов немного (или выбран явно), иначе сетка.</summary>
    public static string ViewFor(string view, int count) => view switch
    {
        "fan" => count <= FanMax ? "fan" : "grid", // веер на 200 файлов не помещается на экран
        "grid" => "grid",
        _ => count <= FanMax ? "fan" : "grid",
    };

    /// <summary>Самый новый файл — его превью на значке стопки.</summary>
    public static StackEntry? Newest(IEnumerable<StackEntry> entries) =>
        entries.Where(e => !e.IsFolder).OrderByDescending(e => e.Added).FirstOrDefault()
        ?? entries.OrderByDescending(e => e.Added).FirstOrDefault();

    public static string ViewName(string view) => view switch { "fan" => "Веер", "grid" => "Сетка", _ => "Автоматически" };
    public static string SortName(string sort) => sort switch { "name" => "По имени", "kind" => "По типу", _ => "По дате добавления" };
}
