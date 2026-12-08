using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Capsule.Desktop;

public sealed record CapsuleSettings(string ProviderName, string BaseUrl, string Model)
{
    public bool EnableAgentTools { get; init; } = true;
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

    public CapsuleSettings? Result { get; private set; }

    public SettingsWindow(CapsuleSettings current)
    {
        Title = "Capsule — Settings";
        Width = 540;
        Height = 420;
        MinWidth = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = System.Windows.Media.Brushes.Black;
        Foreground = System.Windows.Media.Brushes.White;

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = "AI PROVIDER", FontSize = 18, Margin = new Thickness(0, 0, 0, 18) });
        root.Children.Add(new TextBlock { Text = "Provider name", Margin = new Thickness(0, 0, 0, 5) });
        _provider = AddInput(root, current.ProviderName);
        root.Children.Add(new TextBlock { Text = "OpenAI-compatible API URL", Margin = new Thickness(0, 12, 0, 5) });
        _endpoint = AddInput(root, current.BaseUrl);
        root.Children.Add(new TextBlock { Text = "Model", Margin = new Thickness(0, 12, 0, 5) });
        _model = AddInput(root, current.Model);
        _agentTools = new CheckBox
        {
            Content = "Enable local agent tools (requires model function-calling support)",
            IsChecked = current.EnableAgentTools,
            Margin = new Thickness(0, 14, 0, 0),
            Foreground = System.Windows.Media.Brushes.White
        };
        root.Children.Add(_agentTools);
        root.Children.Add(new TextBlock
        {
            Text = "API credentials are read from environment variables and are never saved in this file.",
            TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 14, 0, 14)
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "CANCEL", MinWidth = 90, Margin = new Thickness(4) };
        cancel.Click += (_, _) => { DialogResult = false; };
        var save = new Button { Content = "SAVE", MinWidth = 90, Margin = new Thickness(4) };
        save.Click += (_, _) =>
        {
            if (!Uri.TryCreate(_endpoint.Text.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                MessageBox.Show(this, "Enter a valid HTTP or HTTPS API URL.", "Invalid endpoint",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(_provider.Text) || string.IsNullOrWhiteSpace(_model.Text))
            {
                MessageBox.Show(this, "Provider name and model are required.", "Missing settings",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Result = new CapsuleSettings(_provider.Text.Trim(), uri.ToString().TrimEnd('/'), _model.Text.Trim())
            {
                EnableAgentTools = _agentTools.IsChecked == true
            };
            DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        root.Children.Add(buttons);
        Content = root;
    }

    private static TextBox AddInput(Panel parent, string value)
    {
        var input = new TextBox { Text = value, MinHeight = 34, Padding = new Thickness(8) };
        parent.Children.Add(input);
        return input;
    }
}
