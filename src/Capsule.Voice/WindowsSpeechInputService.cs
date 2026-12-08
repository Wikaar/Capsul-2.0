using Windows.Globalization;
using Windows.Media.SpeechRecognition;

namespace Capsule.Voice;

/// <summary>WinRT speech recognition adapter for dictation and a local wake phrase.</summary>
public sealed class WindowsSpeechInputService : IDisposable
{
    private readonly SemaphoreSlim _sessionLock = new(1, 1);
    private SpeechRecognizer? _recognizer;
    private SpeechContinuousRecognitionSession? _session;
    private CancellationTokenSource? _commandWindow;
    private string? _wakePhrase;
    private string _cultureName = "ru-RU";
    private bool _wakeMode;
    private bool _awaitingCommand;
    private bool _disposed;
    private bool _initialized;
    private bool _stopping;

    public event Action<string>? TextRecognized;
    public event Action<string>? StatusChanged;
    public event Action? WakeWordDetected;

    public bool IsListening { get; private set; }
    public bool IsWakeWordMode => IsListening && _wakeMode;
    public bool IsAwaitingCommand => _awaitingCommand;
    public bool IsRussianLanguageAvailable => SpeechRecognizer.SupportedTopicLanguages
        .Any(language => language.LanguageTag.Equals("ru-RU", StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<string> AvailableCultures => SpeechRecognizer.SupportedTopicLanguages
        .Select(language => language.LanguageTag)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public async Task InitializeAsync(string? cultureName = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_initialized) return;

        try
        {
            var access = await SpeechRecognizer.RequestAccessAsync();
            if (access != SpeechRecognizerAccessStatus.Allowed)
                throw new UnauthorizedAccessException("Windows denied microphone access to speech recognition. Allow microphone access in Windows Privacy settings.");
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }

        var supported = AvailableCultures;
        if (supported.Count == 0)
            throw new InvalidOperationException("Windows Speech Recognition has no supported grammar languages installed.");

        _cultureName = ResolveCulture(cultureName ?? "ru-RU", supported);
        _initialized = true;
        if (!IsRussianLanguageAvailable)
            StatusChanged?.Invoke($"RUSSIAN SPEECH LANGUAGE UNAVAILABLE · AVAILABLE: {string.Join(", ", supported)}");
    }

    public Task StartAsync(string? cultureName = null) => StartCoreAsync(cultureName, null);

    public Task StartWakeWordAsync(string? cultureName, string wakePhrase)
    {
        return StartCoreAsync(cultureName, ValidateWakePhrase(wakePhrase));
    }

    public static string ValidateWakePhrase(string wakePhrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wakePhrase);
        var trimmed = wakePhrase.Trim();
        if (trimmed.Length > 64)
            throw new ArgumentOutOfRangeException(nameof(wakePhrase), "Wake phrase must be 64 characters or shorter.");
        return trimmed;
    }

