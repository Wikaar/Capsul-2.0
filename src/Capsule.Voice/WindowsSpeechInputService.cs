using System.Globalization;
using System.Speech.Recognition;

namespace Capsule.Voice;

/// <summary>
/// Offline Windows speech-to-text adapter using installed Windows Speech recognizers.
/// Requires a matching Windows speech language pack.
/// </summary>
public sealed class WindowsSpeechInputService : IDisposable
{
    private SpeechRecognitionEngine? _engine;
    private bool _disposed;

    public event EventHandler<string>? TextRecognized;
    public event EventHandler<string>? StatusChanged;

    public bool IsListening { get; private set; }

    public IReadOnlyList<string> AvailableCultures =>
        SpeechRecognitionEngine.InstalledRecognizers()
            .Select(x => x.Culture.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x)
            .ToArray();

    public void Start(string? cultureName = null)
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
        }

        selected ??= recognizers.FirstOrDefault(x => x.Culture.Name.Equals("ru-RU", StringComparison.OrdinalIgnoreCase))
                     ?? recognizers.FirstOrDefault(x => x.Culture.Name.Equals(CultureInfo.CurrentUICulture.Name, StringComparison.OrdinalIgnoreCase))
                     ?? recognizers[0];

        _engine = new SpeechRecognitionEngine(selected);
        _engine.LoadGrammar(new DictationGrammar());
        _engine.SetInputToDefaultAudioDevice();
        _engine.SpeechRecognized += OnSpeechRecognized;
        _engine.RecognizeCompleted += OnRecognizeCompleted;
        _engine.AudioStateChanged += OnAudioStateChanged;
        _engine.RecognizeAsync(RecognizeMode.Multiple);
        IsListening = true;
        StatusChanged?.Invoke(this, $"LISTENING · {selected.Culture.Name}");
    }

    public void Stop()
    {
        if (!IsListening) return;
        try { _engine?.RecognizeAsyncCancel(); } catch (InvalidOperationException) { }
        IsListening = false;
        StatusChanged?.Invoke(this, "MICROPHONE OFF");
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (e.Result.Confidence >= 0.55 && !string.IsNullOrWhiteSpace(e.Result.Text))
            TextRecognized?.Invoke(this, e.Result.Text.Trim());
    }

    private void OnRecognizeCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        IsListening = false;
        if (e.Error is not null) StatusChanged?.Invoke(this, $"SPEECH ERROR · {e.Error.Message}");
    }

    private void OnAudioStateChanged(object? sender, AudioStateChangedEventArgs e)
    {
        if (e.AudioState == AudioState.Silence && IsListening)
            StatusChanged?.Invoke(this, "LISTENING · WAITING FOR SPEECH");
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
        _disposed = true;
    }
}