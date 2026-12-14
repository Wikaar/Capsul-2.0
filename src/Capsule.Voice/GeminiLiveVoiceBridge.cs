using NAudio.Wave;

namespace Capsule.Voice;

/// <summary>Bridges a 16 kHz microphone stream and 24 kHz Gemini Live audio playback.</summary>
public sealed class GeminiLiveVoiceBridge : IAsyncDisposable
{
    private readonly GeminiLiveSession _session = new();
    private readonly WaveInEvent _microphone;
    private readonly WaveOutEvent _speaker = new();
    private readonly BufferedWaveProvider _playback;
    private IDisposable? _lease;
    private bool _disposed;
    private bool _isOutputting;

    public event Action<string>? InputTranscriptReceived;
    public event Action<string>? OutputTranscriptReceived;
    public event Action<string>? StatusChanged;
    public event Action<string>? ErrorReceived;
    public event Action? TurnCompleted;
    public event Action<GeminiLiveToolCall>? ToolCallReceived;

    public bool IsRunning { get; private set; }

    public GeminiLiveVoiceBridge()
    {
        _microphone = new WaveInEvent
        {
            WaveFormat = new WaveFormat(16000, 16, 1),
            BufferMilliseconds = 40,
            NumberOfBuffers = 3
        };
        _playback = new BufferedWaveProvider(new WaveFormat(24000, 16, 1))
        {
            BufferDuration = TimeSpan.FromSeconds(30),
            DiscardOnBufferOverflow = true
        };
        _speaker.Init(_playback);
        _session.InputTranscriptReceived += text => InputTranscriptReceived?.Invoke(text);
        _session.OutputTranscriptReceived += text => OutputTranscriptReceived?.Invoke(text);
        _session.AudioReceived += audio =>
        {
            _playback.AddSamples(audio, 0, audio.Length);
            if (!_isOutputting) StatusChanged?.Invoke("GEMINI LIVE · SPEAKING");
            _isOutputting = true;
        };
        _session.ErrorReceived += error => ErrorReceived?.Invoke(error);
        _session.ConnectionClosed += reason =>
        {
            IsRunning = false;
            try { _microphone.StopRecording(); } catch { }
            try { _speaker.Stop(); } catch { }
            Interlocked.Exchange(ref _lease, null)?.Dispose();
            StatusChanged?.Invoke("GEMINI LIVE · CONNECTION CLOSED");
        };
        _session.ResponseInterrupted += () =>
        {
            _playback.ClearBuffer();
            _isOutputting = false;
            if (IsRunning) StatusChanged?.Invoke("GEMINI LIVE · LISTENING");
        };
        _session.TurnCompleted += () =>
        {
            TurnCompleted?.Invoke();
            _isOutputting = false;
            if (IsRunning) StatusChanged?.Invoke("GEMINI LIVE · LISTENING");
        };
        _session.ToolCallReceived += call => ToolCallReceived?.Invoke(call);
        _microphone.DataAvailable += Microphone_DataAvailable;
        _microphone.RecordingStopped += (_, e) =>
        {
            if (e.Exception is not null) ErrorReceived?.Invoke(e.Exception.Message);
        };
    }

    public async Task StartAsync(string apiKey, string model, string? systemInstruction = null, bool enableTools = true, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRunning) return;

        var lease = Capsule.Core.MicrophoneCoordinator.Shared.Acquire("Gemini Live");
        _lease = lease;
        try
        {
            await ConnectAndRecordAsync(apiKey, model, systemInstruction, enableTools, cancellationToken);
        }
        catch
        {
            try { _microphone.StopRecording(); } catch { }
            try { _speaker.Stop(); } catch { }
            Interlocked.CompareExchange(ref _lease, null, lease);
            lease.Dispose();
            throw;
        }
    }

    private async Task ConnectAndRecordAsync(string apiKey, string model, string? systemInstruction, bool enableTools, CancellationToken cancellationToken)
    {
        StatusChanged?.Invoke("CONNECTING TO GEMINI LIVE");
        await _session.ConnectAsync(apiKey, model, systemInstruction ?? "You are Capsule, a helpful desktop AI assistant. Reply in the user's language.", enableTools, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_lease == null) throw new OperationCanceledException();
        _speaker.Play();
        _microphone.StartRecording();
        IsRunning = true;
        StatusChanged?.Invoke("GEMINI LIVE · LISTENING");
    }

    private async void Microphone_DataAvailable(object? sender, WaveInEventArgs e)
    {
        if (!IsRunning || e.BytesRecorded <= 0) return;
        var chunk = new byte[e.BytesRecorded];
        Buffer.BlockCopy(e.Buffer, 0, chunk, 0, e.BytesRecorded);
        try { await _session.SendAudioAsync(chunk); }
        catch (Exception ex) { ErrorReceived?.Invoke(ex.Message); }
    }

    public Task SendToolResponseAsync(GeminiLiveToolCall call, object result, CancellationToken cancellationToken = default) =>
        _session.SendToolResponseAsync(call.Id, call.Name, result, cancellationToken);

    public async Task StopAsync()
    {
        if (_lease == null) return;
        IsRunning = false;
        try { _microphone.StopRecording(); } catch { }
        try { _speaker.Stop(); } catch { }
        Interlocked.Exchange(ref _lease, null)?.Dispose();
        await _session.DisconnectAsync();
        StatusChanged?.Invoke("GEMINI LIVE · DISCONNECTED");
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await StopAsync();
        _microphone.DataAvailable -= Microphone_DataAvailable;
        _microphone.Dispose();
        _speaker.Dispose();
        await _session.DisposeAsync();
    }
}