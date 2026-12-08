using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Capsule.AI;
using Capsule.Core;
using Capsule.Memory;
using Capsule.Infrastructure;

namespace Capsule.Desktop;

public partial class MainWindow : Window
{
    private readonly List<ChatMessage> _history = new();
    private readonly IChatProvider _provider;
    private readonly ConversationStore _store = new(UserDataPaths.Conversations);

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        var url = Environment.GetEnvironmentVariable("CAPSULE_AI_BASE_URL") ?? "http://localhost:11434/v1";
        var model = Environment.GetEnvironmentVariable("CAPSULE_AI_MODEL") ?? "qwen2.5:7b";
        var key = Environment.GetEnvironmentVariable("CAPSULE_AI_API_KEY") ?? "";
        var name = Environment.GetEnvironmentVariable("CAPSULE_AI_PROVIDER") ?? "Ollama";
        _provider = new OpenAiCompatibleProvider(name, url, model, key);
        ProviderHint.Text = $"Provider: {name}  •  {model}";
        StatusText.Text = "READY  /  LOCAL PROVIDER";
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
        NeuralCore.SetState(AssistantState.Standby);
        AddMessage("CAPSULE", $"Core initialized. Provider: {name}. Endpoint: {url}. Model: {model}.", false);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var saved = await _store.LoadAsync();
            _history.Clear();
            _history.AddRange(saved.TakeLast(40));
            foreach (var item in _history) AddMessage(item.Role == "user" ? "YOU" : "CAPSULE", item.Content, item.Role == "user");
        }
        catch (Exception ex) { AddMessage("MEMORY", ex.Message, false, true); }
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async void MessageInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift)
        {
            e.Handled = true;
            await SendAsync();
        }
    }

    private async Task SendAsync()
    {
        var text = MessageInput.Text.Trim();
        if (text.Length == 0 || SendButton.IsEnabled == false) return;
        MessageInput.Clear();
        AddMessage("YOU", text, true);
        _history.Add(new ChatMessage("user", text, DateTimeOffset.UtcNow));
        await _store.SaveAsync(_history.TakeLast(40));
        SetBusy(true, AssistantState.Thinking, "THINKING");
        try
        {
            var response = await _provider.CompleteAsync(new ChatRequest(_history,
                "You are Capsule, a helpful desktop AI assistant. Be clear, practical, and reply in the user's language."));
            _history.Add(new ChatMessage("assistant", response.Text, DateTimeOffset.UtcNow));
            await _store.SaveAsync(_history.TakeLast(40));
            AddMessage("CAPSULE", response.Text, false);
            SetBusy(false, AssistantState.Standby, "READY");
        }
        catch (Exception ex)
        {
            AddMessage("SYSTEM ERROR", ex.Message, false, true);
            SetBusy(false, AssistantState.Error, "PROVIDER ERROR");
        }
    }

    private void SetBusy(bool busy, AssistantState state, string status)
    {
        SendButton.IsEnabled = !busy;
        MessageInput.IsEnabled = !busy;
        StatusText.Text = status;
        StatusDot.Fill = new SolidColorBrush(busy ? Color.FromRgb(66, 217, 255) :
            state == AssistantState.Error ? Color.FromRgb(235, 105, 105) : Color.FromRgb(66, 217, 150));
        NeuralCore.SetState(state);
    }

    private void AddMessage(string author, string text, bool user, bool error = false)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        panel.Children.Add(new TextBlock
        {
            Text = author, FontSize = 10, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(error ? Color.FromRgb(255, 130, 130) :
                user ? Color.FromRgb(66, 217, 255) : Color.FromRgb(155, 238, 255)),
            Margin = new Thickness(0, 0, 0, 5)
        });
        panel.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(220, 236, 247))
        });
        ChatMessages.Children.Add(panel);
        ChatScroll.ScrollToEnd();
    }
}