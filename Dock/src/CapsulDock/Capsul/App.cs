using System;
using System.IO;
using System.Windows;
using WikarIsland.Services;
using WikarIsland.Views;
using WF = System.Windows.Forms;

namespace WikarIsland;

/// <summary>
/// Ядро Капсулы внутри Capsul Dock (бывший App.xaml.cs Капсулы, без VPN и zapret).
/// Все сервисы — те же статические свойства App.*, что и в самой Капсуле, поэтому код Капсулы
/// переносится сюда почти без правок. Окно приложения, трей и выход — у дока (CapsulDock.App).
/// </summary>
public static class App
{
    public static AppSettings Settings { get; private set; } = null!;
    public static PillWindow Pill { get; private set; } = null!;
    public static PanelWindow Panel { get; private set; } = null!;
    public static MediaService Media { get; private set; } = null!;
    public static MusicHub Music { get; private set; } = null!;
    public static WeatherService Weather { get; private set; } = null!;
    public static AudioService Audio { get; private set; } = null!;
    public static NotificationService Notifications { get; private set; } = null!;
    public static ClipboardService ClipboardHistory { get; private set; } = null!;
    public static SteamService Steam { get; private set; } = null!;
    public static PowerTimerService PowerTimer { get; private set; } = null!;
    public static NotesService Notes { get; private set; } = null!;
    public static RecorderService Recorder { get; private set; } = null!;
    public static AudioRecorderService AudioRecorder { get; private set; } = null!;
    public static SystemMonitorService SystemMonitor { get; private set; } = null!;
    public static UpdateService Updater { get; private set; } = null!;
    public static FocusTimerService FocusTimer { get; private set; } = null!;
    public static ReminderService Reminders { get; private set; } = null!;
    public static GameService Game { get; private set; } = null!;
    public static DownloadService Downloads { get; private set; } = null!;
    public static WatchService Watch { get; } = new();
    public static Initiative Initiative { get; } = new();
    public static SpeechService Speech { get; private set; } = null!;
    public static VoiceService Voice { get; private set; } = null!;
    public static AudioDucker Ducker { get; private set; } = null!;
    public static AssistantService Assistant { get; private set; } = null!;
    public static SpectrumService Spectrum { get; } = new();
    public static DeviceBatteryService Batteries { get; private set; } = null!;
    public static TabletBridge? Tablet { get; private set; }
    public static GoogleService Google { get; private set; } = null!;

    /// <summary>Ядро запущено (до этого окна Капсулы ещё не созданы).</summary>
    public static bool Started { get; private set; }

    /// <summary>
    /// Капсула внутри Capsul Dock без своей пилюли сверху экрана: её место — глаза в доке. Пилюля остаётся только
    /// карточкой событий над глазами (уведомления, таймер, запись, громкость, смена трека, загрузки), голос — в окне ядра.
    /// </summary>
    public static bool DockMode { get; set; }

    /// <summary>Где в доке глаза (DIP, координаты экрана): от них открывается панель и над ними всплывает карточка.</summary>
    public static Func<Rect?>? DockAnchor { get; set; }

    /// <summary>Поменялись настройки капсулы (стиль глаз и т. п.) — док обновляет свои глаза.</summary>
    public static Action? EyesChanged { get; set; }

    /// <summary>Выход из программы целиком — его выполняет док (вернуть панель задач, убрать трей и т. д.).</summary>
    public static Action? QuitRequested { get; set; }

    private static Application Current => Application.Current;
    private static ResourceDictionary Resources => Application.Current.Resources;

    /// <summary>
    /// Сервисы, общие для дока и ядра: погода и «что играет». Док запускает их сразу при старте —
    /// виджеты дока работают, даже пока само ядро ждёт (например, закрытия отдельной Капсулы).
    /// </summary>
    /// <param name="prepare">Перенос старых настроек дока в настройки ядра — до первого обновления погоды.</param>
    public static void StartShared(Action<AppSettings>? prepare = null)
    {
        if (Media != null) return;
        ImportFromCapsul();
        Settings ??= AppSettings.Load();
        if (prepare != null) Safe("перенос настроек дока", () => prepare(Settings));
        Media = new MediaService();
        Weather = new WeatherService();
    }

    /// <summary>Запуск ядра из дока. Ошибка не роняет док: пишется в лог Капсулы.</summary>
    public static void Start()
    {
        if (Started) return;
        try
        {
            StartShared();
            StartApp();
            Started = true;
        }
        catch (Exception ex)
        {
            LogError(new InvalidOperationException("Ядро Капсулы не запустилось", ex));
        }
    }

