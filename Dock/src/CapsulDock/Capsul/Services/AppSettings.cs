using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace WikarIsland.Services;

public sealed class LauncherItem
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class PillPosition
{
    public double Left { get; set; }
    public double Top { get; set; }

    /// <summary>left / center / right — к какому краю прижата пилюля внутри своего окна.</summary>
    public string Align { get; set; } = "center";
}

/// <summary>Настройки Капсулы: блок «Capsul» общего файла %AppData%\CapsulDock\settings.json (см. CapsulDock.Services.SettingsStore).</summary>
public sealed class AppSettings
{
    /// <summary>Автозапуск один на весь Capsul Dock и хранится у дока (DockConfig.AutoStart).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AutoStart
    {
        get => CapsulDock.App.Config?.AutoStart ?? false;
        set { }
    }
    public bool AutoHide { get; set; }

    /// <summary>Раскрывать остров при наведении (иначе — по клику).</summary>
    public bool OpenOnHover { get; set; }
    public bool EyesEnabled { get; set; } = true;

    /// <summary>Стиль глаз: classic, cat, robot, cute, sleepy, angry, pixel.</summary>
    public string EyeStyle { get; set; } = "classic";

    /// <summary>Ярлыки на «Главной».</summary>
    public List<LauncherItem> Launcher { get; set; } = new();

    /// <summary>both — глаза и часы, eyes — только глаза, clock — только часы.</summary>
    public string PillMode { get; set; } = "both";

    public string Hotkey { get; set; } = "Ctrl+Alt+C"; // Ctrl+Alt+Пробел в доке — Launchpad

    /// <summary>Пилюля откреплена: её можно таскать мышью.</summary>
    public bool Unlocked { get; set; }

    /// <summary>Позиция пилюли для каждого монитора (ключ — имя устройства экрана).</summary>
    public Dictionary<string, PillPosition> Positions { get; set; } = new();

    public string? LastScreen { get; set; }

    public bool MusicInPill { get; set; } = true;

    /// <summary>Держать капсулу поверх всех окон и игр (в оконном и полноэкранном оконном режиме).</summary>
    public bool AlwaysOnTop { get; set; }
    public bool WeatherInPill { get; set; } = true;
    public string? WeatherCity { get; set; }
    public double? WeatherLat { get; set; }
    public double? WeatherLon { get; set; }

    public bool NotificationsEnabled { get; set; } = true;

    // оформление капсулы
    /// <summary>Визуализатор: spectrum (под настоящий звук), simple (анимация), off.</summary>
    public string Visualizer { get; set; } = "spectrum";
    public bool MusicGlow { get; set; } = true;
    /// <summary>Слегка окрашивать саму капсулу в цвет обложки.</summary>
    public bool MusicTint { get; set; } = true;
    /// <summary>Окантовка капсулы в цвет обложки, пока играет музыка.</summary>
    public bool MusicOutline { get; set; } = true;
    /// <summary>Текст песни под плеером на «Главной».</summary>
    public bool MusicLyrics { get; set; } = true;
    public string PillTheme { get; set; } = "black";

    /// <summary>Тема острова: dark или light (применяется после перезапуска).</summary>
    public string UiTheme { get; set; } = "dark";

    /// <summary>Неоновая окантовка: цвет #RRGGBB, пусто — выключена.</summary>
    public string NeonColor { get; set; } = "";
    public bool NeonPill { get; set; } = true;   // у свёрнутой капсулы (со свечением)
    public bool NeonPanel { get; set; } = true;  // у раскрытой

    // профиль: как Капсулка обращается к пользователю
    public string UserName { get; set; } = "";

    /// <summary>m — мужчина, f — женщина, пусто — не указан.</summary>
    public string UserGender { get; set; } = "";

    /// <summary>sir — сэр/мэм, title — мистер/мисс + имя, gos — господин/госпожа + имя, name — по имени, custom — своё.</summary>
    public string AddressStyle { get; set; } = "sir";
    public string AddressCustom { get; set; } = "";
    public double PillOpacity { get; set; } = 1.0;

    // быстрая строка, Pomodoro
    public string CommandHotkey { get; set; } = "Win+Alt+Space";
    public string CommandAi { get; set; } = "chatgpt";
    public int PomodoroWork { get; set; } = 25;
    public int PomodoroBreak { get; set; } = 5;
    public int PomodoroLong { get; set; } = 15;

