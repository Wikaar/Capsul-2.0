using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CapsulDock.Services;

/// <summary>Ярлык программы: в доке или в Launchpad.</summary>
public sealed class AppItem
{
    /// <summary>Путь к .exe, .lnk, папке или любому файлу.</summary>
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Аргументы запуска (необязательно).</summary>
    public string Args { get; set; } = "";
    /// <summary>Раздел Launchpad: «apps» — программы, «games» — игры.</summary>
    public string Category { get; set; } = "apps";
    /// <summary>Обложка игры (файл картинки), вместо значка в разделе «Игры».</summary>
    public string? Image { get; set; }

    /// <summary>Папка показывается в доке стопкой (как в macOS): по клику — веер или сетка её файлов.</summary>
    public bool Stack { get; set; }
    /// <summary>Вид стопки: auto, fan, grid.</summary>
    public string StackView { get; set; } = "auto";
    /// <summary>Порядок в стопке: added, name, kind.</summary>
    public string StackSort { get; set; } = "added";

    [JsonIgnore]
    public bool IsGame => Category == "games";
}

/// <summary>Своё место панели на мониторе (если её передвинули мышью).</summary>
public sealed class DockPlacement
{
    /// <summary>Центр панели по горизонтали — доля ширины монитора (0…1).</summary>
    public double CenterX { get; set; } = 0.5;
    /// <summary>Нижний край панели — доля высоты монитора (0…1).</summary>
    public double Bottom { get; set; } = 1;
}

/// <summary>Размер и место окна «Центр Капсулы» (в DIP), чтобы оно открывалось там же.</summary>
public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>Виджет на рабочем столе: вид и положение (в физических пикселях экрана).</summary>
public sealed class DesktopWidgetConfig : IWidgetSize
{
    /// <summary>clock, calendar, weather, music, system.</summary>
    public string Kind { get; set; } = "clock";
    public int X { get; set; }
    public int Y { get; set; }
    /// <summary>Положение закреплено — перетаскивание выключено.</summary>
    public bool Locked { get; set; }
    /// <summary>Свой размер: ширина и высота (0 — как задумано), масштаб целиком.</summary>
    public double Width { get; set; }
    public double Height { get; set; }
    public double Scale { get; set; } = 1;
}

/// <summary>Все настройки дока. Хранятся блоком «Dock» в общем файле %AppData%\CapsulDock\settings.json (см. SettingsStore).</summary>
public sealed class DockConfig
{
    public List<AppItem> Pinned { get; set; } = new();
    public List<AppItem> Launchpad { get; set; } = new();

    public int GlassTransparency { get; set; } = Capsule.Neural.GlassSurface.DefaultTransparency;
    public double IconSize { get; set; } = 52;
    public bool Magnify { get; set; } = true;
    public double MagnifyScale { get; set; } = 1.6;

    /// <summary>Виджет «Чат с Капсулкой»: озвучивать её ответы голосом.</summary>
    public bool ChatVoice { get; set; }

