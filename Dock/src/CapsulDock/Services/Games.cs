using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CapsulDock.Services;

/// <summary>
/// Установленные игры для раздела «Игры» в Launchpad: Steam (с обложками из его кэша), Epic Games,
/// Battle.net и игровые ярлыки из меню «Пуск». Логика та же, что в Капсуле.
/// </summary>
internal static class GameScanner
{
    public static List<AppItem> Scan()
    {
        var result = new List<AppItem>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(AppItem a)
        {
            if (a.Name.Length > 0 && names.Add(a.Name)) result.Add(a);
        }

        foreach (AppItem a in Safe(Steam)) Add(a);
        foreach (AppItem a in Safe(Epic)) Add(a);
        foreach (AppItem a in Safe(BattleNet)) Add(a);
        foreach (AppItem a in Safe(StartMenuGames)) Add(a);
        return result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IEnumerable<AppItem> Safe(Func<IEnumerable<AppItem>> source)
    {
        try
        {
            return source().ToList();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return Array.Empty<AppItem>();
        }
    }

    // ---------- Steam ----------

    private static readonly Regex LibraryPath = new("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
    private static readonly Regex KeyValue = new("\"(\\w+)\"\\s+\"([^\"]*)\"");

    public static string? SteamPath()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        string? path = (key?.GetValue("SteamPath") as string)?.Replace('/', '\\');
        return path != null && Directory.Exists(path) ? path : null;
    }

    private static IEnumerable<AppItem> Steam()
    {
        string? steam = SteamPath();
        if (steam == null) yield break;
        var libraries = new List<string> { steam };
        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            foreach (Match m in LibraryPath.Matches(File.ReadAllText(vdf)))
            {
                string lib = m.Groups[1].Value.Replace(@"\\", @"\");
                if (Directory.Exists(lib) && !libraries.Contains(lib, StringComparer.OrdinalIgnoreCase)) libraries.Add(lib);
            }
        }

        foreach (string lib in libraries)
        {
            string dir = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.EnumerateFiles(dir, "appmanifest_*.acf"))
            {
                int id = 0;
                string? name = null;
                try
                {
                    foreach (Match m in KeyValue.Matches(File.ReadAllText(file)))
                    {
                        if (m.Groups[1].Value.Equals("appid", StringComparison.OrdinalIgnoreCase)) int.TryParse(m.Groups[2].Value, out id);
                        else if (m.Groups[1].Value.Equals("name", StringComparison.OrdinalIgnoreCase)) name ??= m.Groups[2].Value;
                    }
                }
                catch
                {
                    continue;
                }
                // служебное: Steamworks, редистрибутивы, Proton, серверы
                if (id == 0 || name == null || id == 228980 || name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase) || name.Contains("Dedicated Server", StringComparison.OrdinalIgnoreCase))
                    continue;
                yield return new AppItem
                {
                    Name = name,
                    Path = $"steam://rungameid/{id}",
                    Category = "games",
                    Image = SteamCover(steam, id),
                };
            }
        }
    }

    /// <summary>Вертикальная обложка 600×900 из кэша Steam (старое и новое расположение файлов).</summary>
    public static string? SteamCover(string steam, int id)
    {
        string cache = Path.Combine(steam, "appcache", "librarycache");
        foreach (string f in new[] { $"{id}_library_600x900.jpg", $"{id}_library_600x900_2x.jpg", $"{id}_header.jpg" })
        {
            string p = Path.Combine(cache, f);
            if (File.Exists(p)) return p;
        }
        string folder = Path.Combine(cache, id.ToString());
        if (Directory.Exists(folder))
        {
            try
            {
                List<string> files = Directory.EnumerateFiles(folder, "*.jpg", SearchOption.AllDirectories).ToList();
                return files.FirstOrDefault(f => Path.GetFileName(f).StartsWith("library_600x900", StringComparison.OrdinalIgnoreCase))
                       ?? files.FirstOrDefault(f => Path.GetFileName(f).StartsWith("library_capsule", StringComparison.OrdinalIgnoreCase))
                       ?? files.FirstOrDefault(f => Path.GetFileName(f).StartsWith("header", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                // нет доступа к кэшу
            }
        }
        return null;
    }

    // ---------- Epic Games ----------

    private static IEnumerable<AppItem> Epic()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (string file in Directory.EnumerateFiles(dir, "*.item"))
        {
            AppItem? item = null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                JsonElement r = doc.RootElement;
                string name = r.GetProperty("DisplayName").GetString() ?? "";
                string app = r.GetProperty("AppName").GetString() ?? "";
                string ns = r.TryGetProperty("CatalogNamespace", out JsonElement n) ? n.GetString() ?? "" : "";
                string id = r.TryGetProperty("CatalogItemId", out JsonElement i) ? i.GetString() ?? "" : "";
                string install = r.TryGetProperty("InstallLocation", out JsonElement l) ? l.GetString() ?? "" : "";
                string exe = r.TryGetProperty("LaunchExecutable", out JsonElement e) ? e.GetString() ?? "" : "";
                // у Epic в манифестах лежат и не-игры (Unreal Engine) — у них нет LaunchExecutable
                if (name.Length == 0 || exe.Length == 0) continue;
                string uri = ns.Length > 0 && id.Length > 0
                    ? $"com.epicgames.launcher://apps/{ns}%3A{id}%3A{app}?action=launch&silent=true"
                    : $"com.epicgames.launcher://apps/{app}?action=launch&silent=true";
                string exePath = Path.Combine(install, exe);
                item = new AppItem
                {
                    Name = name,
                    Path = uri,
                    Category = "games",
                    // значок берётся из exe игры
                    Image = File.Exists(exePath) ? exePath : null,
                };
            }
            catch
            {
                // битый манифест
            }
            if (item != null) yield return item;
        }
    }

    // ---------- Battle.net ----------

    private static readonly (string Code, string Name, string Key)[] Blizzard =
    {
        ("WoWC", "World of Warcraft Classic", "world of warcraft classic"),
        ("WoW", "World of Warcraft", "world of warcraft"),
        ("Fen", "Diablo IV", "diablo iv"),
        ("D3", "Diablo III", "diablo iii"),
        ("OSI", "Diablo II: Resurrected", "diablo ii"),
        ("ANBS", "Diablo Immortal", "diablo immortal"),
        ("Pro", "Overwatch 2", "overwatch"),
        ("WTCG", "Hearthstone", "hearthstone"),
        ("Hero", "Heroes of the Storm", "heroes of the storm"),
        ("S2", "StarCraft II", "starcraft ii"),
        ("S1", "StarCraft", "starcraft"),
        ("W3", "Warcraft III: Reforged", "warcraft iii"),
    };

    private static string? BattleNetClient()
    {
        foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            string exe = Path.Combine(Environment.GetFolderPath(f), "Battle.net", "Battle.net.exe");
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    private static IEnumerable<AppItem> BattleNet()
    {
        string? client = BattleNetClient();
        if (client == null) yield break;
        var installed = new List<(string name, string? icon)>();
        foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using RegistryKey? root = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (root == null) continue;
                foreach (string sub in root.GetSubKeyNames())
                {
                    using RegistryKey? k = root.OpenSubKey(sub);
                    string publisher = k?.GetValue("Publisher") as string ?? "";
                    string display = k?.GetValue("DisplayName") as string ?? "";
                    string? icon = (k?.GetValue("DisplayIcon") as string)?.Trim('"');
                    if (publisher.Contains("Blizzard", StringComparison.OrdinalIgnoreCase) && display.Length > 0)
                        installed.Add((display.ToLowerInvariant(), icon));
                }
            }
            catch
            {
                // нет доступа к ветке
            }
        }
        var done = new HashSet<string>();
        foreach ((string display, string? icon) in installed)
        {
            // первое совпадение по порядку: Classic раньше обычного WoW
            var game = Blizzard.FirstOrDefault(g => display.Contains(g.Key, StringComparison.Ordinal));
            if (game.Code == null || !done.Add(game.Code)) continue;
            string? iconPath = icon?.Split(',')[0];
            yield return new AppItem
            {
                Name = game.Name,
                Path = client,
                // сразу в игру, без кнопки «Играть» в клиенте
                Args = $"--exec=\"launch {game.Code}\"",
                Category = "games",
                Image = iconPath != null && File.Exists(iconPath) ? iconPath : null,
            };
        }
    }

    // ---------- ярлыки игр из меню «Пуск» ----------

    private static readonly string[] GameFolderMarks =
    {
        @"\steamapps\common\", @"\Epic Games\", @"\GOG Galaxy\Games\", @"\GOG Games\", @"\Riot Games\",
        @"\Ubisoft Game Launcher\games\", @"\EA Games\", @"\Origin Games\", @"\Games\", @"\XboxGames\",
    };

    private static IEnumerable<AppItem> StartMenuGames()
    {
        foreach (AppItem a in StartMenu.Scan())
        {
            string target = ShellLink.Target(a.Path);
            if (GameFolderMarks.Any(m => target.Contains(m, StringComparison.OrdinalIgnoreCase)))
            {
                a.Category = "games";
                yield return a;
            }
        }
    }
}
