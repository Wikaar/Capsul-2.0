using System.IO;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NAudio.Wave;
using Capsule.AI;
using Capsule.Core;
using Capsule.Memory;
using Capsule.Infrastructure;
using Capsule.Voice;
using Capsule.Monitor;
using Capsule.Agents;
using System.Windows.Threading;

namespace Capsule.Desktop;

public partial class MainWindow : Window
{
    private static readonly IReadOnlyList<ChatToolDefinition> LocalAgentTools = new[]
    {
        new ChatToolDefinition("get_local_time", "Returns the current local date and time.", "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}"),
        new ChatToolDefinition("get_system_status", "Returns CPU, physical RAM and supported GPU utilization, temperature and VRAM telemetry on this computer.", "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}"),
        new ChatToolDefinition("get_app_info", "Returns Capsule version and runtime information.", "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}"),
        new ChatToolDefinition("open_application", "Opens a Windows application, file, or URL using the Windows shell.", "{\"type\":\"object\",\"properties\":{\"target\":{\"type\":\"string\"}},\"required\":[\"target\"],\"additionalProperties\":false}"),
        new ChatToolDefinition("close_application", "Requests graceful closure of matching visible Windows application windows.", "{\"type\":\"object\",\"properties\":{\"name\":{\"type\":\"string\"}},\"required\":[\"name\"],\"additionalProperties\":false}")
    };

    private readonly List<ChatMessage> _history = new();
    private readonly AgentToolRegistry _agentTools = new();
    private readonly WindowsApplicationControl _applicationControl = new();
    private readonly PersonalVoiceDictionary _voiceDictionary = new();
    private IChatProvider _provider;
    private CapsuleSettings _settings;
    private readonly ConversationStore _store = new(UserDataPaths.Conversations);
    private WaveOutEvent? _audioOutput;
    private Mp3FileReader? _audioReader;
    private string? _lastAssistantResponse;
    private bool _isSpeaking;
    private readonly WindowsSystemMonitor _systemMonitor = new();
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _monitorCaptureInProgress;
    private readonly WindowsSpeechInputService _speechInput = new();
    private string _activeSpeechCulture = "ru-RU";
    private GeminiLiveVoiceBridge? _liveVoice;