    public bool ShowDesktopWidgets { get; set; }
    public bool ShowMusic { get; set; } = true;
    /// <summary>Быстрый поиск (как Spotlight) по горячей клавише.</summary>
    public bool SearchEnabled { get; set; } = true;
    public string SearchHotkey { get; set; } = "Alt+Space";
    /// <summary>Активные углы (по умолчанию выключены): «монитор|угол» → действие (none, launchpad, caps, desktop, overview).</summary>
    public bool HotCornersEnabled { get; set; }
    public Dictionary<string, string> HotCorners { get; set; } = new();
    /// <summary>Сколько курсор должен пробыть в углу, мс.</summary>
    public int HotCornerDelay { get; set; } = 250;
    /// <summary>Обзор окон (как Mission Control) и его горячая клавиша.</summary>
    public bool OverviewEnabled { get; set; } = true;
    public string OverviewHotkey { get; set; } = "Ctrl+Alt+W";
    /// <summary>Быстрый просмотр выделенного файла в Проводнике и на рабочем столе.</summary>
    public bool QuickLookEnabled { get; set; } = true;
    /// <summary>Открывать быстрый просмотр пробелом (как в macOS).</summary>
    public bool QuickLookSpace { get; set; } = true;
    /// <summary>Дополнительная горячая клавиша быстрого просмотра (пусто — нет).</summary>
    public string QuickLookHotkey { get; set; } = "";
    /// <summary>Телефон через KDE Connect: сопряжение, уведомления, файлы, «найди телефон».</summary>
    public bool PhoneEnabled { get; set; } = true;
    /// <summary>Значок сопряжённого телефона в доке: заряд в подсказке, файлы перетаскиванием.</summary>
    public bool PhoneDockIcon { get; set; } = true;
    /// <summary>Уведомления с телефона карточкой над глазами.</summary>
    public bool PhoneNotifications { get; set; } = true;
    /// <summary>Приложения телефона, чьи уведомления не показываем.</summary>
    public List<string> PhoneMutedApps { get; set; } = new();
    /// <summary>Приложения, от которых уже приходили уведомления (для списка в настройках).</summary>
    public List<string> PhoneSeenApps { get; set; } = new();
    /// <summary>Сопряжённые телефоны.</summary>
    public List<CapsulDock.Services.Phone.PhoneDevice> PhoneDevices { get; set; } = new();
    /// <summary>Id этого компьютера для KDE Connect (сертификат — в %AppData%\CapsulDock\phone).</summary>
    public string PhoneDeviceId { get; set; } = "";
    /// <summary>«Что у меня на экране?»: снимок по команде → ChatGPT → ответ голосом и карточкой над глазами.</summary>
    public bool ScreenAskEnabled { get; set; } = true;
    /// <summary>Снимать весь монитор, а не только активное окно.</summary>
    public bool ScreenAskWholeMonitor { get; set; }
    /// <summary>Читать ответ вслух (иначе только карточка).</summary>
    public bool ScreenAskSpeak { get; set; } = true;
    /// <summary>Раскладки окон: голосом («разложи окна для работы») и кнопкой в настройках.</summary>
    public bool LayoutsEnabled { get; set; } = true;
    public List<WindowLayout> WindowLayouts { get; set; } = new();
    /// <summary>Стопки: закреплённые папки-стопки раскрываются веером или сеткой (выключено — обычные папки).</summary>
    public bool StacksEnabled { get; set; } = true;
    /// <summary>Значки трея («скрытые значки») справа в доке.</summary>
    public bool ShowTray { get; set; } = true;
    /// <summary>Раскладка, сеть и громкость справа в доке.</summary>
    public bool ShowStatus { get; set; } = true;
    /// <summary>Запущенные программы справа в доке.</summary>
    public bool ShowRunning { get; set; } = true;
    /// <summary>Панель откреплена — её можно перетаскивать мышью.</summary>
    public bool DockUnlocked { get; set; }
    /// <summary>Свои места панелей по мониторам (нет записи — внизу по центру).</summary>
    public Dictionary<string, DockPlacement> Placements { get; set; } = new();
    /// <summary>Мониторы (имена устройств), на которых панель выключена.</summary>
    public List<string> DisabledMonitors { get; set; } = new();
    /// <summary>Версия формата настроек — для переноса старых значений.</summary>
    public int ConfigVersion { get; set; }

    // Город погоды раньше хранился и здесь, и в ядре. С 0.33 погода одна — город в настройках ядра (AppSettings);
    // эти поля остались только для переноса со старых версий.
    public string? WeatherCity { get; set; }
    public double? WeatherLat { get; set; }
    public double? WeatherLon { get; set; }

    /// <summary>Резервировать место у нижнего края: развёрнутые окна не заходят под док.</summary>
    public bool ReserveSpace { get; set; } = true;
    /// <summary>Полностью прятать панель задач Windows, пока работает док.</summary>
    public bool HideTaskbar { get; set; } = true;
    /// <summary>Прятать док, когда на экране полноэкранная игра или видео.</summary>
    public bool HideInFullscreen { get; set; } = true;
    public bool AutoStart { get; set; }

    public List<DesktopWidgetConfig> DesktopWidgets { get; set; } = new();
    /// <summary>Выключенные DLL-плагины (их Id).</summary>
    public List<string> DisabledPlugins { get; set; } = new();
    /// <summary>Календарь в виджете: google — события Google (как в WCalendar со входом Google), wcalendar — свой сервер WCalendar.</summary>
    public string CalendarSource { get; set; } = "google";
    public string WCalendarUrl { get; set; } = "https://calendar.wikar.org";
    public string WCalendarEmail { get; set; } = "";
    /// <summary>Токен обновления WCalendar, зашифрованный DPAPI текущего пользователя.</summary>
    public string WCalendarRefreshProtected { get; set; } = "";
    /// <summary>Капс-экран: полноэкранный режим Капсуля на выбранном мониторе.</summary>
    public CapsScreenConfig CapsScreen { get; set; } = new();
    /// <summary>Открытый раздел Launchpad: apps или games.</summary>
    public string LaunchpadTab { get; set; } = "apps";

