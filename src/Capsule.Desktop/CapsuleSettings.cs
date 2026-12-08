using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Capsule.Desktop;

public sealed record CapsuleSettings(string ProviderName, string BaseUrl, string Model)
{
    public bool EnableAgentTools { get; init; } = true;
    public string WakeWordName { get; init; } = "Jarvis";
    public bool WakeWordEnabled { get; init; }
    public string PrimarySpeechCulture { get; init; } = "ru-RU";
    public string SecondarySpeechCulture { get; init; } = "en-US";
    public bool AutoDetectSpeechLanguage { get; init; } = true;
    public Dictionary<string, string> VoiceDictionary { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public static CapsuleSettings Defaults => new("Ollama", "http://localhost:11434/v1", "qwen2.5:7b");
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
            return JsonSerializer.Deserialize<CapsuleSettings>(File.ReadAllText(FilePath))
                   ?? CapsuleSettings.Defaults;
        }
        catch { return CapsuleSettings.Defaults; }
    }

    public static void Save(CapsuleSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, FilePath, true);
    }
}

internal sealed class SettingsWindow : Window
{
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

    public CapsuleSettings? Result { get; private set; }

    public SettingsWindow(CapsuleSettings current)
    {
        Title = "Capsule — Settings";
        Width = 620;
        Height = 820;
        MinWidth = 540;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = System.Windows.Media.Brushes.Black;
        Foreground = System.Windows.Media.Brushes.White;

        var root = new StackPanel { Margin = new Thickness(22) };
        root.Children.Add(Heading("AI PROVIDER"));
        root.Children.Add(Label("Provider name"));
        _provider = AddInput(root, current.ProviderName);
        root.Children.Add(Label("OpenAI-compatible API URL"));
        _endpoint = AddInput(root, current.BaseUrl);
        root.Children.Add(Label("Model"));
        _model = AddInput(root, current.Model);
        _agentTools = new CheckBox
        {
            Content = "Enable local agent tools",
            IsChecked = current.EnableAgentTools,
            Margin = new Thickness(0, 10, 0, 12),
            Foreground = System.Windows.Media.Brushes.White
        };
        root.Children.Add(_agentTools);

        root.Children.Add(Heading("VOICE · WAKE WORD"));
        root.Children.Add(Label("Wake phrase (recognized locally by the installed Windows speech engine)"));
        _wakeWord = AddInput(root, current.WakeWordName);
        _wakeWordEnabled = new CheckBox
        {
            Content = "Allow local wake-word listening (start it manually with the WAKE button)",
            IsChecked = current.WakeWordEnabled,
            IsEnabled = true,
            Margin = new Thickness(0, 8, 0, 12),
            Foreground = System.Windows.Media.Brushes.White
        };
        root.Children.Add(_wakeWordEnabled);

        root.Children.Add(Heading("SPEECH LANGUAGES"));
        root.Children.Add(Label("Primary culture (example: ru-RU)"));
        _primaryCulture = AddInput(root, current.PrimarySpeechCulture);
        root.Children.Add(Label("Secondary culture (example: en-US)"));
        _secondaryCulture = AddInput(root, current.SecondarySpeechCulture);
        _autoDetect = new CheckBox
        {
            Content = "Automatic Russian / English detection (not supported by the installed Windows recognizer; use the RU / EN button)",
            IsChecked = false,
            IsEnabled = false,
            Margin = new Thickness(0, 8, 0, 12),
            Foreground = System.Windows.Media.Brushes.White
        };
        root.Children.Add(_autoDetect);

        root.Children.Add(Heading("PERSONAL PRONUNCIATION DICTIONARY"));
        root.Children.Add(new TextBlock
        {
            Text = "One alias per line: spoken form = exact name. Example: вандерер = Wanderer",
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
            Text = "Wake phrase detection runs locally through a Windows speech grammar. The microphone remains active while WAKE mode is on; after the phrase is detected, Capsule listens for a command for 12 seconds. RU / EN switches between installed speech recognizers. API credentials remain in environment variables.",
            TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 12, 0, 12)
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "CANCEL", MinWidth = 90, Margin = new Thickness(4) };
        cancel.Click += (_, _) => DialogResult = false;
        var save = new Button { Content = "SAVE", MinWidth = 90, Margin = new Thickness(4) };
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
            MessageBox.Show(this, "Enter a valid HTTP or HTTPS API URL.", "Invalid endpoint",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(_provider.Text) || string.IsNullOrWhiteSpace(_model.Text)
            || string.IsNullOrWhiteSpace(_wakeWord.Text))
        {
            MessageBox.Show(this, "Provider, model and wake phrase are required.", "Missing settings",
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
            MessageBox.Show(this, "Enter valid Windows culture names, for example ru-RU and en-US.",
                "Invalid speech language", MessageBoxButton.OK, MessageBoxImage.Warning);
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

        Result = new CapsuleSettings(_provider.Text.Trim(), uri.ToString().TrimEnd('/'), _model.Text.Trim())
        {
            EnableAgentTools = _agentTools.IsChecked == true,
            WakeWordName = _wakeWord.Text.Trim(),
            WakeWordEnabled = _wakeWordEnabled.IsChecked == true,
            PrimarySpeechCulture = _primaryCulture.Text.Trim(),
            SecondarySpeechCulture = _secondaryCulture.Text.Trim(),
            AutoDetectSpeechLanguage = _autoDetect.IsChecked == true,
            VoiceDictionary = dictionary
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
