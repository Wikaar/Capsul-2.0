using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace WikarIsland.Services;

/// <summary>Резервная копия настроек Капсулы в доке в один .zip: настройки, заметки, ярлыки (без VPN — в доке его нет).</summary>
public static class BackupService
{
    private static readonly string[] Skip = { "xray-config.json" };

    /// <summary>Сохранить копию.</summary>
    public static string Export(string zipPath)
    {
        App.Settings.Save();
        App.Notes?.Save();
        if (File.Exists(zipPath)) File.Delete(zipPath);
        int count = 1;
        using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            // настройки Капсулы с 0.34 живут в общем файле — в копию кладём их прежним settings.json,
            // чтобы копию понимали и старые версии, и сама Капсула
            ZipArchiveEntry settings = zip.CreateEntry("settings.json");
            using (var writer = new StreamWriter(settings.Open()))
                writer.Write(System.Text.Json.JsonSerializer.Serialize(App.Settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            foreach (string file in Directory.GetFiles(AppSettings.DataDir, "*.json"))
            {
                if (Skip.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase)) continue;
                if (Path.GetFileName(file).Equals("settings.json", StringComparison.OrdinalIgnoreCase)) continue;
                zip.CreateEntryFromFile(file, Path.GetFileName(file));
                count++;
            }
        }
        return $"Сохранено файлов: {count}";
    }

    /// <summary>
    /// Восстановить из копии (подходит и копия самой Капсулы). settings.json ложится старым отдельным файлом —
    /// при перезапуске его заберёт общий файл настроек. После этого док нужно перезапустить.
    /// </summary>
    public static void Import(string zipPath)
    {
        using ZipArchive zip = ZipFile.OpenRead(zipPath);
        if (zip.GetEntry("settings.json") == null) throw new InvalidDataException("Это не резервная копия Капсулы — в ней нет settings.json");

        Directory.CreateDirectory(AppSettings.DataDir);
        foreach (ZipArchiveEntry entry in zip.Entries.Where(e => e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && e.Name == e.FullName))
            entry.ExtractToFile(Path.Combine(AppSettings.DataDir, entry.Name), overwrite: true);
    }
}
