using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WikarIsland.Controls;
using WikarIsland.Services;

namespace WikarIsland.Views;

/// <summary>
/// Настройки Капсулы для «Центра Капсулы» (раньше — вкладка «Настройки» панели Капсулы).
/// Разметка — страницы разделов в CapsulSettings.xaml; Центр показывает одну страницу за раз и дополняет их
/// настройками дока через пустые «Slot_…».
/// </summary>
public partial class CapsulSettings : UserControl
{
    /// <summary>Открытые сейчас настройки (окно Центра одно) — чтобы сервисы могли обновить их состояние.</summary>
    public static CapsulSettings? Current { get; private set; }

    private bool _loadingSettings;

    public CapsulSettings()
    {
        InitializeComponent();
        Current = this;
        Unloaded += (_, _) =>
        {
            if (ReferenceEquals(Current, this)) Current = null;
        };
    }

    /// <summary>Страница раздела по ключу (Pg_…) или null.</summary>
    public StackPanel? Page(string key) => FindName("Pg_" + key) as StackPanel;

    /// <summary>Место для настроек дока внутри страницы (Slot_…).</summary>
    public StackPanel? Slot(string key) => FindName("Slot_" + key) as StackPanel;

    /// <summary>Прочитать все значения в поля — один раз при открытии Центра.</summary>
    public void Load() => LoadSettings();

    private void BuildNotificationApps()
    {
        NotificationApps.Children.Clear();
        AppSettings s = App.Settings;
        foreach (KeyValuePair<string, string> app in s.KnownNotificationApps)
        {
            var box = new CheckBox
            {
                Content = app.Value,
                ToolTip = app.Key,
                IsChecked = !s.MutedNotificationApps.Contains(app.Key),
                Style = (Style)FindResource("SettingsCheck"),
                Margin = new Thickness(0, 3, 0, 3),
            };
            box.Click += (_, _) =>
            {
                if (box.IsChecked == true) s.MutedNotificationApps.Remove(app.Key);
                else if (!s.MutedNotificationApps.Contains(app.Key)) s.MutedNotificationApps.Add(app.Key);
                s.Save();
            };
            NotificationApps.Children.Add(box);
        }
        if (s.KnownNotificationApps.Count == 0)
            NotificationApps.Children.Add(new TextBlock { Text = "Список появится, когда придут первые уведомления.", Style = (Style)FindResource("SetHint") });
    }


    // ---------- настройки ----------

    private void LoadSettings()
    {
        _loadingSettings = true;
        AppSettings s = App.Settings;
        AutoHideBox.IsChecked = s.AutoHide;
        OpenOnHoverBox.IsChecked = s.OpenOnHover;
        EyesBox.IsChecked = s.EyesEnabled;
        ModeBoth.IsChecked = s.PillMode == "both";
        ModeEyes.IsChecked = s.PillMode == "eyes";
        ModeClock.IsChecked = s.PillMode == "clock";
        MusicPillBox.IsChecked = s.MusicInPill;
        AlwaysOnTopBox.IsChecked = s.AlwaysOnTop;
        WeatherPillBox.IsChecked = s.WeatherInPill;
        HotkeyBox.Text = s.Hotkey;
        NotificationsBox.IsChecked = s.NotificationsEnabled;
        GameHudBox.IsChecked = s.GameHud;
        BatteryBox.IsChecked = s.BatteryEnabled;
        BatteryVoiceBox.IsChecked = s.BatteryVoice;
        BatteryVoiceBox.IsEnabled = s.BatteryEnabled;
        DownloadsBox.IsChecked = s.DownloadsInPill;
        DownloadCardBox.IsChecked = s.DownloadFinishedCard;
        WatchClaudeBox.IsChecked = s.WatchClaude;
        WatchClaudeCpuBox.IsChecked = s.WatchClaudeCpu;
        WatchDownloadsBox.IsChecked = s.WatchDownloads;
        NewsTopicsBox.Text = s.NewsTopics;
        LoadMemorySettings();
        LoadAutoTasks();
        LoadVoiceSettings();
        LoadGoogleSettings();
        NeuralCoreAudioBox.IsChecked = s.NeuralCoreAudio;
        NeuralCoreAutoOpenBox.IsChecked = s.NeuralCoreAutoOpen;
        NeuralCoreAutoOpenBox.Visibility = App.DockMode ? Visibility.Visible : Visibility.Collapsed;
        CoreFxRain.IsChecked = s.NeuralCoreEffect is not ("rain-core" or "ring" or "off");
        CoreFxRainCore.IsChecked = s.NeuralCoreEffect == "rain-core";
        CoreFxRing.IsChecked = s.NeuralCoreEffect == "ring";
        CoreFxOff.IsChecked = s.NeuralCoreEffect == "off";
        VideoInIslandBox.IsChecked = s.VideoInIsland;
        VideoMiniBox.IsChecked = s.VideoStartMini;
        VideoAdBlockBox.IsChecked = s.VideoAdBlock;
        UpdateAdBlockStatus();
        GameHudStatus.Text = !GameService.PresentMonAvailable
            ? "Нет папки presentmon рядом с программой — FPS не будет, только нагрузка. Скачай свежую сборку целиком."
            : SystemMonitorService.IsAdmin
                ? "FPS считает PresentMon (DirectX, Vulkan, OpenGL). Если игра в эксклюзивном полноэкранном режиме, капсулу поверх не видно — включи «Оконный без рамки»."
                : "Для FPS нужны права администратора: включи «…с правами администратора» в «Общем» и перезапусти остров. Нагрузка видна и так.";
        LoadDnd();
        BuildPillThemes();
        LoadProfileAndLook();
        PillOpacitySlider.Value = s.PillOpacity;
        PillOpacityText.Text = $"{Math.Round(s.PillOpacity * 100)}%";
        MusicGlowBox.IsChecked = s.MusicGlow;
        MusicTintBox.IsChecked = s.MusicTint;
        MusicOutlineBox.IsChecked = s.MusicOutline;
        MusicLyricsBox.IsChecked = s.MusicLyrics;
        VisSpectrum.IsChecked = s.Visualizer == "spectrum";
        VisSimple.IsChecked = s.Visualizer == "simple";
        VisOff.IsChecked = s.Visualizer == "off";
        CommandHotkeyBox.Text = s.CommandHotkey;
        CommandHotkeyStatus.Text = "Например: Win+Alt+Space, Ctrl+Shift+Space";
        CommandAiGpt.IsChecked = s.CommandAi != "claude";
        CommandAiClaude.IsChecked = s.CommandAi == "claude";
        PomodoroWorkBox.Text = s.PomodoroWork.ToString();
        PomodoroBreakBox.Text = s.PomodoroBreak.ToString();
        PomodoroLongBox.Text = s.PomodoroLong.ToString();
        AutoUpdateBox.IsChecked = s.AutoUpdateCheck;
        UpdateUpdater();
        UpdateLogStatus();
        BuildEyeStyles();
        BuildNotificationApps();
        WeatherCityText.Text = s.WeatherCity != null ? $"Сейчас: {s.WeatherCity}" : "Город не выбран";
        _loadingSettings = false;
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        AppSettings s = App.Settings;

        s.AutoHide = AutoHideBox.IsChecked == true;
        s.OpenOnHover = OpenOnHoverBox.IsChecked == true;
        s.EyesEnabled = EyesBox.IsChecked == true;
        s.PillMode = ModeEyes.IsChecked == true ? "eyes" : ModeClock.IsChecked == true ? "clock" : "both";
        s.MusicInPill = MusicPillBox.IsChecked == true;
        s.AlwaysOnTop = AlwaysOnTopBox.IsChecked == true;
        s.WeatherInPill = WeatherPillBox.IsChecked == true;
        s.NotificationsEnabled = NotificationsBox.IsChecked == true;
        s.GameHud = GameHudBox.IsChecked == true;
        bool battery = BatteryBox.IsChecked == true;
        if (battery != s.BatteryEnabled)
        {
            if (battery) App.Batteries.Start();
            else App.Batteries.Stop();
        }
        s.BatteryEnabled = battery;
        s.BatteryVoice = BatteryVoiceBox.IsChecked == true;
        BatteryVoiceBox.IsEnabled = battery;
        s.DownloadsInPill = DownloadsBox.IsChecked == true;
        s.DownloadFinishedCard = DownloadCardBox.IsChecked == true;
        s.WatchClaude = WatchClaudeBox.IsChecked == true;
        s.WatchClaudeCpu = WatchClaudeCpuBox.IsChecked == true;
        s.WatchDownloads = WatchDownloadsBox.IsChecked == true;
        s.NewsTopics = NewsTopicsBox.Text.Trim();
        s.MemoryEnabled = MemoryBox.IsChecked == true;
        s.MemoryAuto = MemoryAutoBox.IsChecked == true;
        s.MemoryAsk = MemoryAskBox.IsChecked == true;
        LoadMemorySettings();
        if (!s.GameHud) App.Game.End();

        s.Save();
        App.Pill.ApplySettings();
    }

