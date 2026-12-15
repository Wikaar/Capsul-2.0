using System.Text.Json;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Vosk;

namespace Capsule.Voice;

/// <summary>Captures microphone audio through WASAPI and recognizes speech locally with Vosk.</summary>
public sealed class WindowsSpeechInputService : IDisposable
{
    private const int TargetSampleRate = 16_000;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly IReadOnlyDictionary<string, (string ModelName, string Url)> Models =
        new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["ru-RU"] = ("vosk-model-small-ru-0.22", "https://alphacephei.com/vosk/models/vosk-model-small-ru-0.22.zip"),
            ["en-US"] = ("vosk-model-small-en-us-0.15", "https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip")
        };

    public static IReadOnlyList<string> SupportedCultures { get; } = Array.AsReadOnly(new[] { "ru-RU", "en-US" });

    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly object _recognizerLock = new();
    private Model? _model;
    private string? _loadedModelCulture;
    private VoskRecognizer? _recognizer;
    private IDisposable? _microphone;
    private WasapiCapture? _capture;
    private Channel<byte[]>? _audioQueue;
    private Task? _consumer;
    private CancellationTokenSource? _commandWindow;
    private string? _wakePhrase;
    private string _cultureName = "ru-RU";
    private CancellationTokenSource? _consumerCancellation;
    private volatile bool _wakeMode;
    private volatile bool _awaitingCommand;
    private volatile bool _disposed;
    private volatile bool _running;
    private long _captureStartedAt;
    private int _audioSignalState;
    private long _lastWakePreviewAt;

    public event Action<string>? TextRecognized;
    public event Action<string>? StatusChanged;
    public event Action? WakeWordDetected;
    /// <summary>A command spoken after the wake phrase (wake mode only). Dictation uses <see cref="TextRecognized"/>.</summary>
    public event Action<string>? WakeCommandRecognized;

    public bool IsListening => _running;
    public bool IsWakeWordMode => _running && _wakeMode;
    public bool IsAwaitingCommand => _awaitingCommand;
    public IReadOnlyList<string> AvailableCultures => SupportedCultures;

    public async Task InitializeAsync(string? cultureName = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var requestedCulture = ResolveCulture(cultureName ?? _cultureName);
            if (_running && !_cultureName.Equals(requestedCulture, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Stop microphone capture before changing the Vosk language.");
            await EnsureModelAsync(requestedCulture, cancellationToken);
        }
        finally { _lifecycle.Release(); }
    }

    public Task StartAsync(string? cultureName = null, CancellationToken cancellationToken = default) =>
        StartCoreAsync(cultureName, wakePhrase: null, cancellationToken);

    public Task StartWakeWordAsync(string? cultureName, string wakePhrase, CancellationToken cancellationToken = default)
    {
        var phrase = ValidateWakePhrase(wakePhrase);
        return StartCoreAsync(cultureName, phrase, cancellationToken);
    }

    public static string ValidateWakePhrase(string wakePhrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wakePhrase);
        var phrase = wakePhrase.Trim();
        if (phrase.Length > 64) throw new ArgumentOutOfRangeException(nameof(wakePhrase), "Wake phrase must be 64 characters or shorter.");
        return phrase;
    }

    public static IReadOnlyList<string> GetWakePhraseAlternatives(string wakePhrase, string? cultureName)
    {
        var phrase = ValidateWakePhrase(wakePhrase);
        var alternatives = new List<string> { phrase };
        if (cultureName?.StartsWith("ru", StringComparison.OrdinalIgnoreCase) == true)
        {
            var normalized = Normalize(phrase).Replace(" ", "", StringComparison.Ordinal);
            if (normalized is "capsule" or "capsul") alternatives.Add("капсула");
            var transliterated = TransliterateRussian(phrase);
            if (!string.IsNullOrWhiteSpace(transliterated) &&
                !alternatives.Contains(transliterated, StringComparer.OrdinalIgnoreCase))
                alternatives.Add(transliterated);
        }
        else if (cultureName?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true)
        {
            // The English model only outputs Latin words, so a Cyrillic name ("Капсула") needs a Latin form.
            var normalized = Normalize(phrase).Replace(" ", "", StringComparison.Ordinal).Replace('ё', 'е');
            if (normalized is "капсула" or "капсул") alternatives.Add("capsule");
            var transliterated = TransliterateToLatin(phrase);
            if (!string.IsNullOrWhiteSpace(transliterated) &&
                !alternatives.Contains(transliterated, StringComparer.OrdinalIgnoreCase))
                alternatives.Add(transliterated);
        }
        return alternatives.AsReadOnly();
    }

    private static string TransliterateToLatin(string phrase)
    {
        var map = new Dictionary<char, string>
        {
            ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "yo",
            ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m",
            ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u",
            ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sch", ['ъ'] = "",
            ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya"
        };
        var result = new System.Text.StringBuilder(phrase.Length * 2);
        foreach (var character in phrase.ToLowerInvariant())
            result.Append(map.TryGetValue(character, out var replacement) ? replacement : character.ToString());
        return result.ToString();
    }

    private static string TransliterateRussian(string phrase)
    {
        var map = new Dictionary<char, string>
        {
            ['a'] = "а", ['b'] = "б", ['c'] = "к", ['d'] = "д", ['e'] = "е", ['f'] = "ф",
            ['g'] = "г", ['h'] = "х", ['i'] = "и", ['j'] = "дж", ['k'] = "к", ['l'] = "л",
            ['m'] = "м", ['n'] = "н", ['o'] = "о", ['p'] = "п", ['q'] = "к", ['r'] = "р",
            ['s'] = "с", ['t'] = "т", ['u'] = "у", ['v'] = "в", ['w'] = "в", ['x'] = "кс",
            ['y'] = "й", ['z'] = "з"
        };
        var result = new System.Text.StringBuilder(phrase.Length * 2);
        foreach (var character in phrase.ToLowerInvariant())
            result.Append(map.TryGetValue(character, out var replacement) ? replacement : character.ToString());
        return result.ToString();
    }

    private async Task StartCoreAsync(string? cultureName, string? wakePhrase, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_running) return;
            _cultureName = ResolveCulture(cultureName ?? _cultureName);
            await EnsureModelAsync(_cultureName, cancellationToken);
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            _microphone = Capsule.Core.MicrophoneCoordinator.Shared.Acquire("Desktop Vosk");
            _wakeMode = wakePhrase is not null;
            _wakePhrase = wakePhrase;
            _awaitingCommand = false;
            _recognizer = CreateRecognizer(wakeOnly: _wakeMode);
            _audioQueue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(32)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest
            });
            _consumerCancellation = new CancellationTokenSource();
            _consumer = ConsumeAudioAsync(_audioQueue.Reader, _consumerCancellation.Token);

            _capture = new WasapiCapture();
            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
            try
            {
                Interlocked.Exchange(ref _captureStartedAt, Environment.TickCount64);
                Interlocked.Exchange(ref _audioSignalState, 0);
                _capture.StartRecording();
                _running = true;
                StatusChanged?.Invoke(_wakeMode
                    ? $"WAKE WORD ACTIVE · {_wakePhrase} · VOSK {_cultureName}"
                    : $"LISTENING · VOSK {_cultureName}");
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new UnauthorizedAccessException("Capsule cannot access the microphone. Allow microphone access for desktop apps in Windows Privacy settings.", ex);
            }
        }
        catch
        {
            _running = false;
            await CleanupCaptureAsync();
            throw;
        }
        finally { _lifecycle.Release(); }
    }

    private async Task EnsureModelAsync(string cultureName, CancellationToken cancellationToken)
    {
        if (_model is not null && _loadedModelCulture?.Equals(cultureName, StringComparison.OrdinalIgnoreCase) == true) return;
        if (!Models.ContainsKey(cultureName))
            throw new NotSupportedException($"Vosk model is not configured for {cultureName}. Supported: {string.Join(", ", Models.Keys)}.");

        _model?.Dispose();
        _model = null;
        var modelPath = Environment.GetEnvironmentVariable("CAPSULE_VOSK_MODEL_PATH");
        if (string.IsNullOrWhiteSpace(modelPath))
            modelPath = await EnsureCachedModelAsync(cultureName, cancellationToken, text => StatusChanged?.Invoke(text));
        if (!Directory.Exists(modelPath))
            throw new DirectoryNotFoundException($"Vosk model folder was not found: {modelPath}");

        StatusChanged?.Invoke($"LOADING VOSK MODEL · {cultureName}");
        var loaded = await Task.Run(() => new Model(modelPath), cancellationToken);
        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            loaded.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw new ObjectDisposedException(nameof(WindowsSpeechInputService));
        }
        _model = loaded;
        _loadedModelCulture = cultureName;
        _cultureName = cultureName;
    }

    private static readonly SemaphoreSlim ModelInstall = new(1, 1);

    public static string CachedModelPath(string culture) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Capsule", "Models", Models[culture].ModelName);

    public static async Task<string> EnsureCachedModelAsync(string culture, CancellationToken token, Action<string>? report = null)
    {
        var (modelName, url) = Models[culture];
        string target = CachedModelPath(culture);
        string staging = target + "." + Guid.NewGuid().ToString("N");
        await ModelInstall.WaitAsync(token);
        try
        {
            if (Directory.Exists(Path.Combine(target, "conf"))) return target;
            Directory.CreateDirectory(staging);
            string archive = Path.Combine(staging, "model.zip");
            report?.Invoke($"DOWNLOADING VOSK MODEL · {modelName}");
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (var output = File.Create(archive))
                await response.Content.CopyToAsync(output, token).ConfigureAwait(false);
            report?.Invoke("EXTRACTING VOSK SPEECH MODEL");
            await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(archive, staging), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            string extracted = Path.Combine(staging, modelName);
            if (!Directory.Exists(Path.Combine(extracted, "conf")) || !File.Exists(Path.Combine(extracted, "am", "final.mdl")))
                throw new InvalidDataException("Incomplete Vosk model.");
            Directory.Move(extracted, target);
            return target;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            finally { ModelInstall.Release(); }
        }
    }

    private VoskRecognizer CreateRecognizer(bool wakeOnly)
    {
        var model = _model ?? throw new InvalidOperationException("Vosk model is not initialized.");

        // Keep one unrestricted recognizer running while waiting for the phrase. A phrase-only
        // grammar misses the command when the user says it immediately after the wake word.
        var recognizer = new VoskRecognizer(model, TargetSampleRate);
        recognizer.SetWords(true);
        return recognizer;
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs args)
    {
        if (!_running || args.BytesRecorded <= 0 || _capture is null || _audioQueue is null) return;
        try
        {
            var pcm = ConvertToPcm16Mono(args.Buffer, args.BytesRecorded, _capture.WaveFormat);
            if (pcm.Length > 0)
            {
                ReportAudioSignal(pcm);
                _audioQueue.Writer.TryWrite(pcm);
            }
        }
        catch (Exception ex) { StatusChanged?.Invoke($"AUDIO CAPTURE ERROR · {ex.Message}"); }
    }

    private void ReportAudioSignal(byte[] pcm)
    {
        var peak = 0;
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var sample = Math.Abs((int)(short)(pcm[i] | pcm[i + 1] << 8));
            if (sample > peak) peak = sample;
            if (peak >= 512) break;
        }

        if (peak >= 512)
        {
            if (Interlocked.Exchange(ref _audioSignalState, 1) != 1)
                StatusChanged?.Invoke("MICROPHONE SIGNAL DETECTED");
        }
        else if (Environment.TickCount64 - Interlocked.Read(ref _captureStartedAt) >= 5000 &&
                 Interlocked.CompareExchange(ref _audioSignalState, -1, 0) == 0)
        {
            StatusChanged?.Invoke("NO MICROPHONE SIGNAL · CHECK WINDOWS INPUT DEVICE");
        }
    }

    private async Task ConsumeAudioAsync(ChannelReader<byte[]> reader, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var pcm in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!_running || _recognizer is null) continue;
                lock (_recognizerLock)
                {
                    if (!_recognizer.AcceptWaveform(pcm, pcm.Length))
                    {
                        if (_wakeMode && !_awaitingCommand)
                        {
                            var partial = ReadText(_recognizer.PartialResult());
                            if (partial.Length > 0 && IsWakePhrase(partial))
                            {
                                ActivateWakeWord();
                            }
                            else if (partial.Length > 0 &&
                                     Environment.TickCount64 - Interlocked.Read(ref _lastWakePreviewAt) >= 500)
                            {
                                Interlocked.Exchange(ref _lastWakePreviewAt, Environment.TickCount64);
                                StatusChanged?.Invoke($"WAKE HEARD · {partial}");
                            }
                        }
                        continue;
                    }

                    var text = ReadText(_recognizer.Result());
                    if (text.Length == 0) continue;

                    if (_wakeMode && !_awaitingCommand)
                    {
                        if (!IsWakePhrase(text))
                        {
                            StatusChanged?.Invoke($"WAKE HEARD · {text}");
                            continue;
                        }

                        ActivateWakeWord();
                    }

                    if (_wakeMode)
                    {
                        text = RemoveWakePhrase(text, _wakePhrase ?? "", _cultureName);
                        if (text.Length == 0)
                        {
                            ArmCommandWindow();
                            continue;
                        }
                    }

                    if (_wakeMode)
                    {
                        // One command per activation: the next command needs the name again.
                        _awaitingCommand = false;
                        _commandWindow?.Cancel();
                        _recognizer.Reset();
                        WakeCommandRecognized?.Invoke(text);
                    }
                    else
                    {
                        TextRecognized?.Invoke(text);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { StatusChanged?.Invoke($"VOSK ERROR · {ex.Message}"); }
    }

    private void ActivateWakeWord()
    {
        if (_awaitingCommand) return;
        _awaitingCommand = true;
        ArmCommandWindow();
        StatusChanged?.Invoke("WAKE WORD DETECTED · SPEAK YOUR COMMAND");
        WakeWordDetected?.Invoke();
    }

    public static string RemoveWakePhrase(string recognizedText, string wakePhrase, string? cultureName)
    {
        var tokens = recognizedText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!TryFindWakePhrase(tokens, wakePhrase, cultureName, out var start, out var length))
            return recognizedText.Trim();
        var remaining = tokens.Take(start).Concat(tokens.Skip(start + length));
        return string.Join(' ', remaining).Trim(WakeTrimCharacters);
    }

    /// <summary>
    /// True when the recognized text contains the wake phrase, tolerating the small spelling
    /// and inflection differences Vosk produces ("капсулу", "капсуле", "кап сула").
    /// </summary>
    public static bool ContainsWakePhrase(string recognizedText, string wakePhrase, string? cultureName) =>
        TryFindWakePhrase(recognizedText.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            wakePhrase, cultureName, out _, out _);

    private static readonly char[] WakeTrimCharacters = { ' ', ',', '.', '!', '?', ':', ';', '—', '-', '…', '"', '«', '»' };

    private static bool TryFindWakePhrase(IReadOnlyList<string> tokens, string wakePhrase, string? cultureName,
        out int start, out int length)
    {
        start = -1;
        length = 0;
        if (tokens.Count == 0 || string.IsNullOrWhiteSpace(wakePhrase)) return false;
        var words = tokens.Select(NormalizeWord).ToArray();
        foreach (var alternative in GetWakePhraseAlternatives(wakePhrase, cultureName))
        {
            var phraseWords = alternative.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(NormalizeWord).Where(word => word.Length > 0).ToArray();
            if (phraseWords.Length == 0) continue;
            var joinedPhrase = string.Concat(phraseWords);
            for (var i = 0; i < words.Length; i++)
            {
                // Word by word: "капсула" ~ "капсулу".
                if (i + phraseWords.Length <= words.Length &&
                    phraseWords.Select((word, offset) => IsSimilarWord(words[i + offset], word)).All(match => match))
                {
                    start = i;
                    length = phraseWords.Length;
                    return true;
                }

                // The recognizer may split or join words: "кап сула" ~ "капсула".
                var joined = "";
                for (var count = 1; count <= 3 && i + count <= words.Length; count++)
                {
                    joined += words[i + count - 1];
                    if ((count > 1 || phraseWords.Length > 1) && IsSimilarWord(joined, joinedPhrase))
                    {
                        start = i;
                        length = count;
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private static string NormalizeWord(string word) =>
        new string(word.ToLowerInvariant().Replace('ё', 'е').Where(char.IsLetterOrDigit).ToArray());

    private static bool IsSimilarWord(string heard, string expected)
    {
        if (heard.Length == 0 || expected.Length == 0) return false;
        if (heard == expected) return true;
        var allowed = expected.Length >= 7 ? 2 : expected.Length >= 4 ? 1 : 0;
        if (allowed == 0 || Math.Abs(heard.Length - expected.Length) > allowed) return false;
        // Require the same beginning so different words that merely sound alike do not wake the assistant.
        if (heard[0] != expected[0]) return false;
        return LevenshteinDistance(heard, expected) <= allowed;
    }

    private static int LevenshteinDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }

    private bool IsWakePhrase(string text) => ContainsWakePhrase(text, _wakePhrase ?? "", _cultureName);

    private void ArmCommandWindow()
    {
        _commandWindow?.Cancel();
        _commandWindow?.Dispose();
        _commandWindow = new CancellationTokenSource();
        var token = _commandWindow.Token;
        _ = Task.Delay(TimeSpan.FromSeconds(12), token).ContinueWith(task =>
        {
            if (task.IsCanceled || !_running || !_wakeMode) return;
            lock (_recognizerLock)
            {
                _awaitingCommand = false;
                _recognizer?.Reset();
            }
            StatusChanged?.Invoke($"WAITING FOR WAKE WORD · {_wakePhrase}");
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public async Task StopAsync()
    {
        if (_disposed) return;
        await _lifecycle.WaitAsync();
        try
        {
            if (!_running && _capture is null) return;
            _running = false;
            await CleanupCaptureAsync();
            StatusChanged?.Invoke("MICROPHONE OFF");
        }
        finally { _lifecycle.Release(); }
    }

    private void ReleaseDevice()
    {
        var capture = _capture;
        _capture = null;
        try
        {
            if (capture == null) return;
            capture.DataAvailable -= OnDataAvailable;
            capture.RecordingStopped -= OnRecordingStopped;
            try { capture.StopRecording(); }
            finally { capture.Dispose(); }
        }
        catch (Exception ex) { StatusChanged?.Invoke($"AUDIO RELEASE ERROR · {ex.GetType().Name}"); }
        finally { Interlocked.Exchange(ref _microphone, null)?.Dispose(); }
    }

    private async Task CleanupCaptureAsync()
    {
        ReleaseDevice();
        _commandWindow?.Cancel();
        _commandWindow?.Dispose();
        _commandWindow = null;
        _audioQueue?.Writer.TryComplete();
        if (_consumer is not null)
        {
            try { await _consumer; } catch (OperationCanceledException) { }
            _consumer = null;
        }
        _consumerCancellation?.Dispose();
        _consumerCancellation = null;
        _audioQueue = null;
        _recognizer?.Dispose();
        _recognizer = null;
    }

    private async void OnRecordingStopped(object? sender, StoppedEventArgs args)
    {
        await _lifecycle.WaitAsync();
        try
        {
            if (_disposed || !ReferenceEquals(sender, _capture)) return;
            _running = false;
            await CleanupCaptureAsync();
            StatusChanged?.Invoke(args.Exception is null ? "MICROPHONE OFF" : "AUDIO CAPTURE ERROR");
        }
        catch (Exception ex) { StatusChanged?.Invoke($"AUDIO ERROR · {ex.GetType().Name}"); }
        finally { _lifecycle.Release(); }
    }

    private static byte[] ConvertToPcm16Mono(byte[] input, int bytesRecorded, WaveFormat format)
    {
        var encoding = format.Encoding;
        if (format is WaveFormatExtensible extensible && encoding == WaveFormatEncoding.Extensible)
        {
            if (extensible.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71")) encoding = WaveFormatEncoding.IeeeFloat;
            else if (extensible.SubFormat == new Guid("00000001-0000-0010-8000-00aa00389b71")) encoding = WaveFormatEncoding.Pcm;
        }
        if (encoding is not (WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Pcm))
            throw new NotSupportedException($"Unsupported WASAPI format: {format.Encoding}.");
        var bytesPerSample = (format.BitsPerSample + 7) / 8;
        if (format.Channels <= 0 || format.SampleRate <= 0 || format.BlockAlign < format.Channels * bytesPerSample)
            throw new NotSupportedException("The WASAPI microphone returned an invalid audio format.");
        if (encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample != 32)
            throw new NotSupportedException($"Unsupported WASAPI floating-point sample size: {format.BitsPerSample} bit.");
        if (encoding == WaveFormatEncoding.Pcm && format.BitsPerSample is not (8 or 16 or 24 or 32))
            throw new NotSupportedException($"Unsupported WASAPI PCM sample size: {format.BitsPerSample} bit.");
        var frames = bytesRecorded / format.BlockAlign;
        if (frames == 0) return Array.Empty<byte>();
        var outputFrames = Math.Max(1, frames * TargetSampleRate / format.SampleRate);
        var output = new byte[outputFrames * 2];
        for (var i = 0; i < outputFrames; i++)
        {
            var sourcePosition = (double)i * format.SampleRate / TargetSampleRate;
            var firstFrame = Math.Min((int)sourcePosition, frames - 1);
            var secondFrame = Math.Min(firstFrame + 1, frames - 1);
            var fraction = sourcePosition - firstFrame;
            var first = ReadMonoFrame(input, firstFrame, format, bytesPerSample, encoding);
            var second = ReadMonoFrame(input, secondFrame, format, bytesPerSample, encoding);
            var sample = (short)Math.Clamp((first + (second - first) * fraction) * short.MaxValue, short.MinValue, short.MaxValue);
            output[i * 2] = (byte)(sample & 0xff);
            output[i * 2 + 1] = (byte)((sample >> 8) & 0xff);
        }
        return output;
    }

    private static double ReadMonoFrame(byte[] input, int frame, WaveFormat format, int bytesPerSample, WaveFormatEncoding encoding)
    {
        double sum = 0;
        for (var channel = 0; channel < format.Channels; channel++)
        {
            var offset = frame * format.BlockAlign + channel * bytesPerSample;
            if (encoding == WaveFormatEncoding.IeeeFloat)
            {
                var sample = BitConverter.ToSingle(input, offset);
                sum += float.IsFinite(sample) ? Math.Clamp(sample, -1f, 1f) : 0f;
            }
            else if (format.BitsPerSample == 8)
                sum += (input[offset] - 128) / 128d;
            else if (format.BitsPerSample == 16)
                sum += BitConverter.ToInt16(input, offset) / 32768d;
            else if (format.BitsPerSample == 24)
            {
                var value = input[offset] | input[offset + 1] << 8 | input[offset + 2] << 16;
                if ((value & 0x800000) != 0) value |= unchecked((int)0xff000000);
                sum += value / 8388608d;
            }
            else
                sum += BitConverter.ToInt32(input, offset) / 2147483648d;
        }
        return sum / format.Channels;
    }

    private static string ReadText(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("text", out var text)) return text.GetString()?.Trim() ?? "";
        if (root.TryGetProperty("partial", out var partial)) return partial.GetString()?.Trim() ?? "";
        return "";
    }

    private static string Normalize(string value) => string.Join(' ', value.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string ResolveCulture(string requested) =>
        Models.ContainsKey(requested) ? requested : Models.ContainsKey("ru-RU") ? "ru-RU" : "en-US";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _running = false;
        _commandWindow?.Cancel();
        _commandWindow?.Dispose();
        _commandWindow = null;
        ReleaseDevice();
        _audioQueue?.Writer.TryComplete();
        var consumer = _consumer;
        try { consumer?.GetAwaiter().GetResult(); } catch { }
        _consumer = null;
        _consumerCancellation?.Dispose();
        _consumerCancellation = null;
        _recognizer?.Dispose();
        _recognizer = null;
        _model?.Dispose();
        _model = null;
        _loadedModelCulture = null;
    }
}

