using System.IO;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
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
    private bool _codexLiveMode;
    private TaskCompletionSource<Exception?>? _playbackCompletion;
    private readonly WindowsSystemMonitor _systemMonitor = new();
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _monitorCaptureInProgress;
    private readonly WindowsSpeechInputService _speechInput = new();
    private string _activeSpeechCulture = "ru-RU";
    private GeminiLiveVoiceBridge? _liveVoice;
    private bool _isRussian = true;
    // The user wants Capsule to respond to its name; listening is paused while it thinks or speaks.
    private bool _wakeListeningWanted;
    private bool _handlingWakeCommand;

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
        _speechInput.WakeCommandRecognized += SpeechInput_WakeCommandRecognized;

        _settings = CapsuleSettingsStore.Load();
        _isRussian = _settings.Language == "ru";
        _activeSpeechCulture = Environment.GetEnvironmentVariable("CAPSULE_SPEECH_CULTURE") ?? _settings.PrimarySpeechCulture;
        LanguageButton.Content = _activeSpeechCulture.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU  /  EN" : "EN  /  RU";
        foreach (var entry in _settings.VoiceDictionary) _voiceDictionary.Set(entry.Key, entry.Value);
        var name = Environment.GetEnvironmentVariable("CAPSULE_AI_PROVIDER") ?? _settings.ProviderName;
        var useCodex = name.Equals("Codex", StringComparison.OrdinalIgnoreCase);
        var useGemini = IsGeminiCliProvider(name);
        var url = useCodex || useGemini ? "http://127.0.0.1" : Environment.GetEnvironmentVariable("CAPSULE_AI_BASE_URL") ?? _settings.BaseUrl;
        var model = useCodex ? "Codex App Server" : Environment.GetEnvironmentVariable("CAPSULE_AI_MODEL") ?? _settings.Model;
        var key = Environment.GetEnvironmentVariable("CAPSULE_AI_API_KEY") ?? "";
        _settings = _settings with { ProviderName = name, BaseUrl = url, Model = model };
        _provider = CreateProvider(name, url, model, key);
        ProviderHint.Text = useCodex ? "Provider: OpenAI Codex  •  ChatGPT sign-in" : $"Provider: {name}  •  {model}";
        StatusText.Text = useCodex ? "CODEX / SIGN-IN REQUIRED" : useGemini ? "GEMINI CLI / READY" : "READY  /  LOCAL PROVIDER";
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
        NeuralCore.SetState(AssistantState.Standby);
        SpeakButton.IsEnabled = HasFishAudioConfiguration();
        ApplyLocalization();
        AddMessage("CAPSULE", _isRussian
            ? $"Система запущена. Интеллект: {name}. Модель: {model}."
            : $"Core initialized. Provider: {name}. Model: {model}.", false);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyResponsiveLayout();
        try { await _speechInput.InitializeAsync(_activeSpeechCulture); }
        catch (UnauthorizedAccessException ex) { AddMessage("MICROPHONE ERROR", ex.Message, false, true); }
        catch (Exception ex) { AddMessage("SPEECH INITIALIZATION", ex.Message, false, true); }
        try
        {
            var saved = await _store.LoadAsync();
            _history.Clear();
            _history.AddRange(saved.TakeLast(40));
            foreach (var item in _history.Where(x => x.Role is "user" or "assistant" && !string.IsNullOrWhiteSpace(x.Content)))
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

        // Resume listening for the assistant's name if the user left it on last time.
        _wakeListeningWanted = _settings.WakeWordEnabled;
        await StartWakeListeningAsync();
    }

    private async void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_speechInput.IsListening)
        {
            await _speechInput.StopAsync();
            UpdateVoiceButtons();
        }
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is null)
        {
            await StartWakeListeningAsync();
            return;
        }

        _settings = dialog.Result;
        _isRussian = _settings.Language == "ru";
        ApplyLocalization();
        _activeSpeechCulture = _settings.PrimarySpeechCulture;
        LanguageButton.Content = _activeSpeechCulture.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU  /  EN" : "EN  /  RU";
        _voiceDictionary.Clear();
        foreach (var entry in _settings.VoiceDictionary) _voiceDictionary.Set(entry.Key, entry.Value);
        CapsuleSettingsStore.Save(_settings);
        var key = Environment.GetEnvironmentVariable("CAPSULE_AI_API_KEY") ?? "";
        var previousProvider = _provider;
        _provider = CreateProvider(_settings.ProviderName, _settings.BaseUrl, _settings.Model, key);
        if (!ReferenceEquals(previousProvider, _provider))
        {
            if (previousProvider is CodexAppServerProvider oldCodex) _ = oldCodex.DisposeAsync();
            else (previousProvider as IDisposable)?.Dispose();
        }
        ProviderHint.Text = _settings.ProviderName.Equals("Codex", StringComparison.OrdinalIgnoreCase)
            ? "Provider: OpenAI Codex  •  ChatGPT sign-in"
            : $"Provider: {_settings.ProviderName}  •  {_settings.Model}";
        StatusText.Text = "SETTINGS SAVED";
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
        SpeakButton.IsEnabled = HasFishAudioConfiguration();
        ApplyLocalization();
        AddMessage("SYSTEM", _isRussian ? $"Настройки обновлены: {_settings.ProviderName} / {_settings.Model}." : $"Provider settings updated: {_settings.ProviderName} / {_settings.Model}.", false);
        _wakeListeningWanted = _settings.WakeWordEnabled;
        UpdateWakeButton();
        await StartWakeListeningAsync();
    }


    private async void ConnectCodexButton_Click(object sender, RoutedEventArgs e)
    {
        ConnectCodexButton.IsEnabled = false;
        IChatProvider previous = _provider;
        var codex = previous as CodexAppServerProvider ?? new CodexAppServerProvider();
        // Re-subscribing on every click used to stack duplicate handlers on the same provider.
        codex.StatusChanged -= CodexStatusChanged;
        codex.StatusChanged += CodexStatusChanged;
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
            ApplyLocalization();
            StatusText.Text = "CODEX CONNECTED";
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
            AddMessage("SYSTEM", _isRussian ? "Codex подключён и выбран основным интеллектом Capsule. Вход выполнен через ChatGPT; API-ключ не использовался." : "Codex is now the primary Capsule brain. ChatGPT browser sign-in completed; no API key was used.", false);
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(previous, codex)) await codex.DisposeAsync();
            StatusText.Text = "CODEX SIGN-IN FAILED";
            AddMessage("CODEX ERROR", ex.Message, false, true);
        }
        finally { ConnectCodexButton.IsEnabled = true; }
    }

    private void CodexStatusChanged(string status) =>
        Dispatcher.InvokeAsync(() => StatusText.Text = status);

    private async void SendButton_Click(object sender, RoutedEventArgs e)
    {
        await SendAsync();
        await StartWakeListeningAsync();
    }

    private async void MessageInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
        e.Handled = true;
        await SendAsync();
        await StartWakeListeningAsync();
    }

    /// <summary>Sends the input box text. Returns true when the provider produced a new final answer.</summary>
    private async Task<bool> SendAsync()
    {
        var prompt = MessageInput.Text.Trim();
        if (prompt.Length == 0 || !SendButton.IsEnabled) return false;
        if (_liveVoice?.IsRunning == true)
        {
            AddMessage("SYSTEM", "Stop LIVE before sending a separate text request.", false, true);
            return false;
        }
        if (_speechInput.IsListening)
        {
            await _speechInput.StopAsync();
            UpdateVoiceButtons();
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
                response = await _provider.CompleteAsync(new ChatRequest(BuildContextWindow(_history, 40),
                    "You are Capsule, a poised digital butler with calm, concise, quietly confident warmth and restrained dry wit, inspired by a polished cinematic AI assistant. Never copy famous character lines. Reply in the user's language, adapt naturally between Russian and English, address the user respectfully, anticipate useful next steps without being overbearing, and use local tools when asked. Never claim an action ran unless its result is returned.",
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
            return true;
        }
        catch (Exception ex)
        {
            AddMessage("SYSTEM ERROR", ex.Message, false, true);
            SetBusy(false, AssistantState.Error, "PROVIDER ERROR");
            return false;
        }
    }



    /// <summary>
    /// Takes the last <paramref name="maxMessages"/> messages without starting in the middle of a tool exchange:
    /// OpenAI-compatible APIs reject a "tool" message whose assistant tool_calls message was cut off.
    /// </summary>
    internal static ChatMessage[] BuildContextWindow(IReadOnlyList<ChatMessage> history, int maxMessages)
    {
        var start = Math.Max(0, history.Count - maxMessages);
        while (start < history.Count && history[start].Role == "tool") start++;
        return history.Skip(start).ToArray();
    }

    private static bool IsGeminiCliProvider(string name) =>
        name.Equals("Gemini CLI", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Gemini", StringComparison.OrdinalIgnoreCase);

    private static IChatProvider CreateProvider(string name, string url, string model, string apiKey)
    {
        if (name.Equals("Codex", StringComparison.OrdinalIgnoreCase))
            return new CodexAppServerProvider();

        if (IsGeminiCliProvider(name))
            return new GeminiCliProvider(new GeminiCliOptions
            {
                FlashModelId = model.Contains("pro", StringComparison.OrdinalIgnoreCase) ? "gemini-2.5-flash" :
                    string.IsNullOrWhiteSpace(model) ? "gemini-2.5-flash" : model.Trim(),
                ProModelId = model.Contains("pro", StringComparison.OrdinalIgnoreCase) ? model.Trim() : "gemini-2.5-pro",
                DefaultTier = model.Contains("pro", StringComparison.OrdinalIgnoreCase) ? GeminiCliModelTier.Pro : GeminiCliModelTier.Flash,
                SystemInstruction = "You are Capsule, a poised digital butler. Reply in the user's language, be concise and helpful, and never claim an action was completed unless it actually was."
            });

        return new OpenAiCompatibleProvider(name, url, model, apiKey);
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
        if (_codexLiveMode)
        {
            _codexLiveMode = false;
            if (_speechInput.IsListening) await _speechInput.StopAsync();
            UpdateVoiceButtons();
            StatusText.Text = _isRussian ? "ГОТОВ" : "READY";
            NeuralCore.SetState(AssistantState.Standby);
            await StartWakeListeningAsync();
            return;
        }
        if (_provider is not CodexAppServerProvider)
        {
            AddMessage("CODEX LIVE", _isRussian ? "Выберите Codex в настройках, чтобы использовать голосовой режим." : "Select Codex in Settings to use voice mode.", false, true);
            return;
        }
        if (!HasFishAudioConfiguration())
        {
            AddMessage("VOICE", _isRussian
                ? "Для голосового режима Codex настройте ключ Fish Audio и Voice ID в настройках."
                : "Configure the Fish Audio key and Voice ID in Settings to use Codex voice mode.", false, true);
            return;
        }
        try
        {
            if (_speechInput.IsListening) await _speechInput.StopAsync();
            var culture = GetAvailableSpeechCulture();
            await _speechInput.StartAsync(culture);
            _codexLiveMode = true;
            UpdateVoiceButtons();
            NeuralCore.SetState(AssistantState.Listening);
            StatusText.Text = _isRussian ? "CODEX · СЛУШАЮ" : "CODEX · LISTENING";
        }
        catch (Exception ex)
        {
            AddMessage("CODEX LIVE ERROR", ex.Message, false, true);
            _codexLiveMode = false;
            UpdateVoiceButtons();
        }
    }

    private async void WakeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_liveVoice?.IsRunning == true || _codexLiveMode)
        {
            AddMessage("WAKE WORD", _isRussian ? "Сначала остановите голосовой режим LIVE." : "Stop LIVE before enabling local wake-word listening.", false, true);
            return;
        }

        try
        {
            if (_wakeListeningWanted)
            {
                SetWakeListeningWanted(false);
                if (_speechInput.IsListening && _speechInput.IsWakeWordMode) await _speechInput.StopAsync();
                UpdateVoiceButtons();
                NeuralCore.SetState(AssistantState.Standby);
                StatusText.Text = _isRussian ? "ОТКЛИК НА ИМЯ ВЫКЛЮЧЕН" : "WAKE WORD OFF";
                return;
            }

            // Pressing WAKE is the user's explicit opt-in to local listening; it stays on until pressed again.
            SetWakeListeningWanted(true);
            if (_speechInput.IsListening)
            {
                await _speechInput.StopAsync();
                UpdateVoiceButtons();
            }
            await StartWakeListeningAsync();
        }
        catch (Exception ex)
        {
            AddMessage("WAKE WORD ERROR", ex.Message, false, true);
            StatusText.Text = "WAKE WORD ERROR";
        }
    }

    private void SetWakeListeningWanted(bool wanted)
    {
        _wakeListeningWanted = wanted;
        if (_settings.WakeWordEnabled == wanted) return;
        _settings = _settings with { WakeWordEnabled = wanted };
        CapsuleSettingsStore.Save(_settings);
    }

    /// <summary>Starts (or resumes) listening for the assistant's name when the user has it switched on.</summary>
    private async Task StartWakeListeningAsync()
    {
        if (!_wakeListeningWanted || _handlingWakeCommand || _codexLiveMode || _liveVoice?.IsRunning == true ||
            _speechInput.IsListening || _isSpeaking || !SendButton.IsEnabled)
        {
            UpdateWakeButton();
            return;
        }
        try
        {
            await _speechInput.StartWakeWordAsync(GetAvailableSpeechCulture(), _settings.WakeWordName);
            NeuralCore.SetState(AssistantState.Listening);
            StatusText.Text = _isRussian ? $"ЖДУ ИМЯ · {_settings.WakeWordName}" : $"WAITING FOR · {_settings.WakeWordName}";
        }
        catch (Exception ex)
        {
            _wakeListeningWanted = false;
            AddMessage("WAKE WORD ERROR", ex.Message, false, true);
            StatusText.Text = "WAKE WORD ERROR";
        }
        UpdateWakeButton();
    }

    private void UpdateWakeButton() => UpdateVoiceButtons();

    private async void LanguageButton_Click(object sender, RoutedEventArgs e)
    {
        var primary = _settings.PrimarySpeechCulture;
        var secondary = _settings.SecondarySpeechCulture;
        var next = _activeSpeechCulture.Equals(primary, StringComparison.OrdinalIgnoreCase) ? secondary : primary;
        if (!_speechInput.AvailableCultures.Contains(next, StringComparer.OrdinalIgnoreCase))
        {
            AddMessage("SPEECH LANGUAGE", $"Vosk model '{next}' is not configured. Available: {string.Join(", ", _speechInput.AvailableCultures)}", false, true);
            return;
        }
        if (_speechInput.IsListening)
        {
            await _speechInput.StopAsync();
            UpdateVoiceButtons();
        }
        _activeSpeechCulture = next;
        LanguageButton.Content = next.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU  /  EN" : "EN  /  RU";
        StatusText.Text = $"SPEECH LANGUAGE · {next}";
        AddMessage("SPEECH LANGUAGE", $"Offline dictation language: {next}. Press MIC to start dictation or WAKE to listen for '{_settings.WakeWordName}'.", false);
        await StartWakeListeningAsync();
    }

    private void SpeechInput_WakeWordDetected()
    {
        Dispatcher.InvokeAsync(() =>
        {
            // Audible acknowledgement so the user knows Capsule heard its name.
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            UpdateVoiceButtons();
            NeuralCore.SetState(AssistantState.Listening);
            StatusText.Text = _isRussian ? "СЛУШАЮ КОМАНДУ" : "LISTENING FOR COMMAND";
            AddMessage("CAPSULE", _isRussian
                ? "Слушаю."
                : "Listening.", false);
        });
    }

    private void SpeechInput_WakeCommandRecognized(string text) =>
        Dispatcher.InvokeAsync(() => HandleWakeCommandAsync(text));

    /// <summary>Sends a command spoken after the name, answers it aloud when Fish Audio is set up, then listens again.</summary>
    private async Task HandleWakeCommandAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !_wakeListeningWanted || _handlingWakeCommand) return;
        if (!SendButton.IsEnabled)
        {
            AddMessage("CAPSULE", _isRussian ? "Секунду, я ещё отвечаю на предыдущий запрос." : "One moment, I am still answering the previous request.", false, true);
            return;
        }

        _handlingWakeCommand = true;
        try
        {
            var draft = MessageInput.Text;
            var previousResponse = _lastAssistantResponse;
            MessageInput.Text = _voiceDictionary.Normalize(text);
            await SendAsync();
            if (!string.IsNullOrWhiteSpace(draft) && string.IsNullOrWhiteSpace(MessageInput.Text))
                MessageInput.Text = draft;

            var response = _lastAssistantResponse;
            if (HasFishAudioConfiguration() && !string.IsNullOrWhiteSpace(response) &&
                !string.Equals(previousResponse, response, StringComparison.Ordinal))
            {
                try { await PlayFishAudioAsync(response, waitForPlayback: true); }
                catch (Exception ex) { AddMessage("VOICE ERROR", ex.Message, false, true); }
            }
        }
        finally
        {
            _handlingWakeCommand = false;
        }
        await StartWakeListeningAsync();
    }

    private async void MicButton_Click(object sender, RoutedEventArgs e)
    {
        if (_liveVoice?.IsRunning == true)
        {
            AddMessage("MICROPHONE", "Stop LIVE before switching to offline dictation.", false, true);
            return;
        }
        try
        {
            if (_speechInput.IsListening && !_speechInput.IsWakeWordMode)
            {
                await _speechInput.StopAsync();
                UpdateVoiceButtons();
                NeuralCore.SetState(AssistantState.Standby);
                await StartWakeListeningAsync();
                return;
            }
            if (_speechInput.IsListening)
            {
                await _speechInput.StopAsync();
                UpdateVoiceButtons();
            }
            await _speechInput.StartAsync(GetAvailableSpeechCulture());
            UpdateVoiceButtons();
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
            if (_codexLiveMode)
            {
                AddMessage("YOU · LIVE", text, true);
                MessageInput.Text = text;
                _ = ProcessCodexLiveTurnAsync();
                return;
            }
            var normalized = _voiceDictionary.Normalize(text);
            var existing = MessageInput.Text.TrimEnd();
            MessageInput.Text = string.IsNullOrWhiteSpace(existing) ? normalized : existing + " " + normalized;
            MessageInput.CaretIndex = MessageInput.Text.Length;
            MessageInput.ScrollToEnd();
        });
    }

    private string GetAvailableSpeechCulture()
    {
        var available = _speechInput.AvailableCultures;
        if (available.Count == 0) throw new InvalidOperationException(_isRussian
            ? "Не настроена локальная модель Vosk для распознавания речи."
            : "No local Vosk speech model is configured.");
        if (!available.Contains(_activeSpeechCulture, StringComparer.OrdinalIgnoreCase))
        {
            _activeSpeechCulture = available.FirstOrDefault(c => c.Equals("ru-RU", StringComparison.OrdinalIgnoreCase))
                ?? available.FirstOrDefault(c => c.Equals("en-US", StringComparison.OrdinalIgnoreCase)) ?? available[0];
            LanguageButton.Content = _activeSpeechCulture.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU  /  EN" : "EN  /  RU";
            AddMessage("SPEECH", _isRussian
                ? $"Выбрана локальная модель Vosk: {_activeSpeechCulture}."
                : $"Using the local Vosk model for {_activeSpeechCulture}.", false);
        }
        return _activeSpeechCulture;
    }

    private async Task ProcessCodexLiveTurnAsync()
    {
        try
        {
            var answered = await SendAsync();
            if (!_codexLiveMode) return;
            // Speak only a new answer, but return to listening in every case: after a provider error the
            // microphone used to stay off while the button still showed STOP LIVE.
            if (answered && !string.IsNullOrWhiteSpace(_lastAssistantResponse))
            {
                try { await PlayFishAudioAsync(_lastAssistantResponse, waitForPlayback: true); }
                catch (Exception ex)
                {
                    // A speech failure must not end the conversation: show it and keep listening.
                    StopPlayback();
                    AddMessage("VOICE ERROR", ex.Message, false, true);
                }
            }
            if (!_codexLiveMode) return;
            if (!_speechInput.IsListening)
                await _speechInput.StartAsync(GetAvailableSpeechCulture());
            NeuralCore.SetState(AssistantState.Listening);
            UpdateVoiceButtons();
        }
        catch (Exception ex)
        {
            AddMessage("CODEX LIVE ERROR", ex.Message, false, true);
            _codexLiveMode = false;
            if (_speechInput.IsListening) await _speechInput.StopAsync();
            UpdateVoiceButtons();
        }
    }

    private void SpeechInput_StatusChanged(string status)
    {
        Dispatcher.InvokeAsync(() =>
        {
            var noSignal = status.StartsWith("NO MICROPHONE SIGNAL", StringComparison.OrdinalIgnoreCase);
            var audioError = status.StartsWith("AUDIO CAPTURE ERROR", StringComparison.OrdinalIgnoreCase);
            var speechError = status.StartsWith("VOSK ERROR", StringComparison.OrdinalIgnoreCase) ||
                              status.StartsWith("SPEECH ERROR", StringComparison.OrdinalIgnoreCase);
            var wakeHeard = status.StartsWith("WAKE HEARD · ", StringComparison.OrdinalIgnoreCase);
            var heardText = wakeHeard ? status["WAKE HEARD · ".Length..] : "";
            StatusText.Text = wakeHeard
                ? (_isRussian ? $"СЛЫШУ: {heardText}" : $"HEARD: {heardText}")
                : noSignal
                    ? (_isRussian ? "НЕТ СИГНАЛА МИКРОФОНА · ПРОВЕРЬТЕ УСТРОЙСТВО ВВОДА" : "NO MICROPHONE SIGNAL · CHECK INPUT DEVICE")
                    : status.StartsWith("MICROPHONE SIGNAL DETECTED", StringComparison.OrdinalIgnoreCase)
                        ? (_isRussian ? "СИГНАЛ МИКРОФОНА ОБНАРУЖЕН" : status)
                        : audioError || speechError
                            ? $"ОШИБКА: {status[(status.IndexOf('·') + 1)..].Trim()}"
                            : status;
            if (status.StartsWith("WAITING FOR WAKE WORD", StringComparison.OrdinalIgnoreCase))
                StatusText.Text = _isRussian ? $"ЖДУ ИМЯ · {_settings.WakeWordName}" : $"WAITING FOR · {_settings.WakeWordName}";
            else if (status.StartsWith("WAKE WORD ACTIVE", StringComparison.OrdinalIgnoreCase) && _isRussian)
                StatusText.Text = $"ЖДУ ИМЯ · {_settings.WakeWordName}";
            else if (status.StartsWith("WAKE WORD DETECTED", StringComparison.OrdinalIgnoreCase))
                StatusText.Text = _isRussian ? "СЛУШАЮ КОМАНДУ" : "LISTENING FOR COMMAND";
            if (audioError || speechError)
            {
                _wakeListeningWanted = false;
                _codexLiveMode = false;
                NeuralCore.SetState(AssistantState.Error);
                // After a capture or Vosk error the recognizer no longer delivers text, but the service can
                // still report itself as listening. Stop it so MIC / WAKE / LIVE can be started again.
                if (_speechInput.IsListening || audioError) _ = StopSpeechAfterErrorAsync();
            }
            UpdateVoiceButtons();
        });
    }

    private async Task StopSpeechAfterErrorAsync()
    {
        try { await _speechInput.StopAsync(); }
        catch { }
        UpdateVoiceButtons();
    }

    private async void SpeakButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isSpeaking)
        {
            StopPlayback();
            return;
        }

        var text = _lastAssistantResponse;
        if (string.IsNullOrWhiteSpace(text))
        {
            AddMessage("VOICE", _isRussian ? "Пока нет ответа для озвучивания." : "There is no assistant response to read yet.", false, true);
            return;
        }

        SpeakButton.IsEnabled = false;
        StatusText.Text = _isRussian ? "СИНТЕЗ РЕЧИ" : "GENERATING SPEECH";
        try
        {
            await PlayFishAudioAsync(text, waitForPlayback: false);
        }
        catch (Exception ex)
        {
            StopPlayback();
            SpeakButton.IsEnabled = true;
            UpdateVoiceButtons();
            StatusText.Text = _isRussian ? "ОШИБКА ОЗВУЧИВАНИЯ" : "VOICE ERROR";
            NeuralCore.SetState(AssistantState.Error);
            AddMessage("VOICE ERROR", ex.Message, false, true);
        }
    }

    private async Task PlayFishAudioAsync(string text, bool waitForPlayback)
    {
        var apiKey = Environment.GetEnvironmentVariable("FISH_AUDIO_API_KEY");
        var voiceId = Environment.GetEnvironmentVariable("FISH_AUDIO_VOICE_ID");
        if (string.IsNullOrWhiteSpace(apiKey)) apiKey = _settings.FishAudioApiKey;
        if (string.IsNullOrWhiteSpace(voiceId)) voiceId = _settings.FishAudioVoiceId;
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(voiceId))
            throw new InvalidOperationException(_isRussian
                ? "Укажите ключ и Voice ID Fish Audio в настройках."
                : "Configure the Fish Audio API key and Voice ID in Settings.");

        var fishModel = Environment.GetEnvironmentVariable("FISH_AUDIO_MODEL") ?? _settings.FishAudioModel;
        var fishLatency = Environment.GetEnvironmentVariable("FISH_AUDIO_LATENCY") ?? _settings.FishAudioLatency;
        var fishSpeed = double.TryParse(Environment.GetEnvironmentVariable("FISH_AUDIO_SPEED"),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSpeed) ? parsedSpeed : _settings.FishAudioSpeed;
        using var voice = new FishAudioProvider(apiKey, voiceId, fishModel, fishLatency, fishSpeed);
        var bytes = await voice.SynthesizeAsync(text);
        StopPlayback();
        var completion = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _playbackCompletion = completion;
        _audioReader = new Mp3FileReader(new MemoryStream(bytes));
        _audioOutput = new WaveOutEvent();
        _audioOutput.PlaybackStopped += AudioOutput_PlaybackStopped;
        var meter = new MeteringSampleProvider(
            _audioReader.ToSampleProvider(),
            Math.Max(1, _audioReader.WaveFormat.SampleRate / 30));
        meter.StreamVolume += AudioMeter_StreamVolume;
        _audioOutput.Init(meter);
        _isSpeaking = true;
        UpdateVoiceButtons();
        SpeakButton.IsEnabled = true;
        StatusText.Text = _isRussian ? "ВОСПРОИЗВЕДЕНИЕ · FISH AUDIO" : "SPEAKING · FISH AUDIO";
        NeuralCore.SetState(AssistantState.Speaking);
        _audioOutput.Play();
        if (!waitForPlayback) return;
        var playbackError = await completion.Task;
        if (playbackError is not null) throw playbackError;
    }

    private void AudioMeter_StreamVolume(object? sender, StreamVolumeEventArgs e)
    {
        if (e.MaxSampleValues.Length == 0)
        {
            NeuralCore.SetAudioLevel(0f);
            return;
        }

        var energy = e.MaxSampleValues.Sum(value => value * value) / e.MaxSampleValues.Length;
        var level = Math.Clamp(MathF.Sqrt(energy) * 2.6f, 0f, 1f);
        NeuralCore.SetAudioLevel(level);
    }

    private void AudioOutput_PlaybackStopped(object? sender, StoppedEventArgs e)
    {
        NeuralCore.SetAudioLevel(0f);
        Interlocked.Exchange(ref _playbackCompletion, null)?.TrySetResult(e.Exception);
        Dispatcher.Invoke(() =>
        {
            _isSpeaking = false;
            UpdateVoiceButtons();
            SpeakButton.IsEnabled = true;
            StatusText.Text = _isRussian ? "ГОТОВ" : "READY";
            NeuralCore.SetState(AssistantState.Standby);
            if (e.Exception is not null)
                AddMessage("VOICE ERROR", e.Exception.Message, false, true);
            DisposeAudio();
        });
    }

    private void StopPlayback()
    {
        NeuralCore.SetAudioLevel(0f);
        Interlocked.Exchange(ref _playbackCompletion, null)?.TrySetResult(null);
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
        UpdateVoiceButtons();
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
        _speechInput.TextRecognized -= SpeechInput_TextRecognized;
        _speechInput.StatusChanged -= SpeechInput_StatusChanged;
        _speechInput.WakeWordDetected -= SpeechInput_WakeWordDetected;
        _speechInput.WakeCommandRecognized -= SpeechInput_WakeCommandRecognized;
        _speechInput.Dispose();
        (_provider as IDisposable)?.Dispose();
        if (_provider is CodexAppServerProvider codex) _ = codex.DisposeAsync();
        if (_liveVoice is not null) _ = _liveVoice.DisposeAsync();
        try { _audioOutput?.Stop(); } catch { }
        DisposeAudio();
    }

    private bool HasFishAudioConfiguration()
    {
        // Same rule as PlayFishAudioAsync: an empty environment variable falls back to the saved setting.
        var hasVoice = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FISH_AUDIO_VOICE_ID"))
            || !string.IsNullOrWhiteSpace(_settings.FishAudioVoiceId);
        var hasKey = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FISH_AUDIO_API_KEY"))
            || !string.IsNullOrWhiteSpace(_settings.FishAudioApiKeyProtected);
        return hasKey && hasVoice;
    }

    /// <summary>Sets the voice buttons from the current state, in the current interface language.</summary>
    private void UpdateVoiceButtons()
    {
        var dictating = _speechInput.IsListening && !_speechInput.IsWakeWordMode && !_codexLiveMode;
        MicButton.Content = dictating
            ? (_isRussian ? "СТОП МИКРОФОН  ■" : "STOP MIC  ■")
            : (_isRussian ? "МИКРОФОН  ●" : "MIC  ●");
        WakeButton.Content = !_wakeListeningWanted
            ? (_isRussian ? "ПО ИМЕНИ  ◉" : "WAKE  ◉")
            : _speechInput.IsWakeWordMode && _speechInput.IsAwaitingCommand
                ? (_isRussian ? "ГОВОРИТЕ  ●" : "SPEAK NOW  ●")
                : (_isRussian ? "СТОП ИМЯ  ■" : "STOP WAKE  ■");
        LiveButton.Content = _codexLiveMode
            ? (_isRussian ? "СТОП LIVE  ■" : "STOP LIVE  ■")
            : "LIVE  ◉";
        SpeakButton.Content = _isSpeaking
            ? (_isRussian ? "СТОП  ■" : "STOP  ■")
            : (_isRussian ? "ГОЛОС  ▶" : "VOICE  ▶");
    }

    private void UiLanguageButton_Click(object sender, RoutedEventArgs e)
    {
        _isRussian = !_isRussian;
        _settings = _settings with { Language = _isRussian ? "ru" : "en" };
        CapsuleSettingsStore.Save(_settings);
        ApplyLocalization();
    }

    private void ApplyLocalization()
    {
        UiLanguageButton.Content = _isRussian ? "EN" : "RU";
        SettingsButton.Content = _isRussian ? "НАСТРОЙКИ" : "SETTINGS";
        ConnectCodexButton.Content = _isRussian ? "ПОДКЛЮЧИТЬ CODEX" : "CONNECT CODEX";
        NeuralTitle.Text = _isRussian ? "НЕЙРОСЕТЬ" : "NEURAL CORE";
        NeuralSubtitle.Text = _isRussian ? "Визуализация в реальном времени" : "Live neural visualization";
        StandbyLabel.Text = _isRussian ? "ОЖИДАНИЕ" : "STANDBY";
        ConversationTitle.Text = _isRussian ? "ДИАЛОГ" : "CONVERSATION";
        ConversationSubtitle.Text = _isRussian ? "Локальный интерфейс ассистента" : "Local-first assistant interface";
        WelcomeText.Text = _isRussian
            ? "Capsule готов. Подключите Codex или настройте локального провайдера."
            : "Capsule is online. Connect Codex or configure a local provider to begin.";
        UpdateVoiceButtons();
        LanguageButton.ToolTip = _isRussian ? "Переключить язык офлайн-диктовки" : "Switch offline dictation language";
        SendButton.Content = _isRussian ? "ОТПРАВИТЬ  →" : "SEND  →";
        MessageInput.ToolTip = _isRussian ? "Enter — отправить, Shift+Enter — новая строка" : "Enter sends, Shift+Enter adds a line";
        ParticleCount.Text = _isRussian ? "520 ЧАСТИЦ" : "520 PARTICLES";
        FooterTagline.Text = _isRussian ? "ЛОКАЛЬНО  •  МОДУЛЬНО  •  ГИБКО" : "LOCAL-FIRST  •  MODULAR  •  PROVIDER-NEUTRAL";
        ConnectCodexButton.ToolTip = _isRussian ? "Войти в Codex через ChatGPT в браузере" : "Sign in to Codex with your ChatGPT account in the browser";
        LiveButton.ToolTip = _isRussian ? "Запустить или остановить голосовой режим Codex через Windows Speech" : "Start or stop Codex voice mode using Windows Speech";
        WakeButton.ToolTip = _isRussian
            ? $"Отклик на имя «{_settings.WakeWordName}»: скажите имя и команду, Capsule ответит. Нажмите ещё раз, чтобы выключить"
            : $"Respond to the name '{_settings.WakeWordName}': say the name and a command and Capsule answers. Press again to turn off";
        MicButton.ToolTip = _isRussian ? "Включить или выключить локальную диктовку через WASAPI и Vosk" : "Start or stop local WASAPI and Vosk dictation";
        SpeakButton.ToolTip = _isRussian ? "Синтезировать и воспроизвести ответ через Fish Audio" : "Synthesize and play the latest assistant response with Fish Audio";
        ProviderHint.Text = _provider is CodexAppServerProvider
            ? (_isRussian ? "Основной интеллект: Codex · вход через ChatGPT" : "Primary brain: Codex · ChatGPT sign-in")
            : $"{(_isRussian ? "Провайдер" : "Provider")}: {_settings.ProviderName} · {_settings.Model}";
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyResponsiveLayout();

    private void ApplyResponsiveLayout()
    {
        if (!IsLoaded) return;
        if (ActualWidth < 1000)
        {
            WorkspaceGrid.ColumnDefinitions.Clear();
            WorkspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            WorkspaceGrid.RowDefinitions.Clear();
            WorkspaceGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.82, GridUnitType.Star) });
            WorkspaceGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.18, GridUnitType.Star) });
            Grid.SetRow(NeuralPanel, 0); Grid.SetColumn(NeuralPanel, 0); NeuralPanel.Margin = new Thickness(0, 0, 0, 10);
            Grid.SetRow(ChatPanel, 1); Grid.SetColumn(ChatPanel, 0);
        }
        else
        {
            WorkspaceGrid.RowDefinitions.Clear();
            WorkspaceGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            WorkspaceGrid.ColumnDefinitions.Clear();
            WorkspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.1, GridUnitType.Star) });
            WorkspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            Grid.SetRow(NeuralPanel, 0); Grid.SetColumn(NeuralPanel, 0); NeuralPanel.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetRow(ChatPanel, 0); Grid.SetColumn(ChatPanel, 1);
        }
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
        StatusText.Text = _isRussian ? status switch
        {
            "THINKING" => "ДУМАЮ",
            "READY" => "ГОТОВ",
            "PROVIDER ERROR" => "ОШИБКА ПРОВАЙДЕРА",
            _ => status
        } : status;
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