    // обновления
    public bool AutoUpdateCheck { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }
    public string? SkippedUpdate { get; set; }

    // «Не беспокоить»
    public bool DndManual { get; set; }
    public bool DndFullscreen { get; set; } = true;
    public bool DndHidePill { get; set; } = true;
    public bool DndSchedule { get; set; }
    public string DndFrom { get; set; } = "23:00";
    public string DndTo { get; set; } = "08:00";


    // игры и загрузки в капсуле
    public bool GameHud { get; set; } = true;
    public bool BatteryEnabled { get; set; } = true;   // заряд наушников, мыши и т. п.
    public bool BatteryVoice { get; set; } = true;     // голосом на 20, 10 и 5%
    public bool DownloadsInPill { get; set; } = true;
    public bool DownloadFinishedCard { get; set; } = true;

    // сама следит и сама сообщает (WatchService)
    public bool WatchClaude { get; set; } = true;       // уведомление приложения Claude → «Claude закончил работу»
    public bool WatchClaudeCpu { get; set; }            // запасной признак по нагрузке процесса Claude (может ошибаться)
    public bool WatchDownloads { get; set; } = true;    // голосом: файл докачался, Steam закончил загрузку
    public string NewsTopics { get; set; } = "";        // мои темы новостей (через запятую) — для «расскажи новости» без темы

    // долгая память (LongMemory): «запомни …» работает всегда, а это — сама после разговора
    public bool MemoryEnabled { get; set; } = true;     // помнить о пользователе и подсказывать это мозгу
    public bool MemoryAuto { get; set; } = true;        // после разговора Groq сам выбирает факты во «Входящие»
    public bool MemoryAsk { get; set; } = true;         // важное переспрашивать голосом «запомнить, что …?»
    public bool MemoryDirect { get; set; } = true;      // найденные факты — сразу в «Память», без «Входящих» и без переспроса

    // привычки (Habits): журнал активности в %AppData%\CapsulDock\habits.db, подсказки карточкой и голосом
    public bool HabitsLog { get; set; } = true;          // журнал: запуск и закрытие программ, активное окно дольше 2 минут, голосовые команды
    public bool HabitCards { get; set; } = true;         // подсказка карточкой над глазами
    public bool HabitVoice { get; set; } = true;         // подсказка голосом с ответом без слова-активатора
    public string HabitQuietFrom { get; set; } = "23:00"; // тихие часы — никаких подсказок
    public string HabitQuietTo { get; set; } = "08:00";
    public int HabitMinRepeats { get; set; } = 3;        // привычка — не меньше стольких разных дней
    public double HabitMinConfidence { get; set; } = 0.6; // и не реже чем в 60 % таких дней
    public int HabitIntervalMinutes { get; set; } = 60;  // не чаще одной подсказки за столько минут

    // обучение в общении (LearningService): поправки, «мои слова → действие», стиль, сводка контекста для мозга
    public bool LearningEnabled { get; set; } = true;
    public bool LearningPhrases { get; set; } = true;    // переформулировки — в свои команды
    public bool LearningContext { get; set; } = true;    // мозгу — что открыто и что обычно в это время
    public int LearningStyle { get; set; }               // −5..5: «короче» / «подробнее»

    // голосовой помощник: своё имя (оно же слово-активатор), пол, язык ввода, микрофон
    public string AssistantName { get; set; } = "";       // пусто — «Капсулка»
    public bool AssistantKeepBuiltInName { get; set; } = true; // откликаться и на «Капсулка»
    public string AssistantGender { get; set; } = "";     // "" — как в файле личности, male, female
    public string InputLanguage { get; set; } = "ru";     // ru или de: на каком языке говорят с помощником
    public bool MicMuted { get; set; }                    // микрофон выключен: помощник не слушает, пока не включат

    // голосовой помощник «Капсулка»
    public bool VoiceEnabled { get; set; }
    public string VoiceName { get; set; } = "ru-RU-DmitryNeural";
    public int VoiceRate { get; set; } = 5;
    public double VoiceVolume { get; set; } = 0.9;
    public bool VoiceFollowUp { get; set; } = true;
    public bool VoiceAcknowledge { get; set; } = true; // короткое «Есть, сэр» после команд без ответа
    public bool DuckMusic { get; set; } = true;       // приглушать музыку, пока Капсулка слушает и говорит
    public double DuckLevel { get; set; } = 0.25;     // громкость музыки во время ответа (доля от обычной)
    public bool DuckOtherApps { get; set; } = true;   // и браузеры, Spotify, плееры — не только плеер Капсулы
    public bool VoiceGreet { get; set; } = true;       // на одно имя «Капсулка» — сразу «Слушаю, сэр» (из кэша) вместо звонка

