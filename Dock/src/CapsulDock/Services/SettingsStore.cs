using System;
using System.IO;
using System.Text.Json;

namespace CapsulDock.Services;

/// <summary>
/// Общий сервис настроек Дока и Капсулы. Все настройки лежат в одном файле %AppData%\CapsulDock\settings.json
/// (блоки Dock, Capsul, EWeLink). Док и Капсула работают в одном процессе с одними и теми же объектами настроек
/// (<see cref="App.Config"/>, <see cref="WikarIsland.App.Settings"/>), поэтому изменение видно обеим частям сразу;
/// <see cref="Changed"/> сообщает, какой блок записан, — по нему Центр Капсулы обновляет свои страницы.
/// </summary>
public static class SettingsStore
{
    public const string DockBlock = "Dock";
    public const string CapsulBlock = "Capsul";
    public const string EWeLinkBlock = "EWeLink";

    private static readonly Lazy<SettingsFile> Lazy = new(() => new SettingsFile(Path.Combine(DockConfig.Folder, "settings.json"))
    {
        Frozen = () => DockConfig.Frozen || WikarIsland.Services.AppSettings.Frozen,
        Log = message => CapsulDock.Services.Log.Write(message),
    });

    public const string DesktopBlock = "Desktop";
    private static readonly Lazy<SettingsFile> LocalProfile = new(() => new SettingsFile(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Wikaar", "Capsule", "settings.json"), DesktopBlock)
    {
        Log = message => CapsulDock.Services.Log.Write(message)
    });

    private static SettingsFile File => Lazy.Value;
    private static SettingsFile Storage(string block) => block == DesktopBlock ? LocalProfile.Value : File;

    public static string FilePath => File.Path;

    /// <summary>Записан блок настроек (имя блока). Вызывается в потоке, который сохранял.</summary>
    public static event Action<string>? Changed;

    /// <summary>Старые отдельные файлы — из них блоки переносятся при первом запуске.</summary>
    public static string LegacyDockPath => Path.Combine(DockConfig.Folder, "config.json");
    public static string LegacyCapsulPath => Path.Combine(WikarIsland.Services.AppSettings.DataDir, "settings.json");
    public static string LegacyEWeLinkPath => Path.Combine(DockConfig.Folder, "ewelink.json");

    public static bool Has(string block) => Storage(block).Has(block);

    /// <summary>Прочитать блок (с переносом старого файла). Нет блока или он испорчен — null.</summary>
    public static T? Load<T>(string block, string? legacyPath, JsonSerializerOptions? options = null) where T : class
    {
        string? json = Storage(block).Take(block, legacyPath);
        if (json == null) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, options);
        }
        catch (Exception ex)
        {
            Log.Write($"блок настроек «{block}» не прочитался: {ex.Message}");
            return null;
        }
    }

    public static void Save<T>(string block, T value, JsonSerializerOptions? options = null)
    {
        try
        {
            Storage(block).Put(block, JsonSerializer.SerializeToNode(value, options));
        }
        catch (Exception ex)
        {
            Log.Write($"блок настроек «{block}» не сохранился: {ex.Message}");
            return;
        }
        try
        {
            Changed?.Invoke(block);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}