    /// <summary>
    /// Первый запуск: переносим настройки самой Капсулы (ключи ИИ, голос, город, заметки…),
    /// чтобы не настраивать всё заново. Сама Капсула при этом не трогается.
    /// </summary>
    private static void ImportFromCapsul()
    {
        try
        {
            // настройки Капсулы уже есть — в общем файле или в старом отдельном (его перенесёт AppSettings.Load)
            if (CapsulDock.Services.SettingsStore.Has(CapsulDock.Services.SettingsStore.CapsulBlock)
                || File.Exists(CapsulDock.Services.SettingsStore.LegacyCapsulPath)) return;
            string from = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WikarIsland");
            if (!File.Exists(Path.Combine(from, "settings.json"))) return;
            Directory.CreateDirectory(AppSettings.DataDir);
            foreach (string file in Directory.GetFiles(from, "*.json"))
                File.Copy(file, Path.Combine(AppSettings.DataDir, Path.GetFileName(file)), overwrite: false);

            // входы в Яндекс Музыку, YouTube, ИИ-чаты — профиль WebView2 (если Капсула сейчас не держит его файлы)
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string webFrom = Path.Combine(local, "WikarIsland", "WebView2");
            string webTo = Path.Combine(local, "CapsulDock", "WebView2");
            if (Directory.Exists(webFrom) && !Directory.Exists(webTo)
                && System.Diagnostics.Process.GetProcessesByName("WikarIsland").Length == 0)
                CopyDir(webFrom, webTo);
        }
        catch (Exception ex)
        {
            LogError(new InvalidOperationException("Перенос настроек из Капсулы", ex));
        }
    }

