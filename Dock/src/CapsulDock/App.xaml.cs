using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using CapsulDock.Services;
using CapsulDock.Views;
using ManagedShell;
using ManagedShell.Common.Helpers;
using ManagedShell.WindowsTasks;
using WF = System.Windows.Forms;

namespace CapsulDock;

public partial class App : Application
{
    public static DockConfig Config { get; private set; } = null!;
    /// <summary>Погода — общий сервис ядра Капсулы (один запрос на весь Capsul Dock).</summary>
    public static WikarIsland.Services.WeatherService Weather => WikarIsland.App.Weather;
    /// <summary>«Что играет» — общий сервис ядра Капсулы.</summary>
    public static WikarIsland.Services.MediaService Media => WikarIsland.App.Media;
    public static SystemStats Stats { get; private set; } = null!;
    /// <summary>ManagedShell: окна программ, значки трея, скрытие панели задач Windows.</summary>
    public static ShellManager? Shell { get; private set; }
    /// <summary>Панели — по одной на каждый включённый монитор.</summary>
    public static List<DockWindow> Docks { get; } = new();

    /// <summary>Открылось или закрылось окно какой-то программы.</summary>
    public static event Action? TasksChanged;

    private static LaunchpadWindow? _launchpad;
    private static WidgetGalleryWindow? _gallery;
    private static readonly List<DesktopWidgetWindow> DesktopWidgets = new();
    private static Mutex? _instance;
    private static WF.NotifyIcon? _tray;
    private static readonly DispatcherTimer TasksDebounce = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private static readonly DispatcherTimer DisplayDebounce = new() { Interval = TimeSpan.FromSeconds(1.5) };
    // корзина в доке: значок «пустая/полная» меняется, когда в неё что-то удалили или её очистили
    private static readonly DispatcherTimer RecycleWatch = new() { Interval = TimeSpan.FromSeconds(3) };
    private static bool? _recycleEmpty;