    private async Task StartCoreAsync(string? cultureName, string? wakePhrase)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_initialized) await InitializeAsync(cultureName);
        await _sessionLock.WaitAsync();
        try
        {
            if (IsListening) return;
            _cultureName = ResolveCulture(cultureName ?? _cultureName, AvailableCultures);
            _wakeMode = !string.IsNullOrWhiteSpace(wakePhrase);
            _wakePhrase = wakePhrase;
            _awaitingCommand = !_wakeMode;
            _stopping = false;

            await CreateRecognizerAsync();
            await StartSessionAsync();
            IsListening = true;
            StatusChanged?.Invoke(_wakeMode
                ? $"WAKE WORD ACTIVE · {_wakePhrase} · {_cultureName}"
                : $"LISTENING · {_cultureName}");
        }
        catch (UnauthorizedAccessException ex)
        {
            StatusChanged?.Invoke("MICROPHONE ACCESS DENIED");
            await DisposeRecognizerAsync();
            throw new UnauthorizedAccessException("Capsule cannot access the microphone. Allow microphone access for desktop apps in Windows Privacy settings.", ex);
        }
        catch
        {
            await DisposeRecognizerAsync();
            throw;
        }
        finally { _sessionLock.Release(); }
    }

    private async Task CreateRecognizerAsync()
    {
        if (!Language.IsWellFormed(_cultureName))
            throw new InvalidOperationException($"'{_cultureName}' is not a valid Windows speech language tag.");

        var language = new Language(_cultureName);
        _recognizer = new SpeechRecognizer(language);
        _recognizer.Constraints.Clear();
        _recognizer.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "CapsuleDictation"));
        if (_wakeMode)
        {
            if (!SpeechRecognizer.SupportedGrammarLanguages.Any(item => item.LanguageTag.Equals(_cultureName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Windows has no installed on-device speech grammar for {_cultureName}; install its Speech language pack and restart Windows to use Wake Word.");
            _recognizer.Constraints.Add(new SpeechRecognitionListConstraint(new[] { _wakePhrase! }, "CapsuleWakeWord"));
        }
        var compilation = await _recognizer.CompileConstraintsAsync();
        if (compilation.Status != SpeechRecognitionResultStatus.Success)
        {
            await DisposeRecognizerAsync();
            throw new InvalidOperationException($"Could not initialize Windows speech recognition for {_cultureName}: {compilation.Status}.");
        }

        _session = _recognizer.ContinuousRecognitionSession;
        _session.AutoStopSilenceTimeout = TimeSpan.FromSeconds(5);
        _session.ResultGenerated += OnResultGenerated;
        _session.Completed += OnSessionCompleted;
    }

    private async Task StartSessionAsync()
    {
        if (_session is null) throw new InvalidOperationException("Speech recognition session has not been initialized.");
        await _session.StartAsync();
    }

    public async Task StopAsync()
    {
        if (_disposed) return;
        await _sessionLock.WaitAsync();
        try
        {
            if (!IsListening && _recognizer is null) return;
            _stopping = true;
            IsListening = false;
            _commandWindow?.Cancel();
            _commandWindow?.Dispose();
            _commandWindow = null;
            if (_session is not null)
            {
                try { await _session.StopAsync(); }
                catch (UnauthorizedAccessException) { throw; }
                catch (Exception) when (_stopping) { }
            }
            await DisposeRecognizerAsync();
            _awaitingCommand = false;
            StatusChanged?.Invoke("MICROPHONE OFF");
        }
        finally { _sessionLock.Release(); }
    }

    private void OnResultGenerated(SpeechContinuousRecognitionSession sender, SpeechContinuousRecognitionResultGeneratedEventArgs args)
    {
        var result = args.Result;
        if (result.Status != SpeechRecognitionResultStatus.Success ||
            result.Confidence is not (SpeechRecognitionConfidence.High or SpeechRecognitionConfidence.Medium) ||
            string.IsNullOrWhiteSpace(result.Text)) return;

        var text = result.Text.Trim();
        if (_wakeMode && !_awaitingCommand)
        {
            if (string.Equals(text, _wakePhrase, StringComparison.OrdinalIgnoreCase))
            {
                _awaitingCommand = true;
                StatusChanged?.Invoke("WAKE WORD DETECTED · SPEAK YOUR COMMAND");
                WakeWordDetected?.Invoke();
                ArmCommandWindow();
            }
            return;
        }

        if (!_wakeMode || _awaitingCommand)
        {
            if (_wakeMode && string.Equals(text, _wakePhrase, StringComparison.OrdinalIgnoreCase)) return;
            TextRecognized?.Invoke(text);
            if (_wakeMode) ArmCommandWindow();
        }
    }

    private void ArmCommandWindow()
    {
        _commandWindow?.Cancel();
        _commandWindow?.Dispose();
        _commandWindow = new CancellationTokenSource();
        var token = _commandWindow.Token;
        _ = Task.Delay(TimeSpan.FromSeconds(12), token).ContinueWith(task =>
        {
            if (task.IsCanceled || !IsListening || !_wakeMode) return;
            _awaitingCommand = false;
            StatusChanged?.Invoke($"WAITING FOR WAKE WORD · {_wakePhrase}");
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void OnSessionCompleted(SpeechContinuousRecognitionSession sender, SpeechContinuousRecognitionCompletedEventArgs args)
    {
        if (_stopping || _disposed || !IsListening) return;
        StatusChanged?.Invoke($"SPEECH SESSION ENDED · {args.Status}");
        _ = RestartSessionAsync();
    }

    private async Task RestartSessionAsync()
    {
        await _sessionLock.WaitAsync();
        try
        {
            if (_stopping || _disposed || !IsListening || _session is null) return;
            try
            {
                await _session.StartAsync();
                StatusChanged?.Invoke(_wakeMode
                    ? $"WAKE WORD ACTIVE · {_wakePhrase} · {_cultureName}"
                    : $"LISTENING · {_cultureName}");
            }
            catch (UnauthorizedAccessException ex)
            {
                IsListening = false;
                StatusChanged?.Invoke($"MICROPHONE ACCESS DENIED · {ex.Message}");
            }
            catch (Exception ex)
            {
                IsListening = false;
                StatusChanged?.Invoke($"SPEECH RESTART ERROR · {ex.Message}");
            }
        }
        finally { _sessionLock.Release(); }
    }

    private Task DisposeRecognizerAsync()
    {
        if (_session is not null)
        {
            _session.ResultGenerated -= OnResultGenerated;
            _session.Completed -= OnSessionCompleted;
            _session = null;
        }
        if (_recognizer is not null)
        {
            _recognizer.Dispose();
            _recognizer = null;
        }
        return Task.CompletedTask;
    }

    private static string ResolveCulture(string requested, IReadOnlyList<string> supported)
    {
        if (supported.Contains(requested, StringComparer.OrdinalIgnoreCase)) return requested;
        if (supported.Contains("ru-RU", StringComparer.OrdinalIgnoreCase)) return "ru-RU";
        if (supported.Contains("en-US", StringComparer.OrdinalIgnoreCase)) return "en-US";
        return supported.FirstOrDefault() ?? throw new InvalidOperationException("Windows Speech Recognition has no supported grammar languages installed.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsListening = false;
        _stopping = true;
        _commandWindow?.Cancel();
        _commandWindow?.Dispose();
        _commandWindow = null;
        if (_session is not null)
        {
            _session.ResultGenerated -= OnResultGenerated;
            _session.Completed -= OnSessionCompleted;
            _session = null;
        }
        if (_recognizer is not null)
        {
            _recognizer.Dispose();
            _recognizer = null;
        }
    }
}

