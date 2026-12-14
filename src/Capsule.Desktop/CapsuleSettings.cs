using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Capsule.Infrastructure;

namespace Capsule.Desktop;

public sealed record CapsuleSettings(string ProviderName, string BaseUrl, string Model)
{
    public bool EnableAgentTools { get; init; } = true;
    public string WakeWordName { get; init; } = "Капсула";
    public bool WakeWordEnabled { get; init; }
    public string PrimarySpeechCulture { get; init; } = "ru-RU";
    public string SecondarySpeechCulture { get; init; } = "en-US";
    public bool AutoDetectSpeechLanguage { get; init; } = true;
    public Dictionary<string, string> VoiceDictionary { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string Language { get; init; } = "ru";
    public string FishAudioApiKeyProtected { get; init; } = "";
    public string FishAudioVoiceId { get; init; } = "";
    public string FishAudioModel { get; init; } = "s2.1-pro-free";
    public string FishAudioLatency { get; init; } = "balanced";
    public double FishAudioSpeed { get; init; } = 1.0;
    public static CapsuleSettings Defaults => new("Codex", "http://127.0.0.1", "Codex App Server");
    [System.Text.Json.Serialization.JsonIgnore]
    public string FishAudioApiKey => string.IsNullOrEmpty(FishAudioApiKeyProtected)
        ? "" : WindowsSecretProtector.Unprotect(FishAudioApiKeyProtected);
}

internal static class CapsuleSettingsStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Wikaar", "Capsule", "settings.json");

    public static CapsuleSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return CapsuleSettings.Defaults;
            var settings = JsonSerializer.Deserialize<CapsuleSettings>(File.ReadAllText(FilePath, System.Text.Encoding.UTF8))
                   ?? CapsuleSettings.Defaults;
            var defaults = CapsuleSettings.Defaults;
            // JSON can hold nulls for missing or hand-edited values, and the deserializer rebuilds the
            // dictionary without the case-insensitive comparer the voice dictionary relies on.
            return settings with
            {
                ProviderName = string.IsNullOrWhiteSpace(settings.ProviderName) ? defaults.ProviderName : settings.ProviderName,
                BaseUrl = string.IsNullOrWhiteSpace(settings.BaseUrl) ? defaults.BaseUrl : settings.BaseUrl,
                Model = string.IsNullOrWhiteSpace(settings.Model) ? defaults.Model : settings.Model,
                WakeWordName = string.IsNullOrWhiteSpace(settings.WakeWordName) ? defaults.WakeWordName : settings.WakeWordName,
                PrimarySpeechCulture = string.IsNullOrWhiteSpace(settings.PrimarySpeechCulture) ? defaults.PrimarySpeechCulture : settings.PrimarySpeechCulture,
                SecondarySpeechCulture = string.IsNullOrWhiteSpace(settings.SecondarySpeechCulture) ? defaults.SecondarySpeechCulture : settings.SecondarySpeechCulture,
                VoiceDictionary = new Dictionary<string, string>(
                    (settings.VoiceDictionary ?? new Dictionary<string, string>())
                        .Where(x => !string.IsNullOrWhiteSpace(x.Key) && !string.IsNullOrWhiteSpace(x.Value))
                        .DistinctBy(x => x.Key, StringComparer.OrdinalIgnoreCase),
                    StringComparer.OrdinalIgnoreCase),
                FishAudioApiKeyProtected = settings.FishAudioApiKeyProtected ?? "",
                FishAudioVoiceId = settings.FishAudioVoiceId ?? "",
                FishAudioModel = string.IsNullOrWhiteSpace(settings.FishAudioModel) ? defaults.FishAudioModel : settings.FishAudioModel,
                FishAudioLatency = string.IsNullOrWhiteSpace(settings.FishAudioLatency) ? defaults.FishAudioLatency : settings.FishAudioLatency,
                FishAudioSpeed = double.IsFinite(settings.FishAudioSpeed) ? Math.Clamp(settings.FishAudioSpeed, 0.5, 2.0) : defaults.FishAudioSpeed,
                Language = settings.Language is "en" ? "en" : "ru"
            };
        }
        catch { return CapsuleSettings.Defaults; }
    }

    public static void Save(CapsuleSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }), System.Text.Encoding.UTF8);
        File.Move(temp, FilePath, true);
    }
}