    protected override void OnStartup(StartupEventArgs e)
    {
        // распакованная новая версия: заменить файлы дока и запустить его
        if (WikarIsland.Services.UpdateService.TryApplyUpdate(e.Args))
        {
            Shutdown();
            return;
        }

        // перезапуск (из настроек Капсулы, от администратора): ждём, пока старый экземпляр закроется
        int waitIndex = Array.IndexOf(e.Args, "--wait-for");
        if (waitIndex >= 0 && waitIndex + 1 < e.Args.Length && int.TryParse(e.Args[waitIndex + 1], out int oldPid))
        {
            // окон ещё нет, ждать здесь безопасно: без этого новый экземпляр не получит мьютекс и сразу закроется
            try
            {
                using var old = System.Diagnostics.Process.GetProcessById(oldPid);
                old.WaitForExit(10000);
            }
            catch { /* уже закрылся */ }
        }

        _instance = new Mutex(true, "CapsulDock.SingleInstance", out bool first);
        if (!first)
        {
            // второй запуск (например, ярлык) — открываем помощника в уже работающем доке
            SignalRunningInstance();
            Shutdown();
            return;
        }

        base.OnStartup(e);
        RecycleWatch.Tick += (_, _) =>
        {
            if (Config is null || !Config.Pinned.Any(a => string.Equals(a.Path, SystemItems.RecycleBin, StringComparison.OrdinalIgnoreCase))) return;
            bool empty = SystemItems.RecycleBinEmpty();
            if (_recycleEmpty != null && _recycleEmpty != empty)
            {
                IconLoader.Forget(SystemItems.RecycleBin);
                RebuildDocks();
            }
            _recycleEmpty = empty;
        };
        RecycleWatch.Start();
        DispatcherUnhandledException += (_, ev) =>
        {
            Log.Error(ev.Exception);
            ev.Handled = true; // док не должен падать из-за одной ошибки
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
        {
            if (ev.ExceptionObject is Exception ex) Log.Error(ex);
            // что бы ни случилось — панель задач Windows вернуть
            RestoreTaskbar();
        };

        Config = DockConfig.Load();
        if (!Config.FirstRunDone) FirstRun();
        Migrate();
        ClaudeUsage.Init();

        // погода и музыка — сервисы ядра Капсулы: запускаем их сразу, даже если само ядро стартует позже
        WikarIsland.App.StartShared(MigrateWeatherCity);
        Stats = new SystemStats();
        StartShell();

        ReconcileDocks();
        Stats.Start();
        SettingsBackup.Start(); // автокопия настроек раз в день (если выбрана папка)

        if (Config.ShowDesktopWidgets) foreach (DesktopWidgetConfig w in Config.DesktopWidgets) ShowDesktopWidget(w);
        CapsScreenWindow.Apply();

        ApplyTaskbar();
        AutoStart.Apply(Config.AutoStart);
        CreateTray();
        ApplySearchHotkey(out _);
        ApplyOverviewHotkey(out _);
        HotCorners.Apply();
        Services.Phone.PhoneService.Apply();
        // значок телефона в доке появляется после первого сопряжения и исчезает после отмены
        int pairedPhones = Config.PhoneDevices.Count;
        Services.Phone.PhoneService.Changed += () =>
        {
            int now = Config.PhoneDevices.Count;
            if ((now > 0) == (pairedPhones > 0)) return;
            pairedPhones = now;
            RebuildDocks();
        };
        SpaceHook.Pressed += fg => Current.Dispatcher.BeginInvoke(() => QuickLookWindow.ShowSelected(fg));
        ApplyQuickLook(out _);
        ListenForSecondInstance();
        StartCapsul();
        // температура CPU без прав администратора — от помощника CapsulSensors (если включён в настройках)
        WikarIsland.Services.SystemMonitorService.External = SensorBridge.Read;
        WikarIsland.Services.SystemMonitorService.EnableSensorsInstead = () => ShowSettings("general", "ДАТЧИК ТЕМПЕРАТУРЫ ПРОЦЕССОРА");
        _ = System.Threading.Tasks.Task.Run(SensorBridge.StartIfInstalled);

        // подключили или отключили монитор — панели появляются и исчезают сами
        DisplayDebounce.Tick += (_, _) =>
        {
            DisplayDebounce.Stop();
            ReconcileDocks();
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            DisplayDebounce.Stop();
            DisplayDebounce.Start();
        }));
    }

    private static void FirstRun()
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Config.Pinned.Add(new AppItem { Path = explorer, Name = "Проводник" });
        Config.FirstRunDone = true;
        Config.ShowMusic = false;
        Config.ConfigVersion = 5;
        Config.Save();
    }

    /// <summary>
    /// 0.33: у дока и ядра была своя погода и свой город. Теперь город один — в настройках ядра;
    /// если там пусто, а в доке город выбран — переносим его.
    /// </summary>
    private static void MigrateWeatherCity(WikarIsland.Services.AppSettings s)
    {
        if (s.WeatherLat != null || Config.WeatherLat == null) return;
        s.WeatherCity = Config.WeatherCity;
        s.WeatherLat = Config.WeatherLat;
        s.WeatherLon = Config.WeatherLon;
        s.Save();
    }

    private static void Migrate()
    {
        if (Config.ConfigVersion < 5)
        {
            if (Config.ConfigVersion < 3) Config.HideTaskbar = true;
            Config.CapsScreen.Enabled = false;
            Config.ConfigVersion = 5;
            Config.Save();
        }
    }

    // ---------- ManagedShell: окна и трей ----------

    private static void StartShell()
    {
        try
        {
            EnvironmentHelper.IsAppRunningAsShell = Native.GetShellWindow() == IntPtr.Zero;
            Shell = new ShellManager(ShellManager.DefaultShellConfig);
            if (Shell.Tasks?.GroupedWindows is { } windows)
                windows.CollectionChanged += (_, _) => Current.Dispatcher.BeginInvoke(new Action(QueueTasksChanged));
            TasksDebounce.Tick += (_, _) =>
            {
                TasksDebounce.Stop();
                TasksChanged?.Invoke();
            };
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Shell = null; // док работает и без списка окон и трея
        }
    }

    private static void QueueTasksChanged()
    {
        TasksDebounce.Stop();
        TasksDebounce.Start();
    }

    /// <summary>Запущенные программы с окнами (как на панели задач), сгруппированные по программе.</summary>
    public static List<RunningApp> RunningApps()
    {
        var result = new List<RunningApp>();
        if (Shell?.Tasks?.GroupedWindows == null) return result;
        int own = Environment.ProcessId;
        var byKey = new Dictionary<string, RunningApp>();
        try
        {
            foreach (object o in Shell.Tasks.GroupedWindows)
            {
                if (o is not ApplicationWindow w || w.ProcId == (uint)own) continue;
                var app = new RunningApp(w);
                if (!byKey.TryGetValue(app.Key, out RunningApp? existing))
                {
                    byKey[app.Key] = existing = app;
                    result.Add(app);
                }
                existing.Windows.Add(w);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        return result;
    }

    public static bool IsOwnWindow(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    // ---------- панели на мониторах ----------

    /// <summary>Создать панели на новых мониторах, убрать — с отключённых и выключенных в настройках.</summary>
    public static void ReconcileDocks()
    {
        List<MonitorInfo> monitors = Monitors.All();
        if (monitors.Count == 0) return;
        var wanted = monitors.Where(m => !Config.DisabledMonitors.Contains(m.Device)).ToList();
        // все мониторы выключены — хотя бы основной оставляем, иначе док не открыть
        if (wanted.Count == 0) wanted.Add(monitors.FirstOrDefault(m => m.Primary) ?? monitors.First());

        foreach (DockWindow d in Docks.ToList())
        {
            if (wanted.Any(m => m.Device == d.Device)) continue;
            Docks.Remove(d);
            d.Close();
        }
        foreach (MonitorInfo m in wanted)
        {
            DockWindow? d = Docks.FirstOrDefault(x => x.Device == m.Device);
            if (d == null)
            {
                d = new DockWindow(m);
                Docks.Add(d);
                d.Show();
            }
            else
            {
                d.Reposition();
            }
        }
    }

    public static void SetMonitorEnabled(string device, bool enabled)
    {
        Config.DisabledMonitors.Remove(device);
        if (!enabled) Config.DisabledMonitors.Add(device);
        Config.Save();
        ReconcileDocks();
    }

    /// <summary>Горячая клавиша быстрого поиска (Alt+Пробел по умолчанию). false — сочетание неверное или занято.</summary>
    public static bool ApplySearchHotkey(out string error)
    {
        error = "";
        if (!Config.SearchEnabled)
        {
            GlobalHotkeys.Clear(GlobalHotkeys.Search);
            return true;
        }
        bool ok = GlobalHotkeys.Set(GlobalHotkeys.Search, Config.SearchHotkey, SearchWindow.Toggle, out error);
        if (!ok) Log.Write($"быстрый поиск: {Config.SearchHotkey} — {error}");
        return ok;
    }

    /// <summary>Горячая клавиша обзора окон (Ctrl+Alt+W по умолчанию).</summary>
    public static bool ApplyOverviewHotkey(out string error)
    {
        error = "";
        if (!Config.OverviewEnabled)
        {
            GlobalHotkeys.Clear(GlobalHotkeys.Overview);
            return true;
        }
        bool ok = GlobalHotkeys.Set(GlobalHotkeys.Overview, Config.OverviewHotkey, () => WindowOverview.Toggle(), out error);
        if (!ok) Log.Write($"обзор окон: {Config.OverviewHotkey} — {error}");
        return ok;
    }

    /// <summary>Быстрый просмотр: перехват пробела в Проводнике и необязательная горячая клавиша.</summary>
    public static bool ApplyQuickLook(out string error)
    {
        error = "";
        bool space = Config.QuickLookEnabled && Config.QuickLookSpace;
        if (space && !SpaceHook.Running) SpaceHook.Start();
        else if (!space && SpaceHook.Running) SpaceHook.Stop();
        if (!Config.QuickLookEnabled || string.IsNullOrWhiteSpace(Config.QuickLookHotkey))
        {
            GlobalHotkeys.Clear(GlobalHotkeys.QuickLook);
            return true;
        }
        bool ok = GlobalHotkeys.Set(GlobalHotkeys.QuickLook, Config.QuickLookHotkey,
            () => QuickLookWindow.ShowSelected(Native.GetForegroundWindow()), out error);
        if (!ok) Log.Write($"быстрый просмотр: {Config.QuickLookHotkey} — {error}");
        return ok;
    }

    internal static void RefreshGlass()
    {
        foreach (var dock in Docks) dock.RefreshGlass();
        _assistant?.ApplyGlass(Config.GlassTransparency);
    }

    public static void RebuildDocks()
    {
        foreach (DockWindow d in Docks) d.Rebuild();
    }

    public static void RepositionDocks()
    {
        foreach (DockWindow d in Docks) d.Reposition();
    }

    public static void Pin(AppItem item, int index = -1)
    {
        if (string.IsNullOrWhiteSpace(item.Path)) return;
        if (Config.Pinned.Any(a => string.Equals(a.Path, item.Path, StringComparison.OrdinalIgnoreCase) && a.Args == item.Args)) return;
        if (index < 0 || index > Config.Pinned.Count) Config.Pinned.Add(item);
        else Config.Pinned.Insert(index, item);
        Config.Save();
        RebuildDocks();
    }

    public static void Unpin(AppItem item)
    {
        Config.Pinned.Remove(item);
        Config.Save();
        RebuildDocks();
    }

    // ---------- окна ----------

    public static void ToggleLaunchpad()
    {
        if (_launchpad is { IsVisible: true })
        {
            _launchpad.CloseAnimated();
            return;
        }
        _launchpad ??= new LaunchpadWindow();
        _launchpad.ShowAnimated();
    }

    /// <summary>Настройки дока теперь в «Центре Капсулы»: открыть его на разделе (по умолчанию «Док и панель»).</summary>
    public static void ShowSettings() => ShowSettings("dock");

    public static void ShowSettings(string section, string? focus = null) => CenterWindow.Open(section, focus);

    /// <summary>Ярлыки Launchpad изменились (например, добавили из дока) — перерисовать, если окно уже создано.</summary>
    public static void LaunchpadChanged() => _launchpad?.Reload();

    // ---------- виджеты на рабочем столе ----------

    public static void ShowWidgetGallery()
    {
        if (_gallery == null)
        {
            _gallery = new WidgetGalleryWindow();
            _gallery.Closed += (_, _) => _gallery = null;
            _gallery.Show();
        }
        _gallery.Activate();
    }

    /// <summary>Новый виджет — в середину монитора, где сейчас курсор.</summary>
    public static void SetDesktopWidgets(bool enabled)
    {
        if (Config.ShowDesktopWidgets == enabled) return;
        Config.ShowDesktopWidgets = enabled;
        Config.Save();
        if (enabled)
            foreach (var item in Config.DesktopWidgets) ShowDesktopWidget(item);
        else
        {
            foreach (var window in DesktopWidgets.ToArray()) window.Close();
            DesktopWidgets.Clear();
        }
        DesktopWidgetsChanged?.Invoke();
    }

    public static void AddDesktopWidget(string kind)
    {
        SetDesktopWidgets(true);
        MonitorInfo m = Monitors.UnderCursor();
        var cfg = new DesktopWidgetConfig
        {
            Kind = kind,
            X = m.Work.Left + m.Work.Width / 2 - (int)(180 * m.Scale),
            Y = m.Work.Top + m.Work.Height / 2 - (int)(150 * m.Scale),
        };
        Config.DesktopWidgets.Add(cfg);
        Config.Save();
        ShowDesktopWidget(cfg);
    }

    private static void ShowDesktopWidget(DesktopWidgetConfig cfg)
    {
        try
        {
            var w = new DesktopWidgetWindow(cfg);
            DesktopWidgets.Add(w);
            w.PlaceAndShow();
            SyncDesktopWidgets();
            DesktopWidgetsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>
    /// Виджеты рабочего стола на мониторе Капс-экрана прячутся, пока режим включён, и возвращаются при выключении.
    /// Их настройки не меняются; на других мониторах виджеты не трогаем.
    /// </summary>
    public static void SyncDesktopWidgets()
    {
        bool enabled = Config.CapsScreen.Enabled && !string.IsNullOrEmpty(Config.CapsScreen.Device);
        Native.RECT? screen = CapsScreenWindow.ScreenBounds();
        foreach (DesktopWidgetWindow w in DesktopWidgets)
        {
            bool? hide = CapsDesktopWidgets.ShouldHide(enabled, screen != null, screen is Native.RECT b && w.CenterIn(b));
            if (hide == true && w.IsVisible) w.Hide();
            else if (hide == false && !w.IsVisible) w.PlaceAndShow();
        }
    }

    /// <summary>Виджеты на рабочем столе — для «Центра Капсулы» → «Виджеты».</summary>
    public static IReadOnlyList<DesktopWidgetWindow> DesktopWidgetWindows => DesktopWidgets;

    /// <summary>Список виджетов изменился (добавили или убрали).</summary>
    public static event Action? DesktopWidgetsChanged;

    public static void RemoveDesktopWidget(DesktopWidgetWindow w)
    {
        Config.DesktopWidgets.Remove(w.Config);
        Config.Save();
        DesktopWidgets.Remove(w);
        w.Close();
        DesktopWidgetsChanged?.Invoke();
    }

    // ---------- панель задач Windows ----------

    /// <summary>Пока работает док, панель задач Windows спрятана целиком (на всех мониторах) и не выезжает.</summary>
    public static void ApplyTaskbar()
    {
        try
        {
            if (Shell != null) Shell.ExplorerHelper.HideExplorerTaskbar = Config.HideTaskbar;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        RepositionDocks();
    }

    private static void RestoreTaskbar()
    {
        try
        {
            if (Shell != null) Shell.ExplorerHelper.HideExplorerTaskbar = false;
        }
        catch
        {
            // при аварийном выходе — что получится
        }
    }

    // ---------- трей ----------

    private static Capsule.Desktop.MainWindow? _assistant;

    private static Capsule.Monitor.SystemSnapshot? ReadHostStats()
    {
        var sample = Stats.Sample;
        var sensors = WikarIsland.App.SystemMonitor?.Current;
        if (sample == null || sensors?.Gpu is not { } gpu ||
            DateTimeOffset.UtcNow - sensors.CapturedAt > TimeSpan.FromSeconds(4)) return sample;

        const double gib = 1073741824d;
        return sample with
        {
            GpuPercent = gpu.Load ?? sample.GpuPercent,
            GpuTemperatureCelsius = gpu.Temperature,
            GpuMemoryUsedBytes = gpu.MemoryUsedGb * gib,
            GpuMemoryTotalBytes = gpu.MemoryTotalGb * gib
        };
    }

    internal static readonly Capsule.Core.AssistantStateService AssistantState = new();

    private static Rect AssistantWorkArea(IntPtr handle)
    {
        var monitor = Native.MonitorFromWindow(handle, 2);
        var screen = Monitors.All().FirstOrDefault(m => m.Handle == monitor) ?? Monitors.UnderCursor();
        var bounds = screen.Work;
        double scale = screen.Scale;
        return new Rect(bounds.Left / scale, bounds.Top / scale, bounds.Width / scale, bounds.Height / scale);
    }

    private static void ShowAssistant() => OpenAssistant(false);

    internal static bool AssistantVisible => _assistant?.IsVisible == true;
    internal static void ReturnToChat() => _assistant?.ShowChat();
    internal static void CloseAssistant() => _assistant?.Close();

    internal static void OpenAssistant(bool compact)
    {
        var window = GetAssistant();
        window?.ShowChat();
        window?.ShowMode(compact);
    }

    internal static void OnNameHeard()
    {
        if (!WikarIsland.App.Started || !WikarIsland.App.Settings.NeuralCoreAutoOpen) return;
        var window = GetAssistant(false);
        window?.ShowChat();
        SyncVoice();
    }

    private static async System.Threading.Tasks.Task<bool> WaitForName(System.Threading.CancellationToken token)
    {
        if (!WikarIsland.App.Started || !WikarIsland.App.Settings.VoiceEnabled ||
            WikarIsland.App.Voice.State == WikarIsland.Services.VoiceState.Off)
        {
            ShowSettings("assistant");
            return false;
        }
        if (WikarIsland.App.Settings.MicMuted) { ShowSettings("control"); return false; }
        return await WikarIsland.App.Voice.WaitForNameAsync(token);
    }

    private static void ResumeWake()
    {
        if (WikarIsland.App.Started && WikarIsland.App.Settings.VoiceEnabled)
            WikarIsland.App.Voice.Start();
    }

    internal static void SyncVoice()
    {
        var voice = WikarIsland.App.Voice;
        var state = voice.State switch
        {
            WikarIsland.Services.VoiceState.Listening => Capsule.Core.AssistantState.Listening,
            WikarIsland.Services.VoiceState.Thinking => Capsule.Core.AssistantState.Thinking,
            WikarIsland.Services.VoiceState.Speaking => Capsule.Core.AssistantState.Speaking,
            _ => Capsule.Core.AssistantState.Standby
        };
        if (_assistant != null) _assistant.ReportVoice(state, voice.Text);
        else AssistantState.Set(state);
    }

    internal static Capsule.Desktop.MainWindow? GetAssistant(bool activate = true)
    {
        try
        {
            if (_assistant is null)
            {
                var window = new Capsule.Desktop.MainWindow(new Capsule.Monitor.SharedSystemMonitor(
                    ReadHostStats, Capsule.Monitor.SharedSystemMonitor.ReadNvidiaAsync), new DesktopSettingsStore(), Log.DesktopError)
                {
                    ReadCard = ReadDesktopCard, WorkAreaForWindow = AssistantWorkArea,
                    ShowActivated = activate, OpenSettings = key => ShowSettings(key),
                    FishAudio = DockFishAudio,
                    WaitForName = WaitForName, ResumeWake = ResumeWake,
                    IsWaiting = () => WikarIsland.App.Started && !WikarIsland.App.Settings.MicMuted &&
                        WikarIsland.App.Voice.State != WikarIsland.Services.VoiceState.Off,
                    AssistantName = () => WikarIsland.Services.AssistantName.Name, OpenDashboard = () =>
                    {
                        if (WikarIsland.App.Started) WikarIsland.App.Panel.ShowTab("home", true);
                        else ShowSettings("control");
                    }
                };
                window.ResponseReady += russian =>
                {
                    if (!WikarIsland.App.Started) return;
                    WikarIsland.App.Notifications.Publish(new WikarIsland.Services.NotificationItem
                    {
                        AppId = "capsul.desktop",
                        AppName = "Capsul 2.0",
                        Title = "Neural Core",
                        Body = russian ? "Ответ готов" : "Response ready",
                        Time = DateTime.Now,
                        Click = ShowAssistant
                    });
                };
                window.VisualStateChanged += AssistantState.Set;
                window.Closed += (_, _) =>
                {
                    window.VisualStateChanged -= AssistantState.Set;
                    AssistantState.Set(Capsule.Core.AssistantState.Standby);
                    _assistant = null;
                };
                window.Loaded += async (_, _) =>
                {
                    try { await window.StartServicesAsync(); }
                    catch (Exception ex) { Log.DesktopError(ex); }
                };
                window.ApplyGlass(Config.GlassTransparency);
                MigrateFishAudioKey(window.CurrentSettings);
                _assistant = window;
                window.Show();
            }
            if (_assistant.WindowState == WindowState.Minimized)
                _assistant.WindowState = WindowState.Normal;
            if (WikarIsland.App.Started) WikarIsland.App.Pill.UpdateActivity();
            if (activate) _assistant.Activate();
            return _assistant;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            MessageBox.Show("Не удалось открыть помощника. Проверьте журнал Capsul.", "Capsul 2.0");
            return null;
        }
    }

    /// <summary>Голос Fish Audio для окна помощника — из раздела «Голос» (один ключ на всю программу).</summary>
    private static Capsule.Desktop.FishAudioVoice? DockFishAudio()
    {
        if (!WikarIsland.App.Started) return null;
        if (_assistant != null) MigrateFishAudioKey(_assistant.CurrentSettings);
        var s = WikarIsland.App.Settings;
        return new Capsule.Desktop.FishAudioVoice(s.FishKey, WikarIsland.Services.FishAudioTts.VoiceId(s.FishVoiceId),
            s.FishModel.Length > 0 ? s.FishModel : WikarIsland.Services.FishAudioTts.DefaultModel,
            WikarIsland.Services.FishAudioTts.Latency);
    }

    /// <summary>
    /// Раньше у окна помощника был свой ключ Fish Audio (раздел «Чат и диктовка»). Если в «Голосе» ключа нет,
    /// а старый есть — переносим его один раз, чтобы озвучка не пропала.
    /// </summary>
    private static bool _fishKeyMigrated;

    private static void MigrateFishAudioKey(Capsule.Desktop.CapsuleSettings old)
    {
        // ядро может запуститься позже окна — тогда перенос сделает первый запрос голоса
        if (_fishKeyMigrated || !WikarIsland.App.Started) return;
        _fishKeyMigrated = true;
        try
        {
            var s = WikarIsland.App.Settings;
            if (s.FishKey.Length > 0 || old.FishAudioApiKeyProtected.Length == 0) return;
            string key = old.FishAudioApiKey;
            if (key.Length == 0) return;
            s.FishKey = key;
            if (s.FishVoiceId.Length == 0) s.FishVoiceId = old.FishAudioVoiceId;
            if (s.FishModel.Length == 0) s.FishModel = old.FishAudioModel;
            s.Save();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    internal static void SetActivity(string? text, Action? action) => _assistant?.SetActivity(text, action);

    internal static void Notify(WikarIsland.Services.NotificationItem item)
    {
        if (_tray == null || string.IsNullOrWhiteSpace(item.Title)) return;
        try { _tray.ShowBalloonTip(6000, "Capsul", item.Title, WF.ToolTipIcon.Info); }
        catch (Exception ex) { Log.Error(ex); }
    }

    private static void CreateTray()
    {
        var menu = new WF.ContextMenuStrip();
        menu.Items.Add("Открыть Capsul", null, (_, _) => ShowAssistant());
        menu.Items.Add("Launchpad", null, (_, _) => ToggleLaunchpad());
        menu.Items.Add("Настройки", null, (_, _) => ShowSettings("control"));
        // микрофон помощника — выключить/включить из трея
        var mic = new WF.ToolStripMenuItem("Выключить микрофон");
        mic.Click += (_, _) =>
        {
            if (WikarIsland.App.Started) WikarIsland.App.Voice.SetMuted(!WikarIsland.App.Settings.MicMuted);
        };
        menu.Opening += (_, _) =>
        {
            mic.Enabled = WikarIsland.App.Started && WikarIsland.App.Voice.State != WikarIsland.Services.VoiceState.Off;
            mic.Text = WikarIsland.App.Started && WikarIsland.App.Settings.MicMuted ? "Включить микрофон" : "Выключить микрофон";
        };
        menu.Items.Add(mic);
        menu.Items.Add(new WF.ToolStripSeparator());
        WikarIsland.App.AddTrayItems(menu);
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Quit());
        _tray = new WF.NotifyIcon
        {
            Icon = TrayIcon.Create(),
            Text = "Capsul Dock",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.BalloonTipClicked += (_, _) => ShowAssistant();
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == WF.MouseButtons.Left) ShowAssistant();
        };
    }

    public static void Quit()
    {
        try { PluginHost.StopAll(); } catch (Exception ex) { Log.Error(ex); }
        try { Services.Phone.PhoneService.Stop(); } catch (Exception ex) { Log.Error(ex); }
        try { WikarIsland.App.Shutdown(); } catch (Exception ex) { Log.Error(ex); }
        RestoreTaskbar();
        foreach (DockWindow d in Docks) d.ReleaseAppBar();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        try { Shell?.Dispose(); } catch (Exception ex) { Log.Error(ex); }
        Shell = null;
        Current.Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        RestoreTaskbar();
        Stats?.Dispose();
        base.OnExit(e);
    }

    // ---------- ядро Капсулы ----------

    private static DispatcherTimer? _capsulWait;

    /// <summary>
    /// Запуск Капсулы внутри дока. Если рядом работает сама Капсула (WikarIsland.exe) — ждём, пока её закроют:
    /// две капсулы сразу — это две пилюли, два микрофона на «Капсулку» и общие горячие клавиши.
    /// </summary>
    private static void StartCapsul()
    {
        WikarIsland.App.QuitRequested = Quit;
        if (!CapsulRunning())
        {
            WikarIsland.App.Start();
            return;
        }
        MessageBox.Show(
            "Сейчас запущена сама Капсула (Wikar Dynamic Capsul).\n\n" +
            "Капсула в доке включится сама, как только вы её закроете: значок Капсулы в трее → «Выход».\n\n" +
            "Чтобы это окно не появлялось при входе в Windows, выключите автозапуск в настройках самой Капсулы.",
            "Capsul Dock", MessageBoxButton.OK, MessageBoxImage.Information);
        _capsulWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _capsulWait.Tick += (_, _) =>
        {
            if (CapsulRunning()) return;
            _capsulWait.Stop();
            WikarIsland.App.Start();
        };
        _capsulWait.Start();
    }

    private static bool CapsulRunning()
    {
        try
        {
            System.Diagnostics.Process[] list = System.Diagnostics.Process.GetProcessesByName("WikarIsland");
            foreach (System.Diagnostics.Process p in list) p.Dispose();
            return list.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    // ---------- второй экземпляр ----------

    private static EventWaitHandle? _signal;

    private static void ListenForSecondInstance()
    {
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, "CapsulDock.ShowLaunchpad");
        var t = new Thread(() =>
        {
            while (_signal.WaitOne())
                Current.Dispatcher.BeginInvoke(new Action(ShowAssistant));
        }) { IsBackground = true };
        t.Start();
    }

    private static void SignalRunningInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting("CapsulDock.ShowLaunchpad", out EventWaitHandle? h)) h.Set();
        }
        catch
        {
            // первый экземпляр ещё запускается
        }
    }
}