    public MainWindow()
    {
        InitializeComponent();
        RegisterAgentTools();
        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        _monitorTimer.Tick += MonitorTimer_Tick;
        _speechInput.TextRecognized += SpeechInput_TextRecognized;
        _speechInput.StatusChanged += SpeechInput_StatusChanged;
        _speechInput.WakeWordDetected += SpeechInput_WakeWordDetected;

        _settings = CapsuleSettingsStore.Load();
        _activeSpeechCulture = Environment.GetEnvironmentVariable("CAPSULE_SPEECH_CULTURE") ?? _settings.PrimarySpeechCulture;
        LanguageButton.Content = _activeSpeechCulture.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU  /  EN" : "EN  /  RU";
        foreach (var entry in _settings.VoiceDictionary) _voiceDictionary.Set(entry.Key, entry.Value);
        var name = Environment.GetEnvironmentVariable("CAPSULE_AI_PROVIDER") ?? _settings.ProviderName;
        var useCodex = name.Equals("Codex", StringComparison.OrdinalIgnoreCase);
        var url = useCodex ? "http://127.0.0.1" : Environment.GetEnvironmentVariable("CAPSULE_AI_BASE_URL") ?? _settings.BaseUrl;
        var model = useCodex ? "Codex App Server" : Environment.GetEnvironmentVariable("CAPSULE_AI_MODEL") ?? _settings.Model;
        var key = Environment.GetEnvironmentVariable("CAPSULE_AI_API_KEY") ?? "";
        _settings = _settings with { ProviderName = name, BaseUrl = url, Model = model };
        _provider = useCodex ? new CodexAppServerProvider() : new OpenAiCompatibleProvider(name, url, model, key);
        ProviderHint.Text = useCodex ? "Provider: OpenAI Codex  •  ChatGPT sign-in" : $"Provider: {name}  •  {model}";
        StatusText.Text = useCodex ? "CODEX / SIGN-IN REQUIRED" : "READY  /  LOCAL PROVIDER";
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
        NeuralCore.SetState(AssistantState.Standby);
        SpeakButton.IsEnabled = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FISH_AUDIO_API_KEY"))
            && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FISH_AUDIO_VOICE_ID"));
        AddMessage("CAPSULE", $"Core initialized. Provider: {name}. Endpoint: {url}. Model: {model}.", false);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var saved = await _store.LoadAsync();
            _history.Clear();
            _history.AddRange(saved.TakeLast(40));
            foreach (var item in _history)
                AddMessage(item.Role == "user" ? "YOU" : "CAPSULE", item.Content, item.Role == "user");
            _lastAssistantResponse = _history.LastOrDefault(x => x.Role == "assistant")?.Content;
        }
        catch (Exception ex)
        {
            AddMessage("MEMORY", $"Could not load conversation history: {ex.Message}", false, true);
        }
        if (_provider is CodexAppServerProvider codex)
        {
            try
            {
                var account = await codex.GetAccountStatusAsync();
                StatusText.Text = account.Connected ? "CODEX CONNECTED" : "CODEX SIGN-IN REQUIRED";
                AddMessage("CODEX", account.Connected ? $"Connected to ChatGPT account: {account.Account}" : "Press CONNECT CODEX to sign in through your browser.", false);
            }
            catch (Exception ex)
            {
                StatusText.Text = "CODEX NOT AVAILABLE";
                AddMessage("CODEX", ex.Message, false, true);
            }
        }
        await RefreshSystemStatsAsync();
        _monitorTimer.Start();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_speechInput.IsListening)
        {
            _speechInput.Stop();
            MicButton.Content = "MIC  ●";
            WakeButton.Content = "WAKE  ◉";
        }
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _settings = dialog.Result;
        _activeSpeechCulture = _settings.PrimarySpeechCulture;
        LanguageButton.Content = _activeSpeechCulture.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU  /  EN" : "EN  /  RU";
        _voiceDictionary.Clear();
        foreach (var entry in _settings.VoiceDictionary) _voiceDictionary.Set(entry.Key, entry.Value);
        CapsuleSettingsStore.Save(_settings);
        var key = Environment.GetEnvironmentVariable("CAPSULE_AI_API_KEY") ?? "";
        if (_settings.ProviderName.Equals("Codex", StringComparison.OrdinalIgnoreCase))
        {
            if (_provider is not CodexAppServerProvider)
            {
                (_provider as IDisposable)?.Dispose();
                _provider = new CodexAppServerProvider();
            }
            ProviderHint.Text = "Provider: OpenAI Codex  •  ChatGPT sign-in";
        }
        else
        {
            (_provider as IDisposable)?.Dispose();
            if (_provider is CodexAppServerProvider oldCodex) _ = oldCodex.DisposeAsync();
            _provider = new OpenAiCompatibleProvider(_settings.ProviderName, _settings.BaseUrl, _settings.Model, key);
            ProviderHint.Text = $"Provider: {_settings.ProviderName}  •  {_settings.Model}";
        }
        StatusText.Text = "SETTINGS SAVED";
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
        AddMessage("SYSTEM", $"Provider settings updated: {_settings.ProviderName} / {_settings.Model}.", false);
    }


    private async void ConnectCodexButton_Click(object sender, RoutedEventArgs e)
    {
        ConnectCodexButton.IsEnabled = false;
        IChatProvider previous = _provider;
        var codex = previous as CodexAppServerProvider ?? new CodexAppServerProvider();
        codex.StatusChanged += status => Dispatcher.InvokeAsync(() => StatusText.Text = status);
        try
        {
            await codex.LoginAsync();
            _provider = codex;
            if (!ReferenceEquals(previous, codex))
            {
                (previous as IDisposable)?.Dispose();
                if (previous is CodexAppServerProvider previousCodex) await previousCodex.DisposeAsync();
            }
            _settings = _settings with
            {
                ProviderName = "Codex",
                BaseUrl = "http://127.0.0.1",
                Model = "Codex App Server"
            };
            CapsuleSettingsStore.Save(_settings);
            ProviderHint.Text = "Provider: OpenAI Codex  •  ChatGPT sign-in";
            StatusText.Text = "CODEX CONNECTED";
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
            AddMessage("SYSTEM", "Codex is now the primary Capsule brain. ChatGPT browser sign-in completed; no API key was used.", false);
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(previous, codex)) await codex.DisposeAsync();
            StatusText.Text = "CODEX SIGN-IN FAILED";
            AddMessage("CODEX ERROR", ex.Message, false, true);
        }
        finally { ConnectCodexButton.IsEnabled = true; }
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
        var prompt = MessageInput.Text.Trim();
        if (prompt.Length == 0 || !SendButton.IsEnabled) return;
        if (_liveVoice?.IsRunning == true)
        {
            AddMessage("SYSTEM", "Stop Gemini Live before sending a separate text request.", false, true);
            return;
        }
        if (_speechInput.IsListening)
        {
            _speechInput.Stop();
            MicButton.Content = "MIC  ●";
        }

        MessageInput.Clear();
        AddMessage("YOU", prompt, true);
        _history.Add(new ChatMessage("user", prompt, DateTimeOffset.UtcNow));
        SetBusy(true, AssistantState.Thinking, "THINKING");

        try
        {
            await _store.SaveAsync(_history.TakeLast(40).ToArray());
            ChatResponse? response = null;
            for (var round = 0; round < 4; round++)
            {
                response = await _provider.CompleteAsync(new ChatRequest(_history.TakeLast(40).ToArray(),
                    "You are Capsule, a bilingual Russian/English desktop assistant. Reply in the user's language, understand mixed-language names, and use local tools to open or gracefully close applications when asked. Never claim an action ran unless its result is returned.",
                    _settings.EnableAgentTools ? LocalAgentTools : null));

                if (response.ToolCalls is not { Count: > 0 })
                    break;

                _history.Add(new ChatMessage("assistant", response.Text, DateTimeOffset.UtcNow, ToolCalls: response.ToolCalls));
                if (!string.IsNullOrWhiteSpace(response.Text))
                    AddMessage("CAPSULE", response.Text, false);

                foreach (var call in response.ToolCalls)
                {
                    var result = await ExecuteApprovedLocalToolAsync(call);
                    _history.Add(new ChatMessage("tool", JsonSerializer.Serialize(result), DateTimeOffset.UtcNow,
                        Name: call.Name, ToolCallId: call.Id));
                }
                await _store.SaveAsync(_history.TakeLast(40).ToArray());
            }

            if (response is null || response.ToolCalls is { Count: > 0 } || string.IsNullOrWhiteSpace(response.Text))
                throw new InvalidDataException("The AI provider did not return a final text response after tool execution.");

            _lastAssistantResponse = response.Text;
            _history.Add(new ChatMessage("assistant", response.Text, DateTimeOffset.UtcNow));
            await _store.SaveAsync(_history.TakeLast(40).ToArray());
            AddMessage("CAPSULE", response.Text, false);
            SetBusy(false, AssistantState.Standby, "READY");
        }
        catch (Exception ex)
        {
            AddMessage("SYSTEM ERROR", ex.Message, false, true);
            SetBusy(false, AssistantState.Error, "PROVIDER ERROR");
        }
    }



    private void RegisterAgentTools()
    {
        _agentTools.Register(new AgentTool("get_local_time", "Returns the current local date and time.", AgentLocalTimeAsync));
        _agentTools.Register(new AgentTool("get_system_status", "Returns CPU, RAM and supported GPU telemetry.", AgentSystemStatusAsync));
        _agentTools.Register(new AgentTool("get_app_info", "Returns Capsule version and runtime information.", AgentAppInfoAsync));
        _agentTools.Register(new AgentTool("open_application", "Open a Windows app, file, or URL through the Windows shell.", AgentOpenApplicationAsync));
        _agentTools.Register(new AgentTool("close_application", "Gracefully request closure of visible app windows by process/window name.", AgentCloseApplicationAsync));
    }

    private Task<string> AgentLocalTimeAsync(string arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(JsonSerializer.Serialize(new
        {
            localTime = DateTimeOffset.Now.ToString("O"),
            timeZone = TimeZoneInfo.Local.Id
        }));
    }

    private async Task<string> AgentSystemStatusAsync(string arguments, CancellationToken cancellationToken)
    {
        var snapshot = await _systemMonitor.CaptureAsync(cancellationToken);
        return JsonSerializer.Serialize(new
        {
            cpuPercent = snapshot.CpuPercent,
            memoryUsedBytes = snapshot.MemoryUsedBytes,
            memoryTotalBytes = snapshot.MemoryTotalBytes,
            gpuPercent = snapshot.GpuPercent,
            gpuTemperatureCelsius = snapshot.GpuTemperatureCelsius,
            gpuMemoryUsedBytes = snapshot.GpuMemoryUsedBytes,
            gpuMemoryTotalBytes = snapshot.GpuMemoryTotalBytes,
            capturedAt = snapshot.CapturedAt
        });
    }

    private Task<string> AgentAppInfoAsync(string arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(JsonSerializer.Serialize(new
        {
            name = "Capsule",
            version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown",
            runtime = Environment.Version.ToString(),
            os = Environment.OSVersion.ToString()
        }));
    }

    private Task<string> AgentOpenApplicationAsync(string arguments, CancellationToken cancellationToken)
    {
        using var document = JsonDocument.Parse(arguments);
        var target = document.RootElement.GetProperty("target").GetString();
        return _applicationControl.OpenAsync(target ?? string.Empty, cancellationToken);
    }

    private Task<string> AgentCloseApplicationAsync(string arguments, CancellationToken cancellationToken)
    {
        using var document = JsonDocument.Parse(arguments);
        var name = document.RootElement.GetProperty("name").GetString();
        return _applicationControl.CloseAsync(name ?? string.Empty, cancellationToken);
    }

    private async Task<object> ExecuteApprovedLocalToolAsync(ChatToolCall call)
    {
        var allowed = _settings.EnableAgentTools && call.Name is "get_local_time" or "get_system_status" or "get_app_info" or "open_application" or "close_application";
        var requiresApproval = call.Name is not ("open_application" or "close_application");
        var approval = !allowed ? MessageBoxResult.No :
            !requiresApproval ? MessageBoxResult.Yes :
            MessageBox.Show(this,
                $"The assistant requests the local tool '{call.Name}'.\n\nArguments: {call.ArgumentsJson}\n\nAllow this action?",
                "Capsule — Tool permission", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (!allowed || approval != MessageBoxResult.Yes)
        {
            AddMessage("AGENT", $"Tool denied: {call.Name}", false, true);
            return new { status = "denied", reason = "The user did not approve this tool or it is not allow-listed." };
        }

        try
        {
            var json = await _agentTools.ExecuteAsync(call.Name, call.ArgumentsJson);
            using var document = JsonDocument.Parse(json);
            AddMessage("AGENT", $"Approved and executed: {call.Name}", false);
            return document.RootElement.Clone();
        }
        catch (Exception ex)
        {
            AddMessage("AGENT ERROR", ex.Message, false, true);
            return new { error = ex.Message };
        }
    }

    private async Task HandleLiveToolCallAsync(GeminiLiveVoiceBridge bridge, GeminiLiveToolCall call)
    {
        var allowed = _settings.EnableAgentTools && call.Name is "get_local_time" or "get_system_status" or "get_app_info" or "open_application" or "close_application";
        var requiresApproval = call.Name is not ("open_application" or "close_application");
        var approval = !allowed ? MessageBoxResult.No :
            !requiresApproval ? MessageBoxResult.Yes :
            MessageBox.Show(this,
                $"Gemini wants to run the local tool '{call.Name}'.\n\nArguments: {call.ArgumentsJson}\n\nAllow this action?",
                "Capsule — Tool permission", MessageBoxButton.YesNo, MessageBoxImage.Question);

        object result;
        if (!allowed || approval != MessageBoxResult.Yes)
        {
            result = new { status = "denied", reason = "The user did not approve this tool or it is not allow-listed." };
            AddMessage("AGENT", $"Tool denied: {call.Name}", false, true);
        }
        else
        {
            try
            {
                var json = await _agentTools.ExecuteAsync(call.Name, call.ArgumentsJson);
                using var document = JsonDocument.Parse(json);
                result = document.RootElement.Clone();
                AddMessage("AGENT", $"Approved and executed: {call.Name}", false);
            }
            catch (Exception ex)
            {
                result = new { error = ex.Message };
                AddMessage("AGENT ERROR", ex.Message, false, true);
            }
        }

        try { await bridge.SendToolResponseAsync(call, result); }
        catch (Exception ex) { AddMessage("AGENT ERROR", $"Could not return tool result: {ex.Message}", false, true); }
    }


    private async void LiveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_liveVoice is not null && !_liveVoice.IsRunning)
        {
            await _liveVoice.DisposeAsync();
            _liveVoice = null;
        }
        if (_liveVoice?.IsRunning == true)
        {
            LiveButton.IsEnabled = false;
            try { await _liveVoice.StopAsync(); }
            catch (Exception ex) { AddMessage("GEMINI LIVE ERROR", ex.Message, false, true); }
            finally
            {
                await _liveVoice.DisposeAsync();
                _liveVoice = null;
                LiveButton.Content = "LIVE  ◉";
                LiveButton.IsEnabled = true;
                NeuralCore.SetState(AssistantState.Standby);
            }
            return;
        }

        var apiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        var model = Environment.GetEnvironmentVariable("GEMINI_LIVE_MODEL") ?? "models/gemini-4-live";
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            AddMessage("GEMINI LIVE", "Set GEMINI_API_KEY in the environment and restart Capsule.", false, true);
            return;
        }

        if (_speechInput.IsListening)
        {
            _speechInput.Stop();
            MicButton.Content = "MIC  ●";
            WakeButton.Content = "WAKE  ◉";
        }

        LiveButton.IsEnabled = false;
        var bridge = new GeminiLiveVoiceBridge();
        _liveVoice = bridge;
        bridge.InputTranscriptReceived += text => Dispatcher.InvokeAsync(() =>
        {
            AddMessage("YOU · LIVE", text, true);
            _history.Add(new ChatMessage("user", text, DateTimeOffset.UtcNow));
            _ = _store.SaveAsync(_history.TakeLast(40).ToArray());
        });
        bridge.OutputTranscriptReceived += text => Dispatcher.InvokeAsync(() =>
        {
            AddMessage("CAPSULE · LIVE", text, false);
            _lastAssistantResponse = text;
            _history.Add(new ChatMessage("assistant", text, DateTimeOffset.UtcNow));
            _ = _store.SaveAsync(_history.TakeLast(40).ToArray());
        });
        bridge.StatusChanged += status => Dispatcher.InvokeAsync(() =>
        {
            StatusText.Text = status;
            LiveButton.Content = bridge.IsRunning ? "STOP LIVE  ■" : "LIVE  ◉";
            if (status.Contains("SPEAKING", StringComparison.OrdinalIgnoreCase))
                NeuralCore.SetState(AssistantState.Speaking);
            else if (status.Contains("LISTENING", StringComparison.OrdinalIgnoreCase))
                NeuralCore.SetState(AssistantState.Listening);
            if (!bridge.IsRunning && LiveButton.IsEnabled && status.Contains("CONNECTION CLOSED", StringComparison.OrdinalIgnoreCase))
            {
                if (ReferenceEquals(_liveVoice, bridge)) _liveVoice = null;
                _ = bridge.DisposeAsync();
                NeuralCore.SetState(AssistantState.Error);
            }
        });
        bridge.ErrorReceived += error => Dispatcher.InvokeAsync(() =>
            AddMessage("GEMINI LIVE ERROR", error, false, true));
        bridge.TurnCompleted += () => Dispatcher.InvokeAsync(() => NeuralCore.SetState(AssistantState.Standby));
        bridge.ToolCallReceived += call => Dispatcher.InvokeAsync(() => _ = HandleLiveToolCallAsync(bridge, call));
        try
        {
            var recentContext = string.Join("\n", _history.TakeLast(12)
                .Where(item => item.Role is "user" or "assistant")
                .Select(item => $"{item.Role}: {item.Content}"));
            var systemInstruction = "You are Capsule, a bilingual Russian/English desktop AI assistant. Understand mixed Russian-English utterances and preserve exact English names of apps, games, Discord servers and projects. Reply in the user's language. You may use approved local tools to inspect system status and open or gracefully close application windows. " +
                (string.IsNullOrWhiteSpace(recentContext) ? "" : "Recent conversation context:\n" + recentContext);
            await bridge.StartAsync(apiKey, model, systemInstruction, _settings.EnableAgentTools);
            LiveButton.Content = "STOP LIVE  ■";
            NeuralCore.SetState(AssistantState.Listening);
            StatusText.Text = "GEMINI LIVE · LISTENING";
        }
        catch (Exception ex)
        {
            AddMessage("GEMINI LIVE ERROR", ex.Message, false, true);
            await bridge.DisposeAsync();
            _liveVoice = null;
            LiveButton.Content = "LIVE  ◉";
        }
        finally { LiveButton.IsEnabled = true; }
    }

    private void WakeButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.WakeWordEnabled)
        {
            AddMessage("WAKE WORD", "Enable local wake-word listening in Settings first.", false, true);
            return;
        }
        if (_liveVoice?.IsRunning == true)
        {
            AddMessage("WAKE WORD", "Stop Gemini Live before enabling local wake-word listening.", false, true);
            return;
        }
        try
        {
            if (_speechInput.IsListening && _speechInput.IsWakeWordMode)
            {
                _speechInput.Stop();
                WakeButton.Content = "WAKE  ◉";
                MicButton.Content = "MIC  ●";
                NeuralCore.SetState(AssistantState.Standby);
                return;
            }
            if (_speechInput.IsListening)
            {
                _speechInput.Stop();
                MicButton.Content = "MIC  ●";
            }
            _speechInput.StartWakeWord(_activeSpeechCulture, _settings.WakeWordName);
            WakeButton.Content = "STOP WAKE  ■";
            MicButton.Content = "MIC  ●";
            NeuralCore.SetState(AssistantState.Listening);
        }
        catch (Exception ex)
        {
            AddMessage("WAKE WORD ERROR", ex.Message, false, true);
            StatusText.Text = "WAKE WORD ERROR";
        }
    }

    private void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        var primary = _settings.PrimarySpeechCulture;
        var secondary = _settings.SecondarySpeechCulture;
        var next = _activeSpeechCulture.Equals(primary, StringComparison.OrdinalIgnoreCase) ? secondary : primary;
        if (!_speechInput.AvailableCultures.Contains(next, StringComparer.OrdinalIgnoreCase))
        {
            AddMessage("SPEECH LANGUAGE", $"Windows recognizer '{next}' is not installed. Available: {string.Join(", ", _speechInput.AvailableCultures)}", false, true);
            return;
        }
        if (_speechInput.IsListening)
        {
            _speechInput.Stop();
            WakeButton.Content = "WAKE  ◉";
            MicButton.Content = "MIC  ●";
        }
        _activeSpeechCulture = next;
        LanguageButton.Content = next.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU  /  EN" : "EN  /  RU";
        StatusText.Text = $"SPEECH LANGUAGE · {next}";
        AddMessage("SPEECH LANGUAGE", $"Offline dictation language: {next}. Press MIC to start dictation or WAKE to listen for '{_settings.WakeWordName}'.", false);
    }

    private void SpeechInput_WakeWordDetected()
    {
        Dispatcher.InvokeAsync(() =>
        {
            WakeButton.Content = "WAKE ACTIVE  ●";
            NeuralCore.SetState(AssistantState.Listening);
            AddMessage("CAPSULE", $"Wake phrase '{_settings.WakeWordName}' detected. Speak your command.", false);
        });
    }

    private void MicButton_Click(object sender, RoutedEventArgs e)
    {
        if (_liveVoice?.IsRunning == true)
        {
            AddMessage("MICROPHONE", "Stop Gemini Live before switching to offline dictation.", false, true);
            return;
        }
        try
        {
            if (_speechInput.IsListening && !_speechInput.IsWakeWordMode)
            {
                _speechInput.Stop();
                MicButton.Content = "MIC  ●";
                WakeButton.Content = "WAKE  ◉";
                NeuralCore.SetState(AssistantState.Standby);
                return;
            }
            if (_speechInput.IsListening)
            {
                _speechInput.Stop();
                WakeButton.Content = "WAKE  ◉";
            }
            _speechInput.Start(_activeSpeechCulture);
            MicButton.Content = "STOP MIC  ■";
            WakeButton.Content = "WAKE  ◉";
            NeuralCore.SetState(AssistantState.Listening);
        }
        catch (Exception ex)
        {
            AddMessage("MICROPHONE ERROR", ex.Message, false, true);
            StatusText.Text = "MICROPHONE ERROR";
        }
    }

    private void SpeechInput_TextRecognized(string text)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var normalized = _voiceDictionary.Normalize(text);
            var existing = MessageInput.Text.TrimEnd();
            MessageInput.Text = string.IsNullOrWhiteSpace(existing) ? normalized : existing + " " + normalized;
            MessageInput.CaretIndex = MessageInput.Text.Length;
            MessageInput.ScrollToEnd();
        });
    }

    private void SpeechInput_StatusChanged(string status)
    {
        Dispatcher.InvokeAsync(() =>
        {
            StatusText.Text = status;
            if (_speechInput.IsWakeWordMode)
                WakeButton.Content = _speechInput.IsAwaitingCommand ? "SPEAK NOW  ●" : "STOP WAKE  ■";
            if (status.StartsWith("MICROPHONE OFF", StringComparison.OrdinalIgnoreCase) ||
                status.StartsWith("SPEECH ERROR", StringComparison.OrdinalIgnoreCase))
            {
                MicButton.Content = "MIC  ●";
                WakeButton.Content = "WAKE  ◉";
            }
        });
    }

    private async void SpeakButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isSpeaking)
        {
            StopPlayback();
            return;
        }

        var text = _lastAssistantResponse;
        var apiKey = Environment.GetEnvironmentVariable("FISH_AUDIO_API_KEY");
        var voiceId = Environment.GetEnvironmentVariable("FISH_AUDIO_VOICE_ID");
        if (string.IsNullOrWhiteSpace(text))
        {
            AddMessage("VOICE", "There is no assistant response to read yet.", false, true);
            return;
        }
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(voiceId))
        {
            AddMessage("VOICE", "Configure FISH_AUDIO_API_KEY and FISH_AUDIO_VOICE_ID in the environment, then restart Capsule.", false, true);
            return;
        }

        SpeakButton.IsEnabled = false;
        StatusText.Text = "GENERATING SPEECH";
        try
        {
            var fishModel = Environment.GetEnvironmentVariable("FISH_AUDIO_MODEL") ?? "s2.1-pro-free";
            var fishLatency = Environment.GetEnvironmentVariable("FISH_AUDIO_LATENCY") ?? "balanced";
            var fishSpeed = double.TryParse(Environment.GetEnvironmentVariable("FISH_AUDIO_SPEED"),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSpeed) ? parsedSpeed : 1.0;
            using var voice = new FishAudioProvider(apiKey, voiceId, fishModel, fishLatency, fishSpeed);
            var bytes = await voice.SynthesizeAsync(text);
            StopPlayback();
            _audioReader = new Mp3FileReader(new MemoryStream(bytes));
            _audioOutput = new WaveOutEvent();
            _audioOutput.PlaybackStopped += AudioOutput_PlaybackStopped;
            _audioOutput.Init(_audioReader);
            _isSpeaking = true;
            SpeakButton.Content = "STOP  ■";
            SpeakButton.IsEnabled = true;
            StatusText.Text = "SPEAKING";
            NeuralCore.SetState(AssistantState.Speaking);
            _audioOutput.Play();
        }
        catch (Exception ex)
        {
            StopPlayback();
            SpeakButton.IsEnabled = true;
            SpeakButton.Content = "VOICE  ▶";
            StatusText.Text = "VOICE ERROR";
            NeuralCore.SetState(AssistantState.Error);
            AddMessage("VOICE ERROR", ex.Message, false, true);
        }
    }

    private void AudioOutput_PlaybackStopped(object? sender, StoppedEventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            _isSpeaking = false;
            SpeakButton.Content = "VOICE  ▶";
            SpeakButton.IsEnabled = true;
            StatusText.Text = "READY";
            NeuralCore.SetState(AssistantState.Standby);
            if (e.Exception is not null)
                AddMessage("VOICE ERROR", e.Exception.Message, false, true);
            DisposeAudio();
        });
    }

    private void StopPlayback()
    {
        _isSpeaking = false;
        var output = _audioOutput;
        _audioOutput = null;
        if (output is not null)
        {
            output.PlaybackStopped -= AudioOutput_PlaybackStopped;
            try { output.Stop(); } catch { }
            output.Dispose();
        }
        _audioReader?.Dispose();
        _audioReader = null;
        SpeakButton.Content = "VOICE  ▶";
    }

    private void DisposeAudio()
    {
        _audioOutput?.Dispose();
        _audioOutput = null;
        _audioReader?.Dispose();
        _audioReader = null;
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _monitorTimer.Stop();
        _speechInput.Dispose();
        (_provider as IDisposable)?.Dispose();
        if (_provider is CodexAppServerProvider codex) _ = codex.DisposeAsync();
        if (_liveVoice is not null) _ = _liveVoice.DisposeAsync();
        try { _audioOutput?.Stop(); } catch { }
        DisposeAudio();
    }

    private async void MonitorTimer_Tick(object? sender, EventArgs e)
    {
        await RefreshSystemStatsAsync();
    }

    private async Task RefreshSystemStatsAsync()
    {
        if (_monitorCaptureInProgress) return;
        _monitorCaptureInProgress = true;
        try
        {
            var snapshot = await _systemMonitor.CaptureAsync();
            var cpu = snapshot.CpuPercent.HasValue ? $"{snapshot.CpuPercent.Value:0}%" : "--";
            var memory = snapshot.MemoryUsedBytes.HasValue && snapshot.MemoryTotalBytes is > 0
                ? $"{snapshot.MemoryUsedBytes.Value / 1024d / 1024d / 1024d:0.0}/{snapshot.MemoryTotalBytes.Value / 1024d / 1024d / 1024d:0.0} GB"
                : "--";
            var gpu = snapshot.GpuPercent.HasValue ? $"{snapshot.GpuPercent.Value:0}%" : "--";
            var vram = snapshot.GpuMemoryUsedBytes.HasValue && snapshot.GpuMemoryTotalBytes is > 0
                ? $"{snapshot.GpuMemoryUsedBytes.Value / 1024d / 1024d / 1024d:0.0}/{snapshot.GpuMemoryTotalBytes.Value / 1024d / 1024d / 1024d:0.0} GB"
                : "--";
            SystemStats.Text = $"CPU {cpu}  /  RAM {memory}  /  GPU {gpu}  /  VRAM {vram}";
            SystemStats.ToolTip = snapshot.GpuTemperatureCelsius.HasValue
                ? $"NVIDIA GPU temperature: {snapshot.GpuTemperatureCelsius.Value:0} °C"
                : "GPU temperature unavailable (nvidia-smi not detected).";
        }
        catch (Exception ex)
        {
            SystemStats.Text = "SYSTEM MONITOR UNAVAILABLE";
            SystemStats.ToolTip = ex.Message;
        }
        finally
        {
            _monitorCaptureInProgress = false;
        }
    }

    private void SetBusy(bool busy, AssistantState state, string status)
    {
        SendButton.IsEnabled = !busy;
        MessageInput.IsEnabled = !busy;
        MicButton.IsEnabled = !busy;
        LiveButton.IsEnabled = !busy;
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