    private static void CopyDir(string from, string to)
    {
        foreach (string dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            try { File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true); }
            catch { /* занятый файл (кэш) — без него */ }
        }
    }

    /// <summary>
    /// Запуск модуля, который может не работать в урезанных сборках Windows (нет нужных компонентов):
    /// ошибка пишется в лог, остальной остров продолжает работать.
    /// </summary>
    private static void Safe(string module, Action start)
    {
        try
        {
            start();
        }
        catch (Exception ex)
        {
            LogError(new InvalidOperationException($"Модуль «{module}» не запустился", ex));
        }
    }

    private static void StartApp()
    {
        // Windows 10 старше 1809 (сборка 17763) не умеет системные функции, на которых держится остров
        if (Environment.OSVersion.Version.Build < 17763)
            throw new PlatformNotSupportedException(
                $"Нужна Windows 10 версии 1809 (сборка 17763) или новее, а здесь сборка {Environment.OSVersion.Version.Build}. Обнови Windows.");

        Settings ??= AppSettings.Load();
        Theme.Install(Resources);
        MigrateAiModel();
        // Ctrl+Alt+Пробел в доке открывает Launchpad — панель Капсулы переезжает на Ctrl+Alt+C
        if (string.Equals(Settings.Hotkey, "Ctrl+Alt+Space", StringComparison.OrdinalIgnoreCase))
        {
            Settings.Hotkey = "Ctrl+Alt+C";
            Settings.Save();
        }
        // ключ Groq переносим в отдельное поле слуха — чтобы смена «мозга» (Ollama, Gemini) не выключала Whisper
        if (Settings.GroqKey.Length == 0 && Settings.AiBaseUrl.Contains("groq.com", StringComparison.OrdinalIgnoreCase) && Settings.AiKey.Length > 0)
        {
            Settings.GroqKey = Settings.AiKey;
            Settings.Save();
        }
        AssistantIdentity.Apply(); // своё имя помощника — слово-активатор
        System.Threading.Tasks.Task.Run(UpdateService.CleanupAfterUpdate);
        // автозапуск — у дока (CapsulDock.Services.AutoStart), здесь не трогаем

        // Media и Weather уже работают — их запускает StartShared вместе с доком
        Music = new MusicHub();
        Audio = new AudioService();
        Notifications = new NotificationService();
        ClipboardHistory = new ClipboardService();
        Steam = new SteamService();
        PowerTimer = new PowerTimerService();
        Notes = new NotesService();
        Recorder = new RecorderService();
        AudioRecorder = new AudioRecorderService();
        SystemMonitor = new SystemMonitorService();
        Updater = new UpdateService();
        FocusTimer = new FocusTimerService();
        Reminders = new ReminderService();
        Game = new GameService();
        Downloads = new DownloadService();
        Speech = new SpeechService();
        Voice = new VoiceService();
        Ducker = new AudioDucker();
        Assistant = new AssistantService();
        Batteries = new DeviceBatteryService();
        Google = new GoogleService();

        Panel = new PanelWindow();
        Pill = new PillWindow();
        Pill.Show();

        Media.Changed += () =>
        {
            Pill.UpdateMedia();
            Panel.UpdateMedia();
        };
        Weather.Changed += () =>
        {
            Pill.UpdateWeather();
            Panel.UpdateWeather();
        };
        Notifications.Arrived += item =>
        {
            if (FocusService.Active) Pill.CountMissed(); // «Не беспокоить»: только в истории
            else Pill.ShowNotification(item);
        };
        FocusTimer.Changed += () =>
        {
            Pill.UpdateFocus();
            Panel.UpdateFocus();
        };
        FocusTimer.Finished += (title, body) => Pill.ShowNotification(new NotificationItem
        {
            AppId = "wikar.timer",
            AppName = "Таймер",
            Title = title,
            Body = body,
            Time = DateTime.Now,
            Click = () => Panel.ShowFocus(),
        });
        Reminders.Changed += () => Panel.UpdateFocus();
        Reminders.Fired += r =>
        {
            FocusTimerService.PlayChime();
            Pill.ShowNotification(new NotificationItem
            {
                AppId = "wikar.reminder",
                AppName = "Напоминание",
                Title = r.Text,
                Body = (r.Repeat != "none" ? $"Повтор: {r.RepeatName} · " : "") + "нажми, чтобы отложить на 10 минут",
                Time = DateTime.Now,
                Click = () =>
                {
                    if (r.Repeat == "none") Reminders.Snooze(r, 10);
                    else Reminders.Add(r.Text, DateTime.Now.AddMinutes(10), snooze: true);
                },
            });
        };
        Notifications.HistoryChanged += () =>
        {
            Pill.UpdateDiscordBadge();
            Panel.UpdateNotifications();
        };

        ClipboardHistory.Changed += () => Panel.UpdateClipboard();
        Safe("буфер обмена", () => ClipboardHistory.Attach(Pill));

        Steam.Changed += () =>
        {
            Pill.UpdateSteam();
            Panel.UpdateSteam();
        };
        Steam.Finished += (id, name) => Pill.ShowNotification(new NotificationItem
        {
            AppId = "steam",
            AppName = "Steam",
            AppIcon = Steam.SteamIcon,
            Title = $"{name} — готово",
            Body = "Загрузка завершена. Нажми, чтобы запустить игру",
            Time = DateTime.Now,
            Click = () => SteamService.Launch(id),
        });

        PowerTimer.Changed += () =>
        {
            Pill.UpdateTimer();
            Panel.UpdateTimer();
        };

        Recorder.StateChanged += () =>
        {
            Pill.UpdateRecording();
            Panel.UpdateRecording();
        };
        Recorder.Finished += (path, error) => Pill.ShowNotification(path != null
            ? new NotificationItem
            {
                AppId = "recorder",
                AppName = "Запись экрана",
                AppIcon = ShellHelper.GetIcon(path),
                Title = "Запись сохранена",
                Body = System.IO.Path.GetFileName(path) + " — нажми, чтобы открыть",
                Time = DateTime.Now,
                Click = () => ShellHelper.Open(path),
            }
            : new NotificationItem
            {
                AppId = "recorder",
                AppName = "Запись экрана",
                Title = "Не получилось записать экран",
                Body = error ?? "Подробности в error.log",
                Time = DateTime.Now,
                Click = () => { },
            });

        AudioRecorder.StateChanged += () =>
        {
            Pill.UpdateRecording();
            Panel.UpdateRecording();
        };
        AudioRecorder.Finished += (path, error) => Pill.ShowNotification(path != null
            ? new NotificationItem
            {
                AppId = "audiorecorder",
                AppName = "Запись звука",
                AppIcon = ShellHelper.GetIcon(path),
                Title = "Звук записан",
                Body = System.IO.Path.GetFileName(path) + " — нажми, чтобы открыть",
                Time = DateTime.Now,
                Click = () => ShellHelper.Open(path),
            }
            : new NotificationItem
            {
                AppId = "audiorecorder",
                AppName = "Запись звука",
                Title = "Не получилось записать звук",
                Body = error ?? "Подробности в error.log",
                Time = DateTime.Now,
                Click = () => { },
            });

        SystemMonitor.Updated += () => Panel.Dispatcher.BeginInvoke(() => Panel.UpdateSystem());

        Safe("встроенная музыка", Music.Start);
        Music.Changed += () => Panel.UpdateMusic();
        Safe("Steam", Steam.Start);
        Game.Changed += () => Pill.UpdateGame();
        Downloads.Changed += () => Pill.UpdateDownloads();
        Downloads.FileFinished += (name, path, icon) =>
        {
            if (!Settings.DownloadFinishedCard) return;
            var item = new NotificationItem
            {
                AppId = "wikar.download",
                AppName = "Загрузки",
                AppIcon = icon,
                Title = $"Скачано: {name}",
                Body = "Нажми, чтобы показать в папке",
                Time = DateTime.Now,
                Click = () => ShellHelper.ShowInExplorer(path),
            };
            if (FocusService.Active) Pill.CountMissed();
            else Pill.ShowNotification(item);
        };
        Safe("загрузки", Downloads.Start);
        Safe("слежение", Watch.Start); // Claude закончил, загрузки — сама
        Safe("инициатива", Initiative.Start); // утро с погодой, «с возвращением», после долгой игры
        Safe("долгая память", LongMemory.Start); // разбор разговоров через Groq, вопрос «запомнить?»
        Safe("слежение и расписание", AutoTasks.Start); // релизы GitHub, цены Steam, задания по расписанию
        Safe("свои команды", CustomCommands.Load);      // команды и фразы из «Команды помощника»
        Safe("журнал привычек", Services.Habits.ActivityTracker.Start); // какие программы открыты и активны (только имена)
        Safe("привычки", Services.Habits.HabitSuggester.Start);       // анализ раз в сутки, подсказки карточкой и голосом
        Safe("плагины", CapsulDock.Services.PluginHost.LoadAll); // DLL-плагины из %AppData%\CapsulDock\plugins
        Voice.Changed += () =>
        {
            Pill.UpdateVoice();
            CapsulSettings.Current?.UpdateVoiceStatus();
            // в доке Капсулка отвечает в окне ядра: открываем его на «Капсулка», не забирая фокус, и не закрываем
            if (DockMode && Settings.NeuralCoreAutoOpen && Voice.State == VoiceState.Listening)
                Pill.Dispatcher.BeginInvoke(() =>
                {
                    // Капс-экран виден — Капсулка отвечает на нём, отдельное окно ядра не нужно
                    if (CapsulDock.Views.CapsScreenWindow.IsVisibleOnScreen) return;
                    if (!NeuralCoreWindow.IsOpen) NeuralCoreWindow.Open(activate: false);
                });
        };
        if (Settings.VoiceEnabled) AppIndex.BuildInBackground(); // чтобы первая «запусти …» не ждала сканирования
        Safe("приглушение музыки", Ducker.Start);
        if (Settings.VoiceEnabled) Safe("голосовой помощник", Voice.Start);
        Safe("уведомления", Notifications.Start);

        Batteries.Changed += () => Panel.Dispatcher.BeginInvoke(() => Panel.UpdateBatteries());
        Batteries.Low += (device, threshold) => Pill.Dispatcher.BeginInvoke(() => OnBatteryLow(device, threshold));
        if (Settings.BatteryEnabled) Safe("заряд устройств", Batteries.Start);
        Safe("Capsul Box", () => Tablet = new TabletBridge(Batteries, Game));
        Google.Changed += () => Pill.Dispatcher.BeginInvoke(() =>
        {
            Pill.UpdateAgenda();
            Panel.UpdateAgenda();
        });
        Google.EventSoon += e => Pill.Dispatcher.BeginInvoke(() => OnEventSoon(e));
        Reminders.Added += r =>
        {
            if (!Settings.GoogleTasksSync || !Google.IsSignedIn) return;
            string notes = "Напоминание Капсулы: " + (r.Repeat != "none" ? r.RepeatName + ", " : "") + r.Due.ToString("dd.MM HH:mm");
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try { await Google.AddTaskAsync(r.Text, r.Due.Date, notes); }
                catch (Exception ex) { LogError(new InvalidOperationException("Google Задачи: напоминание не добавилось", ex)); }
            });
        };
        Safe("Google", Google.Start);

        // трей — общий с доком (пункты Капсулы в меню дока)

        // проверка обновлений — через полминуты после запуска, раз в сутки
        var updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        updateTimer.Tick += async (_, _) =>
        {
            updateTimer.Interval = TimeSpan.FromHours(6);
            await Updater.AutoCheckAsync();
        };
        updateTimer.Start();
    }

    /// <summary>До события в Google Календаре 10 минут: карточка и (по желанию) голос.</summary>
    private static void OnEventSoon(CalendarEvent e)
    {
        int min = Math.Max(1, (int)Math.Round((e.Start - DateTime.Now).TotalMinutes));
        var item = new NotificationItem
        {
            AppId = "wikar.calendar",
            AppName = "Календарь",
            Title = e.Title,
            Body = $"Через {min} мин · {e.Start:HH:mm}–{e.End:HH:mm}" + (string.IsNullOrWhiteSpace(e.Location) ? "" : " · " + e.Location),
            Time = DateTime.Now,
            Click = () => Panel.ShowTab("home", activate: true),
        };
        if (FocusService.Active) { Pill.CountMissed(); return; }
        Pill.ShowNotification(item);
        if (Settings.GoogleEventVoice && !Speech.IsSpeaking && Voice.State != VoiceState.Speaking)
            _ = Speech.SpeakAsync($"Сэр, через {min} {Minutes(min)} — {e.Title}.");
    }

    private static string Minutes(int n)
    {
        int a = n % 100, b = n % 10;
        if (a is >= 11 and <= 14) return "минут";
        return b switch { 1 => "минуту", 2 or 3 or 4 => "минуты", _ => "минут" };
    }

    /// <summary>Заряд наушников/мыши дошёл до 20, 10 или 5%: карточка в капсуле и голосом «поставьте на зарядку».</summary>
    private static void OnBatteryLow(DeviceBattery device, int threshold)
    {
        var item = new NotificationItem
        {
            AppId = "wikar.battery",
            AppName = "Заряд",
            Title = $"{device.Name}: {device.Percent}%",
            Body = threshold <= 5 ? "Почти разряжено — поставьте на зарядку" : "Не забудьте поставить устройство на зарядку",
            Time = DateTime.Now,
            Click = () => Panel.ShowTab("system", activate: true),
        };
        if (FocusService.Active) Pill.CountMissed();
        else Pill.ShowNotification(item);

        if (!Settings.BatteryVoice || FocusService.Active || Speech.IsSpeaking) return;
        string what = device.Kind == BatteryDeviceKind.Other ? device.Name : $"{device.KindWord} {device.Name}";
        string text = threshold <= 5
            ? $"Сэр, {what} почти разряжены: {device.Percent} {DeviceBatteryService.Percent(device.Percent)}. Поставьте устройство на зарядку."
            : $"Сэр, у {Genitive(device.Kind, device.Name)} осталось {device.Percent} {DeviceBatteryService.Percent(device.Percent)}. Не забудьте поставить устройство на зарядку.";
        if (threshold <= 5 && device.Kind is BatteryDeviceKind.Mouse or BatteryDeviceKind.Keyboard)
            text = text.Replace("почти разряжены", "почти разряжена");
        if (threshold <= 5 && device.Kind is BatteryDeviceKind.Gamepad or BatteryDeviceKind.Other)
            text = text.Replace("почти разряжены", "почти разряжен");
        _ = Speech.SpeakAsync(text);
    }

    private static string Genitive(BatteryDeviceKind kind, string name) => kind switch
    {
        BatteryDeviceKind.Headset => "наушников " + name,
        BatteryDeviceKind.Mouse => "мыши " + name,
        BatteryDeviceKind.Keyboard => "клавиатуры " + name,
        BatteryDeviceKind.Gamepad => "геймпада " + name,
        _ => name,
    };

    /// <summary>Пункты Капсулы для меню трея дока.</summary>
    public static void AddTrayItems(WF.ContextMenuStrip menu)
    {
        menu.Items.Add("Открыть Капсулу", null, (_, _) => { if (Started) Panel.Toggle(activate: true); });
        menu.Items.Add("Центр Капсулы", null, (_, _) => CapsulDock.Views.CenterWindow.Open("control"));
        var dnd = new WF.ToolStripMenuItem("Не беспокоить") { CheckOnClick = true };
        dnd.Click += (_, _) => { if (Started) SetDnd(dnd.Checked); };
        menu.Opening += (_, _) => dnd.Checked = Started && Settings.DndManual;
        menu.Items.Add(dnd);
        menu.Items.Add("Вернуть капсулу по центру", null, (_, _) => { if (Started) Pill.ResetPosition(); });
    }

    /// <summary>До какого времени включён «Не беспокоить» из центра управления (null — без срока).</summary>
    public static DateTime? DndUntil { get; private set; }
    private static System.Windows.Threading.DispatcherTimer? _dndTimer;

    /// <summary>Включить «Не беспокоить» на время: 30 мин, 1 ч, 2 ч.</summary>
    public static void SetDndFor(TimeSpan duration)
    {
        SetDnd(true);
        DndUntil = DateTime.Now + duration;
        _dndTimer ??= CreateDndTimer();
        _dndTimer.Start();
        Panel?.UpdateDnd();
    }

    private static System.Windows.Threading.DispatcherTimer CreateDndTimer()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += (_, _) =>
        {
            if (DndUntil is DateTime until && DateTime.Now >= until) SetDnd(false);
        };
        return timer;
    }

    public static void SetDnd(bool on)
    {
        DndUntil = null;
        _dndTimer?.Stop();
        Settings.DndManual = on;
        Settings.Save();
        Pill?.UpdateDnd();
        Panel?.UpdateDnd();
    }

    private static bool _skipSave;

    /// <summary>Перезапуск дока; saveSettings=false — когда настройки только что подменили из копии.</summary>
    public static void Restart(bool saveSettings = true)
    {
        if (Environment.ProcessPath is not { } exe) return;
        _skipSave = !saveSettings;
        if (!saveSettings) AppSettings.Frozen = true;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, $"--wait-for {Environment.ProcessId}") { UseShellExecute = true });
        Quit();
    }

    /// <summary>Выход из программы: Капсула просит — выходит весь док.</summary>
    public static void Quit()
    {
        if (QuitRequested != null) QuitRequested();
        else
        {
            Shutdown();
            Current.Shutdown();
        }
    }

    /// <summary>Остановить сервисы Капсулы (вызывает док при выходе).</summary>
    public static void Shutdown()
    {
        if (!Started) return;
        Started = false;
        if (!_skipSave)
        {
            Settings.Save();
            Notes?.Save();
        }
        Recorder?.Stop();
        AudioRecorder?.Stop();
        Spectrum.Dispose();
        Game?.Dispose();
        Tablet?.Dispose();
        Views.NeuralCoreWindow.CloseIfOpen();
        Speech?.Stop();
        Ducker?.ReleaseNow(); // музыка не должна остаться тихой после выхода
        Voice?.Dispose();
        Music?.Dispose();
        SystemMonitor?.Dispose();
        Services.CodexBrain.Shutdown();
    }

    /// <summary>Сервисы убирают старые модели: меняем их на актуальные, чтобы ИИ не отвечал 404.</summary>
    private static void MigrateAiModel()
    {
        string model = Settings.AiModel;
        string url = Settings.AiBaseUrl;
        string? replacement =
            url.Contains("groq.com", StringComparison.OrdinalIgnoreCase) && model is "llama-3.3-70b-versatile" or "llama-3.1-8b-instant" or "llama3-70b-8192"
                ? "openai/gpt-oss-120b"
            : url.Contains("generativelanguage", StringComparison.OrdinalIgnoreCase) && model.StartsWith("gemini-2", StringComparison.OrdinalIgnoreCase)
                ? "gemini-3.8-flash"
            : null;
        if (replacement == null) return;
        Settings.AiModel = replacement;
        Settings.Save();
    }

    /// <summary>
    /// Журнал голосовых команд (voice.log): что услышали и что сделали. Нужен, чтобы понять, почему команда не сработала.
    /// Держим не больше ~300 КБ — старое обрезается.
    /// </summary>
    public static void LogVoice(string line)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            string path = Path.Combine(AppSettings.DataDir, "voice.log");
            var info = new FileInfo(path);
            if (info.Exists && info.Length > 300_000)
            {
                string[] lines = File.ReadAllLines(path);
                File.WriteAllLines(path, lines[(lines.Length / 2)..]);
            }
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\n");
        }
        catch
        {
            // журнал не записался — не страшно
        }
    }

    public static void LogError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            File.AppendAllText(Path.Combine(AppSettings.DataDir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch
        {
            // лог не записался — ничего не поделать
        }
    }
}