    // Gemini Live — живой голосовой разговор вместо «распознать → ИИ → озвучить»
    public bool LiveEnabled { get; set; }
    public string LiveModel { get; set; } = "gemini-3.8-live";
    public string LiveVoice { get; set; } = "Charon";
    public bool EchoCancel { get; set; } = true;     // микрофон с эхоподавлением Windows: перебить Капсулку можно любой фразой
    public bool ThinkingFiller { get; set; } = true; // «Секунду, сэр» из кэша, если ответ задерживается
    public bool Initiative { get; set; } = true;     // Капсулка сама заговаривает: утро, «с возвращением», после игры
    public bool InitiativeOften { get; set; }        // чаще: раз в час вместо раза в три часа
    public bool WordInterrupt { get; set; } = true; // перебивать говорящую Капсулку словами «стоп», «хватит», «Капсулка» (работает и с колонками)
    public bool LiveGoogleSearch { get; set; } // поиск Google внутри Live — только на платном тарифе
    public bool LiveOwnVoice { get; set; } // в Live говорить голосом Капсулки (Edge или Fish Audio), а не голосом Gemini
    public string GeminiKeyProtected { get; set; } = "";
    public string GroqKeyProtected { get; set; } = ""; // ключ Groq для распознавания речи (Whisper) — не зависит от выбранного «мозга»

    // свой голос через Fish Audio: ключ и ID голоса задаёт сам пользователь
    public string FishKeyProtected { get; set; } = "";
    public string FishVoiceId { get; set; } = "";
    public string FishModel { get; set; } = "s2.1-pro-free";
    public string FishLatency { get; set; } = "balanced"; // normal — качество, balanced — быстрее, low — быстрее всего
    public string SettingsSection { get; set; } = "general"; // последний открытый раздел настроек

    // встроенная музыка: Яндекс Музыка, YouTube Music, Spotify
    public string MusicProvider { get; set; } = "yandex";
    public bool MusicVoiceBuiltIn { get; set; } = true; // Капсулка включает музыку во встроенном плеере, если в сервис вошли
    public bool MusicYoutubeUsed { get; set; }

    // видео YouTube
    public bool NeuralCoreAudio { get; set; } = true;
    public string NeuralCoreEffect { get; set; } = "rain"; // символы Матрицы при ответе: rain / rain-core / ring / off
    public bool NeuralCoreAutoOpen { get; set; } = true;   // Capsul Dock: открывать окно ядра на «Капсулка»   // окно Neural Core пульсирует в такт голосу Капсулки (анализ звука — только пока окно открыто)
    public bool VideoInIsland { get; set; } = true;   // «включи на ютубе …» — во встроенном плеере, а не в браузере
    public bool VideoStartMini { get; set; }          // новое видео сразу мини-плеером в углу
    public bool VideoAdBlock { get; set; } = true;    // блокировщик рекламы во встроенном браузере
    public string YandexTokenProtected { get; set; } = "";
    public string SpotifyClientId { get; set; } = "";

    // интернет-радио (каталог Radio Browser)
    public bool RadioRussiaOnly { get; set; }                       // в каталоге — только станции России
    public List<RadioStation> RadioFavorites { get; set; } = new(); // избранные станции
    public RadioStation? RadioLast { get; set; }                    // последняя станция — для «включи радио»

    // Discord-бот Capsul Radio: музыка из Капсулы в голосовой канал
    public string DiscordBotUrl { get; set; } = "";
    public string DiscordBotKeyProtected { get; set; } = "";
    public string SpotifyRefreshProtected { get; set; } = "";

