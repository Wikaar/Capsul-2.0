using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Capsule.Voice;

public sealed record GeminiLiveToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>Raw WebSocket client for Google's bidirectional Gemini Live API.</summary>
public sealed class GeminiLiveSession : IAsyncDisposable
{
    private const string Endpoint = "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";
    private readonly ClientWebSocket _socket = new();
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _receiveTask;
    private readonly TaskCompletionSource _setup = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _disposed;
    private bool _intentionalClose;

    public event Action<string>? InputTranscriptReceived;
    public event Action<string>? OutputTranscriptReceived;
    public event Action<byte[]>? AudioReceived;
    public event Action<string>? ErrorReceived;
    public event Action<string>? ConnectionClosed;
    public event Action? TurnCompleted;
    public event Action? ResponseInterrupted;
    public event Action<GeminiLiveToolCall>? ToolCallReceived;

    public bool IsConnected => _socket.State == WebSocketState.Open;

    public async Task ConnectAsync(string apiKey, string model = "models/gemini-4-live",
        string systemInstruction = "You are Capsule, a helpful desktop AI assistant. Reply in the user's language.",
        bool enableTools = true,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("GEMINI_API_KEY is not configured.");
        if (IsConnected) return;

        var uri = new Uri($"{Endpoint}?key={Uri.EscapeDataString(apiKey.Trim())}");
        await _socket.ConnectAsync(uri, cancellationToken);

        var setup = new
        {
            setup = new
            {
                model = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? model : $"models/{model}",
                generationConfig = new { responseModalities = new[] { "AUDIO" } },
                systemInstruction = new { parts = new[] { new { text = systemInstruction } } },
                inputAudioTranscription = new { },
                outputAudioTranscription = new { },
                sessionResumption = new { },
                tools = enableTools ? new[]
                {
                    new
                    {
                        functionDeclarations = new object[]
                        {
                            new { name = "get_local_time", description = "Returns the current local date and time on the user's computer.", parameters = new { type = "OBJECT", properties = new { } } },
                            new { name = "get_system_status", description = "Returns CPU, physical RAM and supported GPU utilization, temperature and VRAM telemetry on the user's computer.", parameters = new { type = "OBJECT", properties = new { } } },
                            new { name = "get_app_info", description = "Returns Capsule application version and runtime information.", parameters = new { type = "OBJECT", properties = new { } } },
                            new { name = "open_application", description = "Open a Windows application, file, or URL using the Windows shell.", parameters = new { type = "OBJECT", properties = new { target = new { type = "STRING", description = "Application name, file path, or URL to open." } }, required = new[] { "target" } } },
                            new { name = "close_application", description = "Request graceful closure of visible Windows application windows by process or window name.", parameters = new { type = "OBJECT", properties = new { name = new { type = "STRING", description = "Application/process/window name to close." } }, required = new[] { "name" } } }
                        }
                    }
                } : null
            }
        };
        await SendJsonAsync(setup, cancellationToken);
        _receiveTask = ReceiveLoopAsync(_lifetime.Token);
        await _setup.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
    }

    public Task SendAudioAsync(ReadOnlyMemory<byte> pcm16Mono16Khz, CancellationToken cancellationToken = default)
    {
        if (!IsConnected) throw new InvalidOperationException("Gemini Live session is not connected.");
        var payload = new
        {
            realtimeInput = new
            {
                audio = new
                {
                    data = Convert.ToBase64String(pcm16Mono16Khz.Span),
                    mimeType = "audio/pcm;rate=16000"
                }
            }
        };
        return SendJsonAsync(payload, cancellationToken);
    }

    public Task SendToolResponseAsync(string id, string name, object result, CancellationToken cancellationToken = default) =>
        SendJsonAsync(new { toolResponse = new { functionResponses = new[] { new { id, name, response = new { result } } } } }, cancellationToken);