internal sealed class SettingsWindow : Window
{
    private readonly CapsuleSettings _initialSettings;
    private readonly TextBox _provider;
    private readonly TextBox _endpoint;
    private readonly TextBox _model;
    private readonly CheckBox _agentTools;
    private readonly TextBox _wakeWord;
    private readonly CheckBox _wakeWordEnabled;
    private readonly TextBox _primaryCulture;
    private readonly TextBox _secondaryCulture;
    private readonly CheckBox _autoDetect;
    private readonly TextBox _dictionary;
    private readonly PasswordBox _fishKey;
    private readonly CheckBox _removeFishKey;
    private readonly TextBox _fishVoice, _fishModel, _fishLatency, _fishSpeed;
    private readonly ComboBox _languageBox;
    private readonly string _language;

    public CapsuleSettings? Result { get; private set; }

    public SettingsWindow(CapsuleSettings current)
    {
        _initialSettings = current;
        _language = current.Language;
        bool ru = _language == "ru";
        string T(string en, string russian) => ru ? russian : en;
        Title = T("Capsule — Settings", "Capsule — Настройки");
        Width = 620;
        Height = 820;
        MinWidth = 540;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = System.Windows.Media.Brushes.Black;
        Foreground = System.Windows.Media.Brushes.White;

        var root = new StackPanel { Margin = new Thickness(22) };
        root.Children.Add(Label(T("Interface language", "Язык интерфейса")));
        _languageBox = new ComboBox { MinHeight = 32, Margin = new Thickness(0, 0, 0, 8) };
        _languageBox.Items.Add("Русский"); _languageBox.Items.Add("English");
        _languageBox.SelectedIndex = current.Language == "ru" ? 0 : 1;
        root.Children.Add(_languageBox);
        root.Children.Add(Heading(T("AI PROVIDER", "ИИ-ПРОВАЙДЕР")));
        root.Children.Add(Label(T("Provider name", "Название провайдера")));
        _provider = AddInput(root, current.ProviderName);
        root.Children.Add(Label(T("OpenAI-compatible API URL", "URL API, совместимый с OpenAI")));
        _endpoint = AddInput(root, current.BaseUrl);
        root.Children.Add(Label(T("Model", "Модель")));
        _model = AddInput(root, current.Model);
        root.Children.Add(new TextBlock
        {
            Text = T("Gemini CLI: set provider name to 'Gemini CLI' and model to gemini-2.5-flash or gemini-2.5-pro. Sign in once by running 'gemini' in PowerShell.", "Gemini CLI: укажите провайдера 'Gemini CLI' и модель gemini-2.5-flash или gemini-2.5-pro. Для входа один раз запустите 'gemini' в PowerShell."),
            TextWrapping = TextWrapping.Wrap, Opacity = 0.72, Margin = new Thickness(0, 4, 0, 8)
        });
        _agentTools = new CheckBox
        {
            Content = T("Enable local agent tools", "Разрешить локальные инструменты агента"),
            IsChecked = current.EnableAgentTools,
            Margin = new Thickness(0, 10, 0, 12),
            Foreground = System.Windows.Media.Brushes.White
        };
        root.Children.Add(_agentTools);

        root.Children.Add(Heading(T("VOICE · WAKE WORD", "ГОЛОС · КОДОВАЯ ФРАЗА")));
        root.Children.Add(Label(T("Wake phrase (recognized locally by Vosk)", "Кодовая фраза (распознаётся локально Vosk)")));
        _wakeWord = AddInput(root, current.WakeWordName);
        _wakeWordEnabled = new CheckBox
        {
            Content = T("Respond to this name (listening locally; resumes on launch; toggle with WAKE)", "Откликаться на это имя (слушает локально, включается при запуске; кнопка ПО ИМЕНИ)"),
            IsChecked = current.WakeWordEnabled,
            IsEnabled = true,
            Margin = new Thickness(0, 8, 0, 12),
            Foreground = System.Windows.Media.Brushes.White
        };
        root.Children.Add(_wakeWordEnabled);

        root.Children.Add(Heading(T("SPEECH LANGUAGES", "ЯЗЫКИ РЕЧИ")));
        root.Children.Add(Label(T("Primary culture (example: ru-RU)", "Основной язык (например, ru-RU)")));
        _primaryCulture = AddInput(root, current.PrimarySpeechCulture);
        root.Children.Add(Label(T("Secondary culture (example: en-US)", "Дополнительный язык (например, en-US)")));
        _secondaryCulture = AddInput(root, current.SecondarySpeechCulture);
        _autoDetect = new CheckBox
        {
            Content = T("Automatic Russian / English detection (use RU / EN button)", "Автоопределение русского / английского (переключайте кнопкой RU / EN)"),
            IsChecked = false,
            IsEnabled = false,
            Margin = new Thickness(0, 8, 0, 12),
            Foreground = System.Windows.Media.Brushes.White
        };
        root.Children.Add(_autoDetect);

        root.Children.Add(Heading(T("PERSONAL PRONUNCIATION DICTIONARY", "ЛИЧНЫЙ СЛОВАРЬ ПРОИЗНОШЕНИЯ")));
        root.Children.Add(new TextBlock
        {
            Text = T("One alias per line: spoken form = exact name. Example: вандерер = Wanderer", "Один вариант на строку: произнесённое слово = точное имя. Например: вандерер = Wanderer"),
            TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 4, 0, 6)
        });
        _dictionary = new TextBox
        {
            Text = string.Join(Environment.NewLine, current.VoiceDictionary.Select(x => $"{x.Key} = {x.Value}")),
            MinHeight = 110, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8)
        };
        root.Children.Add(_dictionary);
        root.Children.Add(new TextBlock
        {
            Text = T("The name and dictation are recognized locally by Vosk. Say the name and a command (\"Capsule, what time is it\") or pause after the name: Capsule beeps and waits 12 seconds for the command, sends it and answers aloud when Fish Audio is configured. RU / EN switches the Vosk model.", "Имя и диктовка распознаются локально через Vosk. Скажите имя и команду («Капсула, который час») или сделайте паузу после имени: Capsule издаст сигнал и 12 секунд ждёт команду, затем отправит её и ответит голосом, если настроен Fish Audio. RU / EN переключает модель Vosk."),
            TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 12, 0, 12)
        });

        root.Children.Add(Heading(T("FISH AUDIO · SPEECH OUTPUT", "FISH AUDIO · СИНТЕЗ РЕЧИ")));
        root.Children.Add(Label(T("API key (encrypted with Windows DPAPI for this Windows account)", "API-ключ (зашифрован Windows DPAPI для этой учётной записи)")));
        _fishKey = new PasswordBox { MinHeight = 32, Padding = new Thickness(8), ToolTip = T("Leave empty to keep the saved key", "Оставьте пустым, чтобы сохранить текущий ключ") };
        root.Children.Add(_fishKey);
        _removeFishKey = new CheckBox
        {
            Content = T("Remove the saved key", "Удалить сохранённый ключ"),
            Margin = new Thickness(0, 6, 0, 8), Foreground = System.Windows.Media.Brushes.White
        };
        root.Children.Add(_removeFishKey);
        root.Children.Add(Label(T("Voice ID or Fish Audio share URL", "ID голоса или ссылка Fish Audio")));
        _fishVoice = AddInput(root, current.FishAudioVoiceId);
        root.Children.Add(Label(T("Model", "Модель")));
        _fishModel = AddInput(root, current.FishAudioModel);
        root.Children.Add(Label(T("Latency: balanced, low or normal", "Задержка: balanced, low или normal")));
        _fishLatency = AddInput(root, current.FishAudioLatency);
        root.Children.Add(Label(T("Speed (0.5–2.0)", "Скорость (0,5–2,0)")));
        _fishSpeed = AddInput(root, current.FishAudioSpeed.ToString(CultureInfo.InvariantCulture));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = T("CANCEL", "ОТМЕНА"), MinWidth = 90, Margin = new Thickness(4) };
        cancel.Click += (_, _) => DialogResult = false;
        var save = new Button { Content = T("SAVE", "СОХРАНИТЬ"), MinWidth = 90, Margin = new Thickness(4) };
        save.Click += (_, _) => SaveSettings();
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        root.Children.Add(buttons);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
        Content = scroll;
    }

    private void SaveSettings()
    {
        if (!Uri.TryCreate(_endpoint.Text.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            MessageBox.Show(this, _language == "ru" ? "Укажите корректный URL HTTP или HTTPS." : "Enter a valid HTTP or HTTPS API URL.", _language == "ru" ? "Неверный адрес" : "Invalid endpoint",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(_provider.Text) || string.IsNullOrWhiteSpace(_model.Text)
            || string.IsNullOrWhiteSpace(_wakeWord.Text))
        {
            MessageBox.Show(this, _language == "ru" ? "Укажите провайдера, модель и кодовую фразу." : "Provider, model and wake phrase are required.",
                _language == "ru" ? "Не заполнены настройки" : "Missing settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            _ = CultureInfo.GetCultureInfo(_primaryCulture.Text.Trim());
            _ = CultureInfo.GetCultureInfo(_secondaryCulture.Text.Trim());
        }
        catch (CultureNotFoundException)
        {
            MessageBox.Show(this,
                _language == "ru" ? "Укажите корректные языки Windows, например ru-RU и en-US." : "Enter valid Windows culture names, for example ru-RU and en-US.",
                _language == "ru" ? "Неверный язык речи" : "Invalid speech language", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in _dictionary.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0 || separator == line.Length - 1) continue;
            var alias = line[..separator].Trim();
            var canonical = line[(separator + 1)..].Trim();
            if (alias.Length > 0 && canonical.Length > 0) dictionary[alias] = canonical;
        }

        if (!double.TryParse(_fishSpeed.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var fishSpeed)
            || !double.IsFinite(fishSpeed) || fishSpeed is < 0.5 or > 2.0)
        {
            MessageBox.Show(this, _language == "ru" ? "Скорость Fish Audio должна быть от 0,5 до 2,0." : "Fish Audio speed must be between 0.5 and 2.0.");
            return;
        }
        var savedKey = _initialSettings.FishAudioApiKeyProtected;
        if (_removeFishKey.IsChecked == true) savedKey = "";
        if (!string.IsNullOrWhiteSpace(_fishKey.Password)) savedKey = WindowsSecretProtector.Protect(_fishKey.Password.Trim());

        Result = new CapsuleSettings(_provider.Text.Trim(), uri.ToString().TrimEnd('/'), _model.Text.Trim())
        {
            EnableAgentTools = _agentTools.IsChecked == true,
            WakeWordName = _wakeWord.Text.Trim(),
            WakeWordEnabled = _wakeWordEnabled.IsChecked == true,
            PrimarySpeechCulture = _primaryCulture.Text.Trim(),
            SecondarySpeechCulture = _secondaryCulture.Text.Trim(),
            AutoDetectSpeechLanguage = _autoDetect.IsChecked == true,
            VoiceDictionary = dictionary,
            Language = _languageBox.SelectedIndex == 1 ? "en" : "ru",
            FishAudioApiKeyProtected = savedKey,
            FishAudioVoiceId = _fishVoice.Text.Trim(),
            FishAudioModel = string.IsNullOrWhiteSpace(_fishModel.Text) ? "s2.1-pro-free" : _fishModel.Text.Trim(),
            FishAudioLatency = _fishLatency.Text.Trim() is "low" or "normal" ? _fishLatency.Text.Trim() : "balanced",
            FishAudioSpeed = fishSpeed
        };
        DialogResult = true;
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 16, Foreground = System.Windows.Media.Brushes.LightSkyBlue,
        Margin = new Thickness(0, 16, 0, 8)
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text, Margin = new Thickness(0, 6, 0, 4), Opacity = 0.9
    };

    private static TextBox AddInput(Panel parent, string value)
    {
        var input = new TextBox { Text = value, MinHeight = 32, Padding = new Thickness(8) };
        parent.Children.Add(input);
        return input;
    }
}
