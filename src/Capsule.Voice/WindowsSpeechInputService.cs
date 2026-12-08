using System.Globalization;
using System.Speech.Recognition;

namespace Capsule.Voice;

/// <summary>
/// Offline Windows speech adapter. Supports dictation and a local grammar-based
/// wake phrase using the installed SAPI recognizer. The wake phrase is recognized
/// locally; after activation, dictation is accepted for a short command window.
/// </summary>
public sealed class WindowsSpeechInputService : IDisposable
{
    private SpeechRecognitionEngine? _engine;
    private System.Threading.Timer? _commandWindowTimer;
    private Grammar? _wakeGrammar;
    private Grammar? _dictationGrammar;
    private bool _disposed;
    private bool _wakeMode;
    private bool _awaitingCommand;
    private string? _wakePhrase;
    private readonly object _sync = new();

    public event Action<string>? TextRecognized;
    public event Action<string>? StatusChanged;
    public event Action? WakeWordDetected;

    public bool IsListening { get; private set; }
    public bool IsWakeWordMode => IsListening && _wakeMode;
    public bool IsAwaitingCommand => _awaitingCommand;

    public static Grammar CreateWakeWordGrammar(string cultureName, string wakePhrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cultureName);
        ArgumentException.ThrowIfNullOrWhiteSpace(wakePhrase);
        if (wakePhrase.Trim().Length > 64)
            throw new ArgumentOutOfRangeException(nameof(wakePhrase), "Wake phrase must be 64 characters or shorter.");
        var builder = new GrammarBuilder { Culture = CultureInfo.GetCultureInfo(cultureName) };
        builder.Append(wakePhrase.Trim());
        return new Grammar(builder) { Name = "CapsuleWakeWord" };
    }

    public IReadOnlyList<string> AvailableCultures =>
        SpeechRecognitionEngine.InstalledRecognizers()
            .Select(x => x.Culture.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x)
            .ToArray();

    public void Start(string? cultureName = null)
    {
        StartEngine(cultureName, null);
    }

    public void StartWakeWord(string? cultureName, string wakePhrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wakePhrase);
        if (wakePhrase.Trim().Length > 64)
            throw new ArgumentOutOfRangeException(nameof(wakePhrase), "Wake phrase must be 64 characters or shorter.");
        StartEngine(cultureName, wakePhrase.Trim());
    }

    private void StartEngine(string? cultureName, string? wakePhrase)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsListening) return;

        var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
        if (recognizers.Count == 0)
            throw new InvalidOperationException("No Windows speech recognizer is installed. Add a Speech language pack in Windows Settings.");

        RecognizerInfo? selected = null;
        if (!string.IsNullOrWhiteSpace(cultureName))
        {
            var requested = CultureInfo.GetCultureInfo(cultureName);
            selected = recognizers.FirstOrDefault(x => x.Culture.Equals(requested));
            if (selected is null)
                throw new InvalidOperationException($"Windows speech recognizer '{cultureName}' is not installed. Available: {string.Join(", ", recognizers.Select(x => x.Culture.Name))}");
        }

        selected ??= recognizers.FirstOrDefault(x => x.Culture.Name.Equals("ru-RU", StringComparison.OrdinalIgnoreCase))
                     ?? recognizers.FirstOrDefault(x => x.Culture.Name.Equals(CultureInfo.CurrentUICulture.Name, StringComparison.OrdinalIgnoreCase))
                     ?? recognizers[0];

        _engine = new SpeechRecognitionEngine(selected);
        _dictationGrammar = new DictationGrammar { Name = "CapsuleDictation" };
        _engine.LoadGrammar(_dictationGrammar);

        _wakeMode = !string.IsNullOrWhiteSpace(wakePhrase);
        _awaitingCommand = !_wakeMode;
        _wakePhrase = wakePhrase;
        if (_wakeMode)
        {
            _wakeGrammar = CreateWakeWordGrammar(selected.Culture.Name, wakePhrase!);
            _engine.LoadGrammar(_wakeGrammar);
        }

        _engine.SetInputToDefaultAudioDevice();
        _engine.SpeechRecognized += OnSpeechRecognized;
        _engine.RecognizeCompleted += OnRecognizeCompleted;
        _engine.AudioStateChanged += OnAudioStateChanged;
        _engine.RecognizeAsync(RecognizeMode.Multiple);
        IsListening = true;
        StatusChanged?.Invoke(_wakeMode
            ? $"WAKE WORD ACTIVE · {wakePhrase} · {selected.Culture.Name}"
            : $"LISTENING · {selected.Culture.Name}");
    }

    public void Stop()
    {
        if (!IsListening) return;
        _commandWindowTimer?.Dispose();
        _commandWindowTimer = null;
        try { _engine?.RecognizeAsyncCancel(); } catch (InvalidOperationException) { }
        IsListening = false;
        _awaitingCommand = false;
        StatusChanged?.Invoke("MICROPHONE OFF");
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (e.Result.Confidence < 0.55 || string.IsNullOrWhiteSpace(e.Result.Text))
            return;

        if (_wakeMode && !_awaitingCommand)
        {
            if (e.Result.Grammar.Name == "CapsuleWakeWord" &&
                string.Equals(e.Result.Text.Trim(), _wakePhrase, StringComparison.OrdinalIgnoreCase))
            {
                _awaitingCommand = true;
                StatusChanged?.Invoke("WAKE WORD DETECTED · SPEAK YOUR COMMAND");
                WakeWordDetected?.Invoke();
                ArmCommandWindow();
            }
            return;
        }

        if (_wakeMode && e.Result.Grammar.Name == "CapsuleWakeWord")
            return;

        if (!_wakeMode || _awaitingCommand)
        {
            TextRecognized?.Invoke(e.Result.Text.Trim());
            if (_wakeMode) ArmCommandWindow();
        }
    }

    private void ArmCommandWindow()
    {
        _commandWindowTimer?.Dispose();
        _commandWindowTimer = new System.Threading.Timer(_ =>
        {
            if (!IsListening || !_wakeMode) return;
            _awaitingCommand = false;
            StatusChanged?.Invoke($"WAITING FOR WAKE WORD · {_wakePhrase}");
        }, null, TimeSpan.FromSeconds(12), Timeout.InfiniteTimeSpan);
    }

    private void OnRecognizeCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        IsListening = false;
        if (e.Error is not null) StatusChanged?.Invoke($"SPEECH ERROR · {e.Error.Message}");
    }

    private void OnAudioStateChanged(object? sender, AudioStateChangedEventArgs e)
    {
        if (e.AudioState == AudioState.Silence && IsListening && !_awaitingCommand)
            StatusChanged?.Invoke(_wakeMode ? $"WAITING FOR WAKE WORD · {_wakePhrase}" : "LISTENING · WAITING FOR SPEECH");
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        if (_engine is not null)
        {
            _engine.SpeechRecognized -= OnSpeechRecognized;
            _engine.RecognizeCompleted -= OnRecognizeCompleted;
            _engine.AudioStateChanged -= OnAudioStateChanged;
            _engine.Dispose();
            _engine = null;
        }
        _commandWindowTimer?.Dispose();
        _commandWindowTimer = null;
        _disposed = true;
    }
}