    public Task SendTextAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return Task.CompletedTask;
        return SendJsonAsync(new { realtimeInput = new { text } }, cancellationToken);
    }

    private async Task SendJsonAsync<T>(T payload, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        await _sendGate.WaitAsync(cancellationToken);
        try
        {
            if (_socket.State != WebSocketState.Open)
                throw new InvalidOperationException("Gemini Live WebSocket is not open.");
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
        }
        finally { _sendGate.Release(); }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (!cancellationToken.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        var reason = string.IsNullOrWhiteSpace(result.CloseStatusDescription)
                            ? $"Gemini Live closed the connection ({result.CloseStatus})."
                            : result.CloseStatusDescription;
                        _setup.TrySetException(new WebSocketException(reason));
                        if (!_intentionalClose) ConnectionClosed?.Invoke(reason);
                        return;
                    }
                    message.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                using var json = JsonDocument.Parse(message.ToArray());
                var root = json.RootElement;
                if (root.TryGetProperty("setupComplete", out _))
                {
                    _setup.TrySetResult();
                    continue;
                }
                if (root.TryGetProperty("error", out var error))
                {
                    var detail = error.TryGetProperty("message", out var messageNode) ? messageNode.GetString() : error.ToString();
                    var text = detail ?? "Gemini Live returned an unspecified error.";
                    _setup.TrySetException(new InvalidOperationException(text));
                    ErrorReceived?.Invoke(text);
                    continue;
                }
                if (root.TryGetProperty("toolCall", out var toolCall) && toolCall.TryGetProperty("functionCalls", out var calls))
                {
                    foreach (var call in calls.EnumerateArray())
                    {
                        var id = call.TryGetProperty("id", out var idNode) ? idNode.GetString() ?? "" : "";
                        var name = call.TryGetProperty("name", out var nameNode) ? nameNode.GetString() ?? "" : "";
                        var args = call.TryGetProperty("args", out var argsNode) ? argsNode.GetRawText() : "{}";
                        ToolCallReceived?.Invoke(new GeminiLiveToolCall(id, name, args));
                    }
                    continue;
                }
                if (!root.TryGetProperty("serverContent", out var server)) continue;
                if (server.TryGetProperty("interrupted", out var interrupted) && interrupted.ValueKind == JsonValueKind.True)
                    ResponseInterrupted?.Invoke();

                if (server.TryGetProperty("inputTranscription", out var input) &&
                    input.TryGetProperty("text", out var inputText))
                    InputTranscriptReceived?.Invoke(inputText.GetString() ?? "");

                if (server.TryGetProperty("outputTranscription", out var output) &&
                    output.TryGetProperty("text", out var outputText))
                    OutputTranscriptReceived?.Invoke(outputText.GetString() ?? "");

                if (server.TryGetProperty("modelTurn", out var turn) &&
                    turn.TryGetProperty("parts", out var parts))
                {
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("inlineData", out var inline) &&
                            inline.TryGetProperty("data", out var data))
                        {
                            var encoded = data.GetString();
                            if (!string.IsNullOrEmpty(encoded))
                                AudioReceived?.Invoke(Convert.FromBase64String(encoded));
                        }
                    }
                }

                if (server.TryGetProperty("turnComplete", out var complete) && complete.ValueKind == JsonValueKind.True)
                    TurnCompleted?.Invoke();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _setup.TrySetException(ex);
            if (!_intentionalClose)
            {
                ErrorReceived?.Invoke(ex.Message);
                ConnectionClosed?.Invoke(ex.Message);
            }
        }
    }

    public async Task DisconnectAsync()
    {
        _intentionalClose = true;
        if (_socket.State == WebSocketState.Open)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Capsule closing", timeout.Token);
            }
            catch { }
        }
        _lifetime.Cancel();
        if (_receiveTask is not null)
        {
            try { await _receiveTask; } catch { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await DisconnectAsync();
        _socket.Dispose();
        _sendGate.Dispose();
        _lifetime.Dispose();
    }
}