    public bool FirstRunDone { get; set; }

    /// <summary>Окно «Центр Капсулы»: размер и место, последний открытый раздел.</summary>
    public WindowPlacement? CenterPlacement { get; set; }
    public string CenterSection { get; set; } = "control";

    // ---------- резервная копия настроек ----------

    /// <summary>Папка для копий (можно сетевую: \\NAS\backup). Пусто — не выбрана.</summary>
    public string BackupFolder { get; set; } = "";
    /// <summary>Автокопия раз в день (только если папка выбрана).</summary>
    public bool BackupDaily { get; set; } = true;
    public DateTime? LastBackup { get; set; }

    /// <summary>Идёт восстановление из копии: настройки из памяти на диск больше не пишем.</summary>
    [JsonIgnore]
    public static bool Frozen { get; set; }

    // ---------- расход Claude API ----------

    /// <summary>Плитка расхода Claude справа в доке.</summary>
    public bool ShowClaudeUsage { get; set; } = true;
    /// <summary>Сколько положили на баланс Anthropic, $ (0 — остаток не считаем).</summary>
    public double ClaudeTopUp { get; set; }
    /// <summary>Голосом предупредить, когда остаток ниже, $.</summary>
    public double ClaudeWarnBelow { get; set; } = 1;
    /// <summary>Admin-ключ (sk-ant-admin01-…) для ежедневной сверки, зашифрован DPAPI.</summary>
    public string ClaudeAdminKeyProtected { get; set; } = "";
    /// <summary>Имя API-ключа Капсулы в консоли Anthropic — по нему сверка.</summary>
    public string ClaudeKeyName { get; set; } = "Capsul";

    [JsonIgnore]
    public string ClaudeAdminKey
    {
        get => WikarIsland.Services.Secrets.Unprotect(ClaudeAdminKeyProtected);
        set => ClaudeAdminKeyProtected = WikarIsland.Services.Secrets.Protect(value);
    }

    // ---------- загрузка и сохранение ----------

    [JsonIgnore]
    public static string Folder { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CapsulDock");

    /// <summary>Старый файл настроек дока (до 0.34): при первом запуске переносится в общий файл.</summary>
    private static string FilePath => System.IO.Path.Combine(Folder, "config.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Настройки дока — блок «Dock» общего файла настроек (до 0.34 — отдельный config.json, переносится сам).</summary>
    public static DockConfig Load()
    {
        DockConfig config = SettingsStore.Load<DockConfig>(SettingsStore.DockBlock, FilePath, Json) ?? new DockConfig();
        if (config.FixPackagedPaths()) config.Save();
        return config;
    }

    /// <summary>
    /// Ярлыки на exe программ из Microsoft Store (Claude, WhatsApp…) переводим на shell:AppsFolder:
    /// путь к exe содержит номер версии и перестаёт работать после обновления программы.
    /// </summary>
    private bool FixPackagedPaths()
    {
        bool changed = false;
        foreach (AppItem item in Pinned.Concat(Launchpad))
        {
            if (!PackagedApps.IsPackaged(item.Path)) continue;
            string stable = PackagedApps.StablePath(item.Path);
            if (stable == item.Path) continue;
            Log.Write($"ярлык {item.Path} → {stable}");
            item.Path = stable;
            changed = true;
        }
        return changed;
    }

    public void Save()
    {
        if (Frozen) return;
        SettingsStore.Save(SettingsStore.DockBlock, this, Json);
    }
}

internal static class Log
{
    private static readonly object Gate = new();

    private static readonly ErrorJournal Journal = new(System.IO.Path.Combine(
        WikarIsland.Services.AppSettings.DataDir, "error.log"));

    public static void Error(Exception ex) => Journal.Record("Dock", ex);
    public static void DesktopError(Exception ex) => Journal.Record("Desktop", ex);
    public static void AssistantError(Exception ex) => Journal.Record("Capsul", ex);

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DockConfig.Folder);
                string path = System.IO.Path.Combine(DockConfig.Folder, "log.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
        }
        catch
        {
            // журнал не важнее работы дока
        }
    }
}