    // Google Календарь и Задачи: своё приложение Google Cloud (тип «Компьютер»)
    public string GoogleClientId { get; set; } = "";
    public string GoogleSecretProtected { get; set; } = "";
    public string GoogleRefreshProtected { get; set; } = "";
    public string GoogleEmail { get; set; } = "";
    public bool GoogleInPill { get; set; } = true;       // ближайшее событие в капсуле (за час)
    public bool GoogleEventAlerts { get; set; } = true;  // карточка за 10 минут до события
    public bool GoogleEventVoice { get; set; } = true;   // …и голосом
    public bool GoogleTasksSync { get; set; } = true;    // голосовые напоминания → Google Задачи
    public string GoogleScopes { get; set; } = "";       // права последнего входа: есть ли запись в календарь
    public string CalendarForNotes { get; set; } = "FAM.ZA"; // «запиши в календарь» пишет сюда

    [System.Text.Json.Serialization.JsonIgnore]
    public string GoogleClientSecret
    {
        get => Secrets.Unprotect(GoogleSecretProtected);
        set => GoogleSecretProtected = Secrets.Protect(value);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string GoogleRefresh
    {
        get => Secrets.Unprotect(GoogleRefreshProtected);
        set => GoogleRefreshProtected = Secrets.Protect(value);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string YandexToken
    {
        get => Secrets.Unprotect(YandexTokenProtected);
        set => YandexTokenProtected = Secrets.Protect(value);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string SpotifyRefresh
    {
        get => Secrets.Unprotect(SpotifyRefreshProtected);
        set => SpotifyRefreshProtected = Secrets.Protect(value);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string DiscordBotKey
    {
        get => Secrets.Unprotect(DiscordBotKeyProtected);
        set => DiscordBotKeyProtected = Secrets.Protect(value);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string FishKey
    {
        get => Secrets.Unprotect(FishKeyProtected);
        set => FishKeyProtected = Secrets.Protect(value);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string GroqKey
    {
        get => Secrets.Unprotect(GroqKeyProtected);
        set => GroqKeyProtected = Secrets.Protect(value);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string GeminiKey
    {
        get => Secrets.Unprotect(GeminiKeyProtected);
        set => GeminiKeyProtected = Secrets.Protect(value);
    }

    public string VoiceHotkey { get; set; } = "Ctrl+Alt+K";

    // мозг: любой OpenAI-совместимый API
    public string AiPreset { get; set; } = "groq";
    public string AiBaseUrl { get; set; } = "https://api.groq.com/openai/v1";
    public string AiModel { get; set; } = "llama-3.3-70b-versatile";

    public string AiChatModel { get; set; } = ""; // режим беседы; пусто — та же модель, что AiModel

    // мозг ChatGPT через вход в аккаунт (Codex): модель, мышление ("" — как решит модель) и доступ к компьютеру
    public bool CodexSignedIn { get; set; }
    public string CodexModel { get; set; } = "";
    public string CodexEffort { get; set; } = "";
    public bool CodexFullAccess { get; set; }

    // запасной мозг: Groq (бесплатно) с ключом из «Слуха» — когда основной упёрся в лимит, баланс или недоступен
    public bool GroqBackup { get; set; } = true;
    public string GroqBackupModel { get; set; } = "openai/gpt-oss-120b";

    /// <summary>Ключ API, зашифрованный DPAPI текущего пользователя.</summary>
    public string AiKeyProtected { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public string AiKey
    {
        get => Secrets.Unprotect(AiKeyProtected);
        set => AiKeyProtected = Secrets.Protect(value);
    }

    /// <summary>Программы, уведомления которых не показываем (AppUserModelId).</summary>
    public List<string> MutedNotificationApps { get; set; } = new();

    /// <summary>Программы, от которых уже приходили уведомления: AppUserModelId → имя.</summary>
    public Dictionary<string, string> KnownNotificationApps { get; set; } = new();
    public string LastTab { get; set; } = "home";

    public static string DataDir =>
        // Capsul Dock: свои настройки, отдельно от самой Капсулы (она может стоять рядом)
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CapsulDock", "Capsul");

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    /// <summary>Блок «Capsul» общего файла настроек Capsul Dock (до 0.34 — отдельный Capsul\settings.json, переносится сам).</summary>
    public static AppSettings Load() =>
        CapsulDock.Services.SettingsStore.Load<AppSettings>(CapsulDock.Services.SettingsStore.CapsulBlock, FilePath) ?? new AppSettings();

    public static bool Frozen { get; set; }

    public void Save()
    {
        if (Frozen) return;
        CapsulDock.Services.SettingsStore.Save(CapsulDock.Services.SettingsStore.CapsulBlock, this);
    }
}