    private void CitySearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) CitySearch_Click(sender, e);
    }

    private async void CitySearch_Click(object sender, RoutedEventArgs e)
    {
        string query = CitySearchBox.Text.Trim();
        if (query.Length < 2) return;

        CityResults.Children.Clear();
        CityResults.Children.Add(new TextBlock { Text = "Ищу…", Style = (Style)FindResource("Hint") });
        try
        {
            List<CityResult> found = await WeatherService.SearchAsync(query);
            CityResults.Children.Clear();
            if (found.Count == 0)
            {
                CityResults.Children.Add(new TextBlock { Text = "Ничего не нашлось", Style = (Style)FindResource("Hint") });
                return;
            }
            foreach (CityResult city in found)
            {
                var button = new Button
                {
                    Content = city.Full,
                    Style = (Style)FindResource("FlatButton"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 6),
                };
                button.Click += async (_, _) =>
                {
                    App.Settings.WeatherCity = city.Name;
                    App.Settings.WeatherLat = city.Lat;
                    App.Settings.WeatherLon = city.Lon;
                    App.Settings.Save();
                    CityResults.Children.Clear();
                    CitySearchBox.Text = "";
                    WeatherCityText.Text = $"Сейчас: {city.Name}";
                    await App.Weather.RefreshAsync();
                };
                CityResults.Children.Add(button);
            }
        }
        catch (Exception ex)
        {
            CityResults.Children.Clear();
            CityResults.Children.Add(new TextBlock { Text = "Не получилось найти: " + ex.Message, Style = (Style)FindResource("Hint") });
        }
    }

    private void ApplyCommandHotkey_Click(object sender, RoutedEventArgs e)
    {
        string text = CommandHotkeyBox.Text.Trim();
        CommandHotkeyStatus.Text = App.Pill.SetCommandHotkey(text, out string error) ? $"Готово: {text}" : $"Не получилось: {error}";
    }

    private void OpenCommandBar_Click(object sender, RoutedEventArgs e)
    {
        App.Pill.OpenCommandBar();
    }

    private void CommandAi_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.CommandAi = CommandAiClaude.IsChecked == true ? "claude" : "chatgpt";
        App.Settings.Save();
    }

    private void Pomodoro_LostFocus(object sender, RoutedEventArgs e)
    {
        AppSettings s = App.Settings;
        static int Read(TextBox box, int fallback) => int.TryParse(box.Text.Trim(), out int v) && v is > 0 and <= 180 ? v : fallback;
        s.PomodoroWork = Read(PomodoroWorkBox, s.PomodoroWork);
        s.PomodoroBreak = Read(PomodoroBreakBox, s.PomodoroBreak);
        s.PomodoroLong = Read(PomodoroLongBox, s.PomodoroLong);
        PomodoroWorkBox.Text = s.PomodoroWork.ToString();
        PomodoroBreakBox.Text = s.PomodoroBreak.ToString();
        PomodoroLongBox.Text = s.PomodoroLong.ToString();
        s.Save();
    }

    private void ApplyHotkey_Click(object sender, RoutedEventArgs e)
    {
        string text = HotkeyBox.Text.Trim();
        HotkeyStatus.Text = App.Pill.SetHotkey(text, out string error)
            ? $"Готово: {text}"
            : $"Не получилось: {error}";
    }

    private void ResetPill_Click(object sender, RoutedEventArgs e) => App.Pill.ResetPosition();

    private void Quit_Click(object sender, RoutedEventArgs e) => App.Quit();

    // ---------- стили глаз ----------

    private void BuildEyeStyles()
    {
        EyeStylesPanel.Children.Clear();
        foreach (string style in EyesControl.Styles)
        {
            bool selected = App.Settings.EyeStyle == style;
            var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var eyes = new EyesControl { EyeStyle = style, HorizontalAlignment = HorizontalAlignment.Center };
            eyes.LayoutTransform = new ScaleTransform(1.4, 1.4);
            content.Children.Add(new Border
            {
                Background = new SolidColorBrush(Theme.Rgb(0x0B, 0x0B, 0x0E)),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10, 7, 10, 7),
                Child = eyes,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            content.Children.Add(new TextBlock
            {
                Text = EyesControl.StyleName(style), FontSize = 12, Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)FindResource(selected ? "TextMain" : "TextDim"),
            });

            var tile = new Border
            {
                Child = content,
                Width = 100,
                Padding = new Thickness(6, 10, 6, 8),
                Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(12),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(selected ? Theme.Rgb(0x2A, 0x30, 0x52) : Theme.Rgb(0x1C, 0x1C, 0x22)),
                BorderBrush = selected ? (Brush)FindResource("Accent") : Brushes.Transparent,
                BorderThickness = new Thickness(1.5),
            };
            tile.MouseLeftButtonUp += (_, _) =>
            {
                App.Settings.EyeStyle = style;
                App.Settings.Save();
                App.Pill.ApplySettings();
                App.Panel?.UpdateCapsule();
                BuildEyeStyles();
            };
            EyeStylesPanel.Children.Add(tile);
        }
    }


    // ---------- голосовой помощник ----------

    private void LoadVoiceSettings()
    {
        AppSettings s = App.Settings;
        VoiceEnabledBox.IsChecked = s.VoiceEnabled;
        VoiceFollowUpBox.IsChecked = s.VoiceFollowUp;
        VoiceAckBox.IsChecked = s.VoiceAcknowledge;
        VoiceGreetBox.IsChecked = s.VoiceGreet;
        DuckMusicBox.IsChecked = s.DuckMusic;
        DuckOthersBox.IsChecked = s.DuckOtherApps;
        DuckLevelSlider.Value = s.DuckLevel;
        DuckLevelText.Text = DuckLevelLabel(s.DuckLevel);
        DuckOptions.IsEnabled = s.DuckMusic;
        VoiceHotkeyBox.Text = s.VoiceHotkey;

        FillVoicePicker(VoicePickButton, VoicePopup, VoicesPanel, SpeechService.Voices, s.VoiceName, id =>
        {
            App.Settings.VoiceName = id;
            App.Settings.Save();
            LoadFishSettings();
            if (App.Settings.VoiceGreet) App.Speech.PrecacheButler(); // фразы дворецкого — новым голосом
            if (SpeechService.IsFish(id) && !FishAudioTts.Configured)
                FishStatus.Text = "Вставьте ключ API и ID голоса ниже и нажмите «Сохранить и выбрать». Пока говорит Брайан.";
        });
        LoadFishSettings();

        LiveEnabledBox.IsChecked = s.LiveEnabled;
        LiveBargeInBox.IsChecked = s.WordInterrupt;
        EchoCancelBox.IsChecked = s.EchoCancel;
        ThinkingFillerBox.IsChecked = s.ThinkingFiller;
        InitiativeBox.IsChecked = s.Initiative;
        InitiativeOftenBox.IsChecked = s.InitiativeOften;
        InitiativeOftenBox.IsEnabled = s.Initiative;
        LiveOwnVoiceBox.IsChecked = s.LiveOwnVoice;
        LiveKeyBox.Password = s.GeminiKey;
        FillVoicePicker(LiveVoicePickButton, LiveVoicePopup, LiveVoicesPanel, GeminiLiveService.Voices, s.LiveVoice, id =>
        {
            App.Settings.LiveVoice = id;
            App.Settings.Save(); // голос применится со следующего разговора
        });

        AiPresetsPanel.Children.Clear();
        foreach (AiPreset preset in AssistantService.Presets)
        {
            var radio = new RadioButton
            {
                Content = preset.Name, GroupName = "AiPreset", IsChecked = s.AiPreset == preset.Key,
                Style = (Style)FindResource("SettingsRadio"), FontSize = 13,
            };
            radio.GroupName = "AiPreset";
            radio.Checked += (_, _) =>
            {
                App.Settings.AiPreset = preset.Key;
                if (preset.BaseUrl.Length > 0)
                {
                    AiUrlBox.Text = preset.BaseUrl;
                    AiModelBox.Text = preset.Model;
                    // у Claude для беседы — Sonnet: умнее и разговорчивее; у остальных — та же модель
                    AiChatModelBox.Text = preset.Key == "claude" ? "claude-sonnet-5-5" : "";
                }
                SetAiKeyButton(preset);
                ShowAiPresetFields(preset);
            };
            AiPresetsPanel.Children.Add(radio);
        }
        AiUrlBox.Text = s.AiBaseUrl;
        AiModelBox.Text = s.AiModel;
        AiChatModelBox.Text = s.AiChatModel;
        AiKeyBox.Password = s.AiKey;
        GroqKeyBox.Password = s.GroqKey;
        BackupBox.IsChecked = s.GroqBackup;
        BackupModelBox.Text = s.GroqBackupModel;
        SetAiKeyButton(AssistantService.Preset);
        ShowAiPresetFields(AssistantService.Preset);
        UpdateVoiceStatus();
    }

    private void SetAiKeyButton(AiPreset preset)
    {
        AiGetKeyButton.Visibility = preset.KeyUrl.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AiGetKeyButton.Content = preset.Key switch
        {
            "ollama" => "Скачать Ollama",
            "claude" => "Получить ключ",
            _ => "Получить бесплатный ключ",
        };
    }

    public void UpdateVoiceStatus()
    {
        VoiceService v = App.Voice;
        VoiceStatus.Text = v.Problem ?? (v.State switch
        {
            VoiceState.Off when App.Settings.VoiceEnabled => "Запускаю распознавание…",
            VoiceState.Off => "Выключено. Микрофон не используется.",
            _ => $"Слушаю микрофон. Скажи «Капсулка» или нажми {App.Settings.VoiceHotkey}."
                 + (GeminiLiveService.Available ? " Разговор — Gemini Live."
                    : CloudStt.Available ? " Команды распознаёт Whisper (Groq)." : " Команды распознаются офлайн — с ключом Groq будет точнее."),
        });
    }

    private void Voice_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        AppSettings s = App.Settings;
        bool enable = VoiceEnabledBox.IsChecked == true;
        s.VoiceFollowUp = VoiceFollowUpBox.IsChecked == true;
        s.VoiceAcknowledge = VoiceAckBox.IsChecked == true;
        bool greet = VoiceGreetBox.IsChecked == true;
        if (greet && !s.VoiceGreet) App.Speech.PrecacheButler();
        s.VoiceGreet = greet;
        s.DuckMusic = DuckMusicBox.IsChecked == true;
        s.DuckOtherApps = DuckOthersBox.IsChecked == true;
        DuckOptions.IsEnabled = s.DuckMusic;
        if (!s.DuckMusic) App.Ducker.ReleaseNow();
        if (enable != s.VoiceEnabled)
        {
            s.VoiceEnabled = enable;
            if (enable) App.Voice.Start();
            else App.Voice.Stop();
            App.Pill.SetVoiceHotkey(s.VoiceHotkey, out _);
        }
        s.Save();
        UpdateVoiceStatus();
    }

    private static string DuckLevelLabel(double level) => level <= 0.001 ? "тишина" : $"{Math.Round(level * 100)}%";

    private void DuckLevel_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DuckLevelText == null) return;
        DuckLevelText.Text = DuckLevelLabel(e.NewValue);
        if (_loadingSettings || !IsLoaded) return;
        App.Settings.DuckLevel = Math.Round(e.NewValue, 2);
        App.Settings.Save();
    }

    private void VoiceHotkey_Click(object sender, RoutedEventArgs e)
    {
        string text = VoiceHotkeyBox.Text.Trim();
        if (!App.Settings.VoiceEnabled)
        {
            App.Settings.VoiceHotkey = text;
            App.Settings.Save();
            VoiceStatus.Text = "Клавиша сохранена — заработает, когда включишь помощника.";
            return;
        }
        VoiceStatus.Text = App.Pill.SetVoiceHotkey(text, out string error) ? $"Готово: {text} — говорить без слова." : error;
    }

    private async void VoiceTest_Click(object sender, RoutedEventArgs e)
    {
        VoiceStatus.Text = "Говорю…";
        await App.Speech.SpeakAsync("Добрый день, сэр. Капсулка на связи и готова помочь.");
        bool fish = SpeechService.IsFish(App.Settings.VoiceName);
        VoiceStatus.Text = App.Speech.LastError != null
            ? (fish ? "Fish Audio не ответил, звучал запасной голос: " : "Нейронный голос не ответил, звучал голос Windows: ") + App.Speech.LastError
            : fish ? (FishAudioTts.Configured ? "Это ваш голос Fish Audio." : "Ключа Fish Audio нет — звучал Брайан.")
            : "Это нейронный голос Microsoft.";
    }

    private void GroqSave_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.GroqKey = GroqKeyBox.Password;
        App.Settings.Save();
        GroqStatus.Text = App.Settings.GroqKey.Length > 0
            ? "Ключ сохранён (зашифрован). Команды распознаёт Whisper на Groq."
            : "Ключ удалён — команды распознаются офлайн.";
        UpdateVoiceStatus();
    }

    private void GroqGetKey_Click(object sender, RoutedEventArgs e) => ShellHelper.Open("https://console.groq.com/keys");

    private void Backup_Changed(object sender, RoutedEventArgs e)
    {
        App.Settings.GroqBackup = BackupBox.IsChecked == true;
        App.Settings.Save();
    }

    private async void BackupTest_Click(object sender, RoutedEventArgs e)
    {
        AppSettings s = App.Settings;
        s.GroqBackup = BackupBox.IsChecked == true;
        s.GroqBackupModel = BackupModelBox.Text.Trim().Length > 0 ? BackupModelBox.Text.Trim() : "openai/gpt-oss-120b";
        s.Save();
        BackupModelBox.Text = s.GroqBackupModel;
        BackupStatus.Text = "Проверяю…";
        BackupStatus.Text = await AssistantService.TestBackupAsync();
    }

    private async void AiTest_Click(object sender, RoutedEventArgs e)
    {
        AppSettings s = App.Settings;
        s.AiBaseUrl = AiUrlBox.Text.Trim();
        s.AiModel = AiModelBox.Text.Trim();
        s.AiChatModel = AiChatModelBox.Text.Trim();
        s.AiKey = AiKeyBox.Password;
        // ключ Groq от «мозга» годится и для слуха
        if (s.GroqKey.Length == 0 && s.AiBaseUrl.Contains("groq.com", StringComparison.OrdinalIgnoreCase) && s.AiKey.Length > 0)
        {
            s.GroqKey = s.AiKey;
            GroqKeyBox.Password = s.GroqKey;
        }
        s.Save();
        AiStatus.Text = "Проверяю…";
        AiStatus.Text = await AssistantService.TestAsync();
    }

    /// <summary>«Дмитрий (мужской)» → («Дмитрий», «мужской»); «Charon — низкий…» → («Charon», «низкий…»).</summary>
    private static (string title, string note) SplitVoiceName(string name)
    {
        int dash = name.IndexOf(" — ", StringComparison.Ordinal);
        if (dash > 0) return (name[..dash], name[(dash + 3)..]);
        int paren = name.IndexOf(" (", StringComparison.Ordinal);
        if (paren > 0) return (name[..paren], name[(paren + 2)..].TrimEnd(')'));
        return (name, "");
    }

    /// <summary>Выбор голоса: кнопка с текущим голосом, по клику — всплывающий список (в строку они не помещались).</summary>
    private void FillVoicePicker(Button picker, System.Windows.Controls.Primitives.Popup popup, StackPanel list,
        (string id, string name)[] voices, string current, Action<string> select)
    {
        list.Children.Clear();
        (string id, string name) chosen = voices.FirstOrDefault(v => v.id == current);
        if (chosen.name == null) chosen = voices[0];

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock
        {
            Text = SplitVoiceName(chosen.name).title, FontSize = 13.5, Foreground = (Brush)FindResource("TextMain"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        head.Children.Add(new TextBlock
        {
            Text = "  " + SplitVoiceName(chosen.name).note, FontSize = 11.5, Foreground = (Brush)FindResource("TextDim"),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260,
        });
        head.Children.Add(new TextBlock
        {
            Text = "  ▾", FontSize = 12, Foreground = (Brush)FindResource("TextDim"), VerticalAlignment = VerticalAlignment.Center,
        });
        picker.Content = head;

        foreach ((string id, string name) in voices)
        {
            (string title, string note) = SplitVoiceName(name);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = id == chosen.id ? "✓" : "", Width = 22, FontSize = 14, Foreground = (Brush)FindResource("Accent"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = title, FontSize = 13.5, Foreground = (Brush)FindResource("TextMain") });
            if (note.Length > 0)
                text.Children.Add(new TextBlock { Text = note, FontSize = 11, Foreground = (Brush)FindResource("TextDim"), TextWrapping = TextWrapping.Wrap, MaxWidth = 300 });
            row.Children.Add(text);

            var button = new Button
            {
                Content = row,
                Style = (Style)FindResource("FlatButton"),
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 2),
                Padding = new Thickness(8, 6, 12, 6),
            };
            string picked = id;
            button.Click += (_, _) =>
            {
                select(picked);
                popup.IsOpen = false;
                FillVoicePicker(picker, popup, list, voices, picked, select);
            };
            list.Children.Add(button);
        }
    }

    private void VoicePicker_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string name } && FindName(name) is System.Windows.Controls.Primitives.Popup popup)
            popup.IsOpen = !popup.IsOpen;
    }

    private void Live_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        AppSettings s = App.Settings;
        s.LiveEnabled = LiveEnabledBox.IsChecked == true;
        s.WordInterrupt = LiveBargeInBox.IsChecked == true;
        bool echo = EchoCancelBox.IsChecked == true;
        bool echoChanged = echo != s.EchoCancel;
        s.EchoCancel = echo;
        s.ThinkingFiller = ThinkingFillerBox.IsChecked == true;
        s.Initiative = InitiativeBox.IsChecked == true;
        s.InitiativeOften = InitiativeOftenBox.IsChecked == true;
        InitiativeOftenBox.IsEnabled = s.Initiative;
        if (echoChanged) App.Voice.RestartMicrophone(); // другой микрофон — сразу, без перезапуска
        s.LiveOwnVoice = LiveOwnVoiceBox.IsChecked == true; // со следующего разговора
        if (LiveKeyBox.Password.Length > 0) s.GeminiKey = LiveKeyBox.Password;
        s.Save();
        LiveStatus.Text = !s.LiveEnabled ? "Выключено: Капсулка работает в обычном режиме."
            : GeminiLiveService.Key.Length == 0 ? "Нужен ключ Gemini — вставь его выше и нажми «Сохранить ключ»."
            : !s.VoiceEnabled ? "Включено. Ещё включи «Слушать слово «Капсулка»» выше."
            : "Включено. Скажи «Капсулка» — и разговаривай.";
    }

    private void LiveSave_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.GeminiKey = LiveKeyBox.Password;
        App.Settings.Save();
        Live_Changed(sender, e);
        if (App.Settings.GeminiKey.Length > 0 && !App.Settings.LiveEnabled)
            LiveStatus.Text = "Ключ сохранён (зашифрован). Включи галочку Gemini Live выше.";
    }

    private void LiveGetKey_Click(object sender, RoutedEventArgs e) => ShellHelper.Open("https://aistudio.google.com/apikey");

    private void AiGetKey_Click(object sender, RoutedEventArgs e)
    {
        string url = AssistantService.Preset.KeyUrl;
        if (url.Length > 0) ShellHelper.Open(url);
    }


    /// <summary>«Не беспокоить» поменялся (меню, голос, пункт управления) — обновить галочки.</summary>
    public void LoadDnd()
    {
        bool was = _loadingSettings;
        _loadingSettings = true;
        AppSettings s = App.Settings;
        DndManualBox.IsChecked = s.DndManual;
        DndFullscreenBox.IsChecked = s.DndFullscreen;
        DndHidePillBox.IsChecked = s.DndHidePill;
        DndHidePillBox.IsEnabled = s.DndFullscreen;
        DndScheduleBox.IsChecked = s.DndSchedule;
        if (!DndFromBox.IsKeyboardFocused) DndFromBox.Text = s.DndFrom;
        if (!DndToBox.IsKeyboardFocused) DndToBox.Text = s.DndTo;
        _loadingSettings = was;
    }

    private void Dnd_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        AppSettings s = App.Settings;
        s.DndFullscreen = DndFullscreenBox.IsChecked == true;
        s.DndHidePill = DndHidePillBox.IsChecked == true;
        s.DndSchedule = DndScheduleBox.IsChecked == true;
        App.SetDnd(DndManualBox.IsChecked == true); // сохраняет и обновляет капсулу
    }

    private void DndTime_LostFocus(object sender, RoutedEventArgs e)
    {
        var box = (TextBox)sender;
        if (TimeSpan.TryParse(box.Text.Trim(), out TimeSpan t) && t.TotalHours < 24)
        {
            string value = $"{t.Hours:00}:{t.Minutes:00}";
            box.Text = value;
            if (box == DndFromBox) App.Settings.DndFrom = value;
            else App.Settings.DndTo = value;
            App.Settings.Save();
        }
        else
        {
            box.Text = box == DndFromBox ? App.Settings.DndFrom : App.Settings.DndTo;
        }
    }


    // ---------- обновления ----------

    private void UpdateUpdater()
    {
        UpdateService u = App.Updater;
        string current = UpdateService.Current.ToString(3);
        UpdateStatusText.Text = u.IsBusy ? UpdateStatusText.Text
            : u.LatestTag == null ? $"Установлена версия {current}"
            : u.Available ? $"Установлена {current} · доступна {u.LatestTag}"
            : $"Установлена последняя версия ({current})";
        UpdateInstallButton.Visibility = u.Available ? Visibility.Visible : Visibility.Collapsed;
        UpdateNotesButton.Visibility = u.Available && !string.IsNullOrWhiteSpace(u.LatestNotes) ? Visibility.Visible : Visibility.Collapsed;
        UpdateCheckButton.IsEnabled = UpdateInstallButton.IsEnabled = !u.IsBusy;
    }

    private async void UpdateCheck_Click(object sender, RoutedEventArgs e)
    {
        UpdateStatusText.Text = "Проверяю…";
        try
        {
            await App.Updater.CheckAsync();
            UpdateUpdater();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Не удалось проверить: " + ex.Message;
        }
    }

    private async void UpdateInstall_Click(object sender, RoutedEventArgs e)
    {
        var progress = new Progress<string>(t => UpdateStatusText.Text = t);
        try
        {
            await App.Updater.InstallAsync(progress);
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            UpdateStatusText.Text = "Не удалось обновить: " + ex.Message;
            UpdateUpdater();
        }
    }

    private void UpdateNotes_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(App.Updater.LatestNotes ?? "", $"Что нового в {App.Updater.LatestTag}", MessageBoxButton.OK, MessageBoxImage.Information);

    private void AutoUpdate_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.AutoUpdateCheck = AutoUpdateBox.IsChecked == true;
        App.Settings.Save();
    }

    // ---------- резервная копия ----------

    private void BackupExport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"CapsulDock-backup-{DateTime.Now:yyyy-MM-dd}.zip",
            Filter = "Резервная копия (*.zip)|*.zip",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            BackupStatusText.Text = BackupService.Export(dialog.FileName);
        }
        catch (Exception ex)
        {
            BackupStatusText.Text = "Не удалось сохранить: " + ex.Message;
        }
    }

    private void BackupImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Резервная копия (*.zip)|*.zip" };
        if (dialog.ShowDialog() != true) return;
        if (MessageBox.Show("Текущие настройки, заметки и ярлыки заменятся данными из копии, остров перезапустится. Продолжить?",
                "Восстановить из копии", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            BackupService.Import(dialog.FileName);
            App.Restart(saveSettings: false);
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            BackupStatusText.Text = "Не удалось восстановить: " + ex.Message;
        }
    }

    // ---------- журнал ошибок ----------

    private static string LogPath => System.IO.Path.Combine(AppSettings.DataDir, "error.log");

    private void UpdateLogStatus()
    {
        var info = new System.IO.FileInfo(LogPath);
        LogStatusText.Text = !info.Exists || info.Length == 0
            ? "Ошибок не было"
            : $"Записей: {System.IO.File.ReadAllText(LogPath).Split("\n\n[", StringSplitOptions.RemoveEmptyEntries).Length}, последняя — {info.LastWriteTime:dd.MM HH:mm}. Если что-то сломалось, нажми «Скопировать» и пришли текст.";
    }

    private void LogCopy_Click(object sender, RoutedEventArgs e)
    {
        string text = System.IO.File.Exists(LogPath) ? System.IO.File.ReadAllText(LogPath) : "";
        string header = $"Wikar Dynamic Capsul {UpdateService.Current.ToString(3)} · Windows {Environment.OSVersion.Version} · " +
                        $"{(SystemMonitorService.IsAdmin ? "администратор" : "обычные права")}\n\n";
        // последние ~30 КБ, чтобы влезло в сообщение
        if (text.Length > 30000) text = "…\n" + text[^30000..];
        Clipboard.SetText(header + (text.Length > 0 ? text : "Ошибок нет"));
        LogStatusText.Text = "Скопировано в буфер обмена";
    }

    private void LogOpen_Click(object sender, RoutedEventArgs e)
    {
        if (!System.IO.File.Exists(LogPath))
        {
            LogStatusText.Text = "Ошибок не было — журнал пуст";
            return;
        }
        ShellHelper.Open(LogPath);
    }

    private void LogClear_Click(object sender, RoutedEventArgs e)
    {
        try { System.IO.File.Delete(LogPath); } catch { }
        UpdateLogStatus();
    }


    // ---------- оформление капсулы ----------

    private void BuildPillThemes()
    {
        PillThemes.Children.Clear();
        foreach ((string key, string name, Color color) in PillWindow.Themes)
        {
            bool selected = App.Settings.PillTheme == key;
            var swatch = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Theme.Argb(0x55, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(swatch);
            content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button
            {
                Content = content,
                Style = (Style)FindResource("FlatButton"),
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(9, 5, 11, 5),
                FontSize = 12.5,
                Background = selected ? new SolidColorBrush(Theme.Rgb(0x3A, 0x45, 0x80)) : new SolidColorBrush(Theme.Rgb(0x24, 0x24, 0x2A)),
            };
            b.Click += (_, _) =>
            {
                App.Settings.PillTheme = key;
                App.Settings.Save();
                App.Pill.ApplySettings();
                BuildPillThemes();
            };
            PillThemes.Children.Add(b);
        }
    }

    private void PillOpacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (PillOpacityText == null) return;
        PillOpacityText.Text = $"{Math.Round(e.NewValue * 100)}%";
        // при создании окна ползунок сам выставляет минимум — остров ещё не готов, сохранять нечего
        if (_loadingSettings || !IsLoaded) return;
        App.Settings.PillOpacity = Math.Round(e.NewValue, 2);
        App.Settings.Save();
        App.Pill.ApplySettings();
    }

    private void Look_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        AppSettings s = App.Settings;
        s.MusicGlow = MusicGlowBox.IsChecked == true;
        s.MusicTint = MusicTintBox.IsChecked == true;
        s.MusicOutline = MusicOutlineBox.IsChecked == true;
        if (s.MusicLyrics != (MusicLyricsBox.IsChecked == true))
        {
            s.MusicLyrics = MusicLyricsBox.IsChecked == true;
            App.Panel?.ResetLyrics();
        }
        s.Visualizer = VisOff.IsChecked == true ? "off" : VisSimple.IsChecked == true ? "simple" : "spectrum";
        s.Save();
        App.Pill.ApplySettings();
    }
}
