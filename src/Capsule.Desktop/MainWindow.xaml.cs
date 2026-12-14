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
    private readonly ISystemMonitor _systemMonitor;
    private readonly CancellationTokenSource _windowLifetime = new();
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _monitorCaptureInProgress;
    private bool _closed;
    private readonly WindowsSpeechInputService _speechInput = new();
    private string _activeSpeechCulture = "ru-RU";
    private GeminiLiveVoiceBridge? _liveVoice;
    private bool _isRussian = true;

    private readonly IDesktopSettingsStore _settingsStore;

    private readonly Action<Exception> _logError;

    public MainWindow(ISystemMonitor monitor, IDesktopSettingsStore settingsStore, Action<Exception> logError)
    {
        _logError = logError;
        _settingsStore = settingsStore;
        _systemMonitor = monitor;
        InitializeComponent();
        RegisterAgentTools();
        Loaded += async (_, _) =>
        {
            ApplyResponsiveLayout();
            await RefreshSystemStatsAsync();
            if (IsLoaded && !_closed) _monitorTimer.Start();
        };
        Closed += MainWindow_Closed;
        _monitorTimer.Tick += MonitorTimer_Tick;
        _transition.Tick += TransitionTick;
        _speechInput.TextRecognized += SpeechInput_TextRecognized;
        _speechInput.StatusChanged += SpeechInput_StatusChanged;
        _speechInput.WakeWordDetected += SpeechInput_WakeWordDetected;

        _settings = _settingsStore.Load();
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
        StatusText.Text = useCodex ? (_isRussian ? "Вход в Codex" : "Codex sign-in") : (_isRussian ? "Готово" : "Ready");
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
        SetVisualState(AssistantState.Standby);
        SpeakButton.IsEnabled = HasFishAudioConfiguration();
        ApplyLocalization();
    }

    public async Task StartServicesAsync()
    {
        try { await _speechInput.InitializeAsync(_activeSpeechCulture, _windowLifetime.Token); }
        catch (OperationCanceledException) when (_closed) { return; }
        catch (UnauthorizedAccessException ex) { AddMessage("MICROPHONE ERROR", ex.Message, false, true); }
        catch (Exception ex) { _logError(ex); AddMessage("SPEECH INITIALIZATION", ex.Message, false, true); }
        try
        {
            if (_closed) return;
            var saved = await _store.LoadAsync();
            if (_closed) return;
            _history.Clear();
            _history.AddRange(saved.TakeLast(40));
            foreach (var item in _history)
                AddMessage(item.Role == "user" ? "YOU" : "CAPSULE", item.Content, item.Role == "user");
            _lastAssistantResponse = _history.LastOrDefault(x => x.Role == "assistant")?.Content;
        }
        catch (Exception ex)
        {
            _logError(ex);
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
                _logError(ex);
                StatusText.Text = "CODEX NOT AVAILABLE";
                AddMessage("CODEX", ex.Message, false, true);
            }
        }

    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (OpenSettings != null) OpenSettings(sender == ProviderButton ? "chat" : "control");
        else ShowPage(CreateChatSettings());
    }

    public FrameworkElement CreateChatSettings()
    {
        var editor = new ChatSettingsPage(_settings);
        editor.Finished += async () =>
        {
            ShowChat();
            if (editor.Result != null) await ApplyChatSettings(editor);
        };
        return editor;
    }

    private async Task ApplyChatSettings(ChatSettingsPage dialog)
    {
        if (dialog.Result == null) return;
        if (_speechInput.IsListening)
        {
            await _speechInput.StopAsync();
            MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
            WakeButton.Content = "WAKE  ◉";
        }
        _settings = dialog.Result;
        _isRussian = _settings.Language == "ru";
        ApplyLocalization();
        _activeSpeechCulture = _settings.PrimarySpeechCulture;
        LanguageButton.Content = _activeSpeechCulture.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU  /  EN" : "EN  /  RU";
        _voiceDictionary.Clear();
        foreach (var entry in _settings.VoiceDictionary) _voiceDictionary.Set(entry.Key, entry.Value);
        _settingsStore.Save(_settings);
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
            _settingsStore.Save(_settings);
            ApplyLocalization();
            StatusText.Text = "CODEX CONNECTED";
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(66, 217, 150));
            AddMessage("SYSTEM", _isRussian ? "Codex подключён и выбран основным интеллектом Capsule. Вход выполнен через ChatGPT; API-ключ не использовался." : "Codex is now the primary Capsule brain. ChatGPT browser sign-in completed; no API key was used.", false);
        }
        catch (Exception ex)
        {
            _logError(ex);
            if (!ReferenceEquals(previous, codex)) await codex.DisposeAsync();
            StatusText.Text = "CODEX SIGN-IN FAILED";
            AddMessage("CODEX ERROR", ex.Message, false, true);
        }
        finally { ConnectCodexButton.IsEnabled = true; }
    }

    public event Action<bool>? ResponseReady;
    private CancellationTokenSource? _pendingRequest;

    private void CancelRequest_Click(object sender, RoutedEventArgs e)
    {
        CancelRequestButton.IsEnabled = false;
        _pendingRequest?.Cancel();
    }

    private async Task<ChatResponse?> RequestCompletionAsync(ChatRequest request)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_windowLifetime.Token);
        _pendingRequest = pending;
        SendButton.Visibility = Visibility.Collapsed;
        CancelRequestButton.Content = _isRussian ? "ОТМЕНА" : "CANCEL";
        CancelRequestButton.IsEnabled = true;
        CancelRequestButton.Visibility = Visibility.Visible;
        try
        {
            var response = await _provider.CompleteAsync(request, pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            return response;
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            _pendingRequest = null;
            CancelRequestButton.Visibility = Visibility.Collapsed;
            SendButton.Visibility = Visibility.Visible;
        }
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async void MessageInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
        e.Handled = true;
        await SendAsync();
    }

    private async Task SendAsync()
    {
        var prompt = MessageInput.Text.Trim();
        if (prompt.Length == 0 || !SendButton.IsEnabled) return;
        if (_liveVoice?.IsRunning == true)
        {
            AddMessage("SYSTEM", "Stop LIVE before sending a separate text request.", false, true);
            return;
        }
        SetBusy(true, AssistantState.Thinking, "THINKING");
        try
        {
            if (_speechInput.IsListening)
            {
                await _speechInput.StopAsync();
                MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
            }
            if (_closed) return;
            MessageInput.Clear();
            AddMessage("YOU", prompt, true);
            _history.Add(new ChatMessage("user", prompt, DateTimeOffset.UtcNow));
            await _store.SaveAsync(_history.TakeLast(40).ToArray());
            ChatResponse? response = null;
            for (var round = 0; round < 4; round++)
            {
                if (_closed) return;
                response = await RequestCompletionAsync(new ChatRequest(_history.TakeLast(40).ToArray(),
                    "You are Capsule, a poised digital butler with calm, concise, quietly confident warmth and restrained dry wit, inspired by a polished cinematic AI assistant. Never copy famous character lines. Reply in the user's language, adapt naturally between Russian and English, address the user respectfully, anticipate useful next steps without being overbearing, and use local tools when asked. Never claim an action ran unless its result is returned.",
                    _settings.EnableAgentTools ? LocalAgentTools : null));

                if (response is null)
                {
                    if (!_closed) SetBusy(false, AssistantState.Standby, _isRussian ? "ОТМЕНЕНО" : "CANCELLED");
                    return;
                }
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
            if (!_closed && !IsActive)
            {
                try { ResponseReady?.Invoke(_isRussian); }
                catch (Exception notificationError) { _logError(notificationError); }
            }
        }
        catch (Exception ex)
        {
            _logError(ex);
            AddMessage("SYSTEM ERROR", ex.Message, false, true);
            SetBusy(false, AssistantState.Error, "PROVIDER ERROR");
        }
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
        var allowed = !_closed && _settings.EnableAgentTools && call.Name is "get_local_time" or "get_system_status" or "get_app_info" or "open_application" or "close_application";
        var previousState = _visualState;
        if (allowed) SetVisualState(AssistantState.Approval);
        var approval = !allowed ? MessageBoxResult.No :
            MessageBox.Show(this,
                $"The assistant requests the local tool '{call.Name}'.\n\nArguments: {call.ArgumentsJson}\n\nAllow this action?",
                "Capsule — Tool permission", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (allowed) SetVisualState(previousState);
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
            _logError(ex);
            AddMessage("AGENT ERROR", ex.Message, false, true);
            return new { error = ex.Message };
        }
    }

    private async Task HandleLiveToolCallAsync(GeminiLiveVoiceBridge bridge, GeminiLiveToolCall call)
    {
        var allowed = !_closed && _settings.EnableAgentTools && call.Name is "get_local_time" or "get_system_status" or "get_app_info" or "open_application" or "close_application";
        var previousState = _visualState;
        if (allowed) SetVisualState(AssistantState.Approval);
        var approval = !allowed ? MessageBoxResult.No :
            MessageBox.Show(this,
                $"Gemini wants to run the local tool '{call.Name}'.\n\nArguments: {call.ArgumentsJson}\n\nAllow this action?",
                "Capsule — Tool permission", MessageBoxButton.YesNo, MessageBoxImage.Question);

        object result;
        if (allowed) SetVisualState(previousState);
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
                _logError(ex);
                result = new { error = ex.Message };
                AddMessage("AGENT ERROR", ex.Message, false, true);
            }
        }

        try { await bridge.SendToolResponseAsync(call, result); }
        catch (Exception ex) { _logError(ex); AddMessage("AGENT ERROR", $"Could not return tool result: {ex.Message}", false, true); }
    }


    private CancellationTokenSource? _connecting;

    private async Task StopGeminiAsync()
    {
        _connecting?.Cancel();
        var bridge = _liveVoice;
        _liveVoice = null;
        GeminiButton.Content = "Gemini Live";
        LiveButton.IsEnabled = VoiceCommandButton.IsEnabled = MicButton.IsEnabled = WakeButton.IsEnabled = true;
        if (bridge is null) return;
        try { await bridge.DisposeAsync(); }
        catch (Exception ex) { _logError(ex); StatusText.Text = "GEMINI LIVE · AUDIO CLEANUP FAILED"; }
    }

    private async void GeminiButton_Click(object sender, RoutedEventArgs e)
    {
        if (_liveVoice is not null)
        {
            await StopGeminiAsync();
            return;
        }
        var key = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        var model = Environment.GetEnvironmentVariable("GEMINI_LIVE_MODEL");
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(model))
        {
            AddMessage("Gemini Live", "Set GEMINI_API_KEY and GEMINI_LIVE_MODEL before starting Capsule.", false, true);
            return;
        }
        if (_codexLiveMode || _speechInput.IsListening)
        {
            AddMessage("Gemini Live", "Stop local speech recognition first.", false, true);
            return;
        }
        if (MessageBox.Show(this, _isRussian
            ? "Передавать звук микрофона в Google Gemini Live до остановки сеанса?"
            : "Stream microphone audio to Google Gemini Live until the session stops?",
            "Gemini Live", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        _connecting = timeout;
        GeminiButton.IsEnabled = LiveButton.IsEnabled = VoiceCommandButton.IsEnabled = MicButton.IsEnabled = WakeButton.IsEnabled = false;
        try
        {
            var bridge = _liveVoice = new GeminiLiveVoiceBridge();
            void Post(Action action) => Dispatcher.InvokeAsync(() =>
            {
                if (!_closed && bridge == _liveVoice) action();
            });
            bridge.StatusChanged += status => Post(() =>
            {
                StatusText.Text = status;
                if (status.EndsWith("CONNECTION CLOSED", StringComparison.Ordinal)) _ = StopGeminiAsync();
            });
            bridge.ErrorReceived += error => Post(() =>
            {
                StatusText.Text = "GEMINI LIVE · SESSION ERROR";
                _ = StopGeminiAsync();
            });
            bridge.InputTranscriptReceived += t => Post(() => AddMessage("YOU", t, true));
            bridge.OutputTranscriptReceived += t => Post(() => AddMessage("Gemini", t, false));
            bridge.ToolCallReceived += call => Post(() => _ = HandleLiveToolCallAsync(bridge, call));
            await bridge.StartAsync(key, model, enableTools: _settings.EnableAgentTools, cancellationToken: timeout.Token);
            if (bridge == _liveVoice) GeminiButton.Content = "STOP Gemini";
        }
        catch (Exception ex)
        {
            _logError(ex);
            await StopGeminiAsync();
            if (!_closed) StatusText.Text = ex is MicrophoneBusyException ? ex.Message : "GEMINI LIVE · CONNECTION OR AUDIO ERROR";
        }
        finally
        {
            _connecting = null;
            GeminiButton.IsEnabled = true;
        }
    }

    private async void LiveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_codexLiveMode)
        {
            _codexLiveMode = false;
            if (_speechInput.IsListening) await _speechInput.StopAsync();
            LiveButton.Content = "LIVE  ◉";
            StatusText.Text = _isRussian ? "ГОТОВ" : "READY";
            SetVisualState(AssistantState.Standby);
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
            await _speechInput.StartAsync(culture, _windowLifetime.Token);
            _codexLiveMode = true;
            LiveButton.Content = "STOP LIVE  ■";
            SetVisualState(AssistantState.Listening);
            StatusText.Text = _isRussian ? "CODEX · СЛУШАЮ" : "CODEX · LISTENING";
        }
        catch (Exception ex)
        {
            _logError(ex);
            AddMessage("CODEX LIVE ERROR", ex.Message, false, true);
            _codexLiveMode = false;
            LiveButton.Content = "LIVE  ◉";
        }
    }

    private async void WakeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_liveVoice?.IsRunning == true)
        {
            AddMessage("WAKE WORD", _isRussian ? "Сначала остановите голосовой режим LIVE." : "Stop LIVE before enabling local wake-word listening.", false, true);
            return;
        }

        // Pressing WAKE is the user's explicit opt-in to local listening.
        if (!_settings.WakeWordEnabled)
        {
            _settings = _settings with { WakeWordEnabled = true };
            _settingsStore.Save(_settings);
        }

        try
        {
            if (_speechInput.IsListening && _speechInput.IsWakeWordMode)
            {
                await _speechInput.StopAsync();
                WakeButton.Content = "WAKE  ◉";
                MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
                SetVisualState(AssistantState.Standby);
                return;
            }
            if (_speechInput.IsListening)
            {
                await _speechInput.StopAsync();
                MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
            }
            await _speechInput.StartWakeWordAsync(GetAvailableSpeechCulture(), _settings.WakeWordName, _windowLifetime.Token);
            WakeButton.Content = "STOP WAKE  ■";
            MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
            SetVisualState(AssistantState.Listening);
        }
        catch (Exception ex)
        {
            _logError(ex);
            AddMessage("WAKE WORD ERROR", ex.Message, false, true);
            StatusText.Text = "WAKE WORD ERROR";
        }
    }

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
            WakeButton.Content = "WAKE  ◉";
            MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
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
            SetVisualState(AssistantState.Listening);
            AddMessage("CAPSULE", $"Wake phrase '{_settings.WakeWordName}' detected. Speak your command.", false);
        });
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
                MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
                WakeButton.Content = "WAKE  ◉";
                SetVisualState(AssistantState.Standby);
                return;
            }
            if (_speechInput.IsListening)
            {
                await _speechInput.StopAsync();
                WakeButton.Content = "WAKE  ◉";
            }
            await _speechInput.StartAsync(GetAvailableSpeechCulture(), _windowLifetime.Token);
            MicButton.Content = _isRussian ? "Стоп диктовки" : "Stop dictation";
            WakeButton.Content = "WAKE  ◉";
            SetVisualState(AssistantState.Listening);
        }
        catch (Exception ex)
        {
            _logError(ex);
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
            var previousResponse = _lastAssistantResponse;
            await SendAsync();
            if (!_codexLiveMode || string.IsNullOrWhiteSpace(_lastAssistantResponse) ||
                string.Equals(previousResponse, _lastAssistantResponse, StringComparison.Ordinal)) return;
            await PlayFishAudioAsync(_lastAssistantResponse, waitForPlayback: true);
            if (!_codexLiveMode) return;
            await _speechInput.StartAsync(GetAvailableSpeechCulture(), _windowLifetime.Token);
            SetVisualState(AssistantState.Listening);
        }
        catch (Exception ex)
        {
            _logError(ex);
            AddMessage("CODEX LIVE ERROR", ex.Message, false, true);
            _codexLiveMode = false;
            if (_speechInput.IsListening) await _speechInput.StopAsync();
            LiveButton.Content = "LIVE  ◉";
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
            if (_speechInput.IsWakeWordMode)
                WakeButton.Content = _speechInput.IsAwaitingCommand ? "SPEAK NOW  ●" : "STOP WAKE  ■";
            if (status.StartsWith("MICROPHONE OFF", StringComparison.OrdinalIgnoreCase) ||
                audioError || speechError)
            {
                MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
                WakeButton.Content = "WAKE  ◉";
                if (audioError || speechError)
                {
                    _codexLiveMode = false;
                    LiveButton.Content = "LIVE  ◉";
                    SetVisualState(AssistantState.Error);
                }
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
            _logError(ex);
            StopPlayback();
            SpeakButton.IsEnabled = true;
            SpeakButton.Content = "VOICE  ▶";
            StatusText.Text = _isRussian ? "ОШИБКА ОЗВУЧИВАНИЯ" : "VOICE ERROR";
            SetVisualState(AssistantState.Error);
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
        SpeakButton.Content = "STOP  ■";
        SpeakButton.IsEnabled = true;
        StatusText.Text = _isRussian ? "ВОСПРОИЗВЕДЕНИЕ · FISH AUDIO" : "SPEAKING · FISH AUDIO";
        SetVisualState(AssistantState.Speaking);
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
            SpeakButton.Content = "VOICE  ▶";
            SpeakButton.IsEnabled = true;
            StatusText.Text = _isRussian ? "ГОТОВ" : "READY";
            SetVisualState(AssistantState.Standby);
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
        _closed = true;
        _transition.Stop();
        _transition.Tick -= TransitionTick;
        _windowLifetime.Cancel();
        _windowLifetime.Dispose();
        _monitorTimer.Tick -= MonitorTimer_Tick;
        _monitorTimer.Stop();
        _speechInput.TextRecognized -= SpeechInput_TextRecognized;
        _speechInput.StatusChanged -= SpeechInput_StatusChanged;
        _speechInput.WakeWordDetected -= SpeechInput_WakeWordDetected;
        _speechInput.Dispose();
        (_provider as IDisposable)?.Dispose();
        if (_provider is CodexAppServerProvider codex) _ = codex.DisposeAsync();
        _ = StopGeminiAsync();
        try { _audioOutput?.Stop(); } catch { }
        DisposeAudio();
    }

    private bool HasFishAudioConfiguration()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FISH_AUDIO_API_KEY")))
            return !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FISH_AUDIO_VOICE_ID") ?? _settings.FishAudioVoiceId);
        return !string.IsNullOrWhiteSpace(_settings.FishAudioApiKeyProtected)
            && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FISH_AUDIO_VOICE_ID") ?? _settings.FishAudioVoiceId);
    }

    private void UiLanguageButton_Click(object sender, RoutedEventArgs e)
    {
        _isRussian = !_isRussian;
        _settings = _settings with { Language = _isRussian ? "ru" : "en" };
        _settingsStore.Save(_settings);
        ApplyLocalization();
    }

    private void ApplyLocalization()
    {
        UiLanguageButton.Content = _isRussian ? "EN" : "RU";
        SettingsButton.Content = "\uE713";
        LocalizeChrome();
        ConnectCodexButton.Content = _isRussian ? "ПОДКЛЮЧИТЬ CODEX" : "CONNECT CODEX";
        NeuralTitle.Text = _isRussian ? "Нейроядро" : "Neural Core";
        WelcomeText.Text = _isRussian ? "Чем помочь?" : "How can I help?";
        StartHint.Text = _isRussian ? "Напишите вопрос или выберите действие." : "Ask a question or choose an action.";
        DayShortcut.Text = _isRussian ? "Расписание на сегодня" : "Today’s schedule";
        SkyShortcut.Text = _isRussian ? "Погода сейчас" : "Current weather";
        SongShortcut.Text = _isRussian ? "Управление музыкой" : "Music controls";
        LiveButton.Content = _isRussian ? "LIVE  ◉" : "LIVE  ◉";
        WakeButton.Content = _isRussian ? "АКТИВАЦИЯ  ◉" : "WAKE  ◉";
        LanguageButton.ToolTip = _isRussian ? "Переключить язык офлайн-диктовки" : "Switch offline dictation language";
        MicButton.Content = _isRussian ? "Диктовка" : "Dictate";
        SpeakButton.Content = _isRussian ? "ГОЛОС  ▶" : "VOICE  ▶";
        SendButton.Content = "↑";
        MessageInput.ToolTip = _isRussian ? "Enter — отправить, Shift+Enter — новая строка" : "Enter sends, Shift+Enter adds a line";
        ConnectCodexButton.ToolTip = _isRussian ? "Войти в Codex через ChatGPT в браузере" : "Sign in to Codex with your ChatGPT account in the browser";
        LiveButton.ToolTip = _isRussian ? "Запустить или остановить голосовой режим Codex через Vosk" : "Start or stop Codex voice mode using Vosk";
        WakeButton.ToolTip = _isRussian ? "Локально ожидать кодовую фразу и записать команду" : "Listen locally for the configured wake phrase, then capture a command";
        MicButton.ToolTip = _isRussian ? "Включить или выключить локальную диктовку через WASAPI и Vosk" : "Start or stop local WASAPI and Vosk dictation";
        SpeakButton.ToolTip = _isRussian ? "Синтезировать и воспроизвести ответ через Fish Audio" : "Synthesize and play the latest assistant response with Fish Audio";
        ProviderHint.Text = _provider is CodexAppServerProvider
            ? (_isRussian ? "Основной интеллект: Codex · вход через ChatGPT" : "Primary brain: Codex · ChatGPT sign-in")
            : $"{(_isRussian ? "Провайдер" : "Provider")}: {_settings.ProviderName} · {_settings.Model}";
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyResponsiveLayout();

    private async void MonitorTimer_Tick(object? sender, EventArgs e)
    {
        await RefreshSystemStatsAsync();
    }

    private async Task RefreshSystemStatsAsync()
    {
        if (_closed || WindowState == WindowState.Minimized || _monitorCaptureInProgress) return;
        _monitorCaptureInProgress = true;
        try
        {
            var snapshot = await _systemMonitor.CaptureAsync(_windowLifetime.Token);
            if (_closed) return;
            var cpu = snapshot.CpuPercent.HasValue ? $"{snapshot.CpuPercent.Value:0}%" : "--";
            var memory = snapshot.MemoryUsedBytes.HasValue && snapshot.MemoryTotalBytes is > 0
                ? $"{snapshot.MemoryUsedBytes.Value / 1024d / 1024d / 1024d:0.0}/{snapshot.MemoryTotalBytes.Value / 1024d / 1024d / 1024d:0.0} GB"
                : "--";
            var gpuValue = snapshot.GpuPercent;
            var gpu = gpuValue.HasValue ? $"{gpuValue.Value:0}%" : "--";
            var vram = snapshot.GpuMemoryUsedBytes.HasValue && snapshot.GpuMemoryTotalBytes is > 0
                ? $"{snapshot.GpuMemoryUsedBytes.Value / 1024d / 1024d / 1024d:0.0}/{snapshot.GpuMemoryTotalBytes.Value / 1024d / 1024d / 1024d:0.0} GB"
                : "--";
            Plot(CpuLine, CpuText, "CPU", snapshot.CpuPercent);
            Plot(RamLine, RamText, "RAM", snapshot.MemoryTotalBytes is > 0
                ? snapshot.MemoryUsedBytes * 100 / snapshot.MemoryTotalBytes : null);
            Plot(GpuLine, GpuText, "GPU", gpuValue);
            SystemStats.Text = $"CPU {cpu}  /  RAM {memory}  /  GPU {gpu}  /  VRAM {vram}";
            SystemStats.ToolTip = snapshot.GpuTemperatureCelsius.HasValue
                ? $"GPU temperature: {snapshot.GpuTemperatureCelsius.Value:0} °C"
                : "GPU temperature unavailable.";
        }
        catch (Exception ex)
        {
            _logError(ex);
            if (_closed) return;
            Plot(CpuLine, CpuText, "CPU", null); Plot(RamLine, RamText, "RAM", null); Plot(GpuLine, GpuText, "GPU", null);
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
        ProviderButton.IsEnabled = SettingsButton.IsEnabled = !busy;
        SendButton.IsEnabled = !busy;
        MessageInput.IsEnabled = !busy;
        VoiceCommandButton.IsEnabled = MicButton.IsEnabled = !busy;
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
        SetVisualState(state);
    }

    private void AddMessage(string author, string text, bool user, bool error = false)
    {
        if (user) StartPanel.Visibility = Visibility.Collapsed;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = author, FontSize = 10, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(error ? Color.FromRgb(255, 130, 130) :
                user ? Color.FromRgb(66, 217, 255) : Color.FromRgb(155, 238, 255)),
            Margin = new Thickness(0, 0, 0, 5)
        });
        panel.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 15,
            Foreground = new SolidColorBrush(Color.FromRgb(220, 236, 247))
        });
        ChatMessages.Children.Add(new Border
        {
            Child = panel, Padding = new Thickness(16, 11, 16, 13), CornerRadius = new CornerRadius(17),
            Margin = user ? new Thickness(40, 0, 0, 14) : new Thickness(0, 0, 32, 14),
            HorizontalAlignment = user ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Background = error ? new SolidColorBrush(Color.FromRgb(89, 39, 61)) :
                user ? new LinearGradientBrush(Color.FromRgb(69, 78, 162), Color.FromRgb(98, 76, 172), 15) :
                new SolidColorBrush(Color.FromArgb(180, 39, 55, 88))
        });
        ChatScroll.ScrollToEnd();
    }
}

