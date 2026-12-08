using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Capsule.Core;

namespace Capsule.AI;

/// <summary>
/// Official Codex App Server bridge. Authentication stays inside Codex; Capsule never reads
/// or exports OAuth tokens. The app-server owns the browser callback and credential refresh.
/// </summary>
public sealed class CodexAppServerProvider : IChatProvider, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private Process? _process;
    private StreamWriter? _stdin;
    private Task? _stdoutTask;
    private Task<string>? _stderrTask;
    private int _nextId;
    private string? _threadId;
    private string? _activeTurnId;
    private TaskCompletionSource<bool>? _loginCompletion;
    private TaskCompletionSource<string>? _turnCompletion;
    private readonly StringBuilder _turnText = new();
    private bool _initialized;
    private bool _disposed;

    public string Name => "OpenAI Codex (ChatGPT sign-in)";
    public event Action<string>? StatusChanged;
    public event Action<string>? TextDeltaReceived;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_process is { HasExited: false } && _initialized) return;
            await StopProcessAsync();

            var start = CreateStartInfo();
            _process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Codex App Server. Install the Codex CLI first.");
            _stdin = _process.StandardInput;
            _stdoutTask = ReadOutputAsync(_process, CancellationToken.None);
            _stderrTask = _process.StandardError.ReadToEndAsync();

            var initialized = await SendRequestAsync("initialize", new
            {
                clientInfo = new { name = "capsule_desktop", title = "Capsule 2.0", version = "2.0.0" }
            }, cancellationToken);
            _ = initialized;
            await SendNotificationAsync("initialized", new { }, cancellationToken);
            _initialized = true;
            StatusChanged?.Invoke("CODEX APP SERVER READY");
        }
        finally { _gate.Release(); }
    }

    public async Task<(bool Connected, string Account)> GetAccountStatusAsync(CancellationToken cancellationToken = default)
    {
        await StartAsync(cancellationToken);
        var response = await SendRequestAsync("account/read", new { refreshToken = false }, cancellationToken);
        var account = response["account"];
        if (account is null || account.GetValueKind() == JsonValueKind.Null)
            return (false, "Not signed in");
        var type = account["type"]?.GetValue<string>() ?? "unknown";
        var email = account["email"]?.GetValue<string>();
        var plan = account["planType"]?.GetValue<string>();
        return (type == "chatgpt", string.Join(" · ", new[] { email, plan }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } detail ? detail : type);
    }

    public async Task LoginAsync(CancellationToken cancellationToken = default)
    {
        await StartAsync(cancellationToken);
        _loginCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        StatusChanged?.Invoke("OPENING CHATGPT SIGN-IN");
        var response = await SendRequestAsync("account/login/start", new
        {
            type = "chatgpt",
            useHostedLoginSuccessPage = true,
            appBrand = "chatgpt"
        }, cancellationToken);
        var url = response["authUrl"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var authUri))
            throw new InvalidOperationException("Codex did not return a valid ChatGPT sign-in URL.");
        Process.Start(new ProcessStartInfo(authUri.ToString()) { UseShellExecute = true });
        StatusChanged?.Invoke("WAITING FOR CHATGPT BROWSER SIGN-IN");
        using var registration = cancellationToken.Register(() => _loginCompletion.TrySetCanceled(cancellationToken));
        var success = await _loginCompletion.Task.WaitAsync(TimeSpan.FromMinutes(5), cancellationToken);
        if (!success) throw new InvalidOperationException("ChatGPT sign-in was not completed.");
        var status = await GetAccountStatusAsync(cancellationToken);
        if (!status.Connected) throw new InvalidOperationException("The Codex session was not authenticated as a ChatGPT account.");
        StatusChanged?.Invoke("CODEX CONNECTED · " + status.Account);
    }

    public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        await StartAsync(cancellationToken);
        var account = await GetAccountStatusAsync(cancellationToken);
        if (!account.Connected)
            throw new InvalidOperationException("Connect Codex first using the CONNECT CODEX button.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (string.IsNullOrWhiteSpace(_threadId))
            {
                var thread = await SendRequestAsync("thread/start", new
                {
                    cwd = Environment.CurrentDirectory,
                    approvalPolicy = "never",
                    sandbox = "read-only"
                }, cancellationToken);
                _threadId = thread["thread"]?["id"]?.GetValue<string>()
                    ?? throw new InvalidDataException("Codex did not return a thread ID.");
            }
            else
            {
                await SendRequestAsync("thread/resume", new { threadId = _threadId, excludeTurns = true }, cancellationToken);
            }

            var prompt = BuildPrompt(request);
            _turnText.Clear();
            _turnCompletion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            StatusChanged?.Invoke("CODEX THINKING");
            var started = await SendRequestAsync("turn/start", new
            {
                threadId = _threadId,
                input = new[] { new { type = "text", text = prompt } },
                cwd = Environment.CurrentDirectory,
                approvalPolicy = "never",
                sandbox = "read-only"
            }, cancellationToken);
            _activeTurnId = started["turn"]?["id"]?.GetValue<string>();
            using var registration = cancellationToken.Register(() => _turnCompletion.TrySetCanceled(cancellationToken));
            var finalText = await _turnCompletion.Task.WaitAsync(TimeSpan.FromMinutes(5), cancellationToken);
            StatusChanged?.Invoke("CODEX READY");
            return new ChatResponse(finalText, Name, "Codex", null);
        }
        finally
        {
            _activeTurnId = null;
            _turnCompletion = null;
            _gate.Release();
        }
    }

    private static string BuildPrompt(ChatRequest request)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            sb.AppendLine(request.SystemPrompt).AppendLine();
        foreach (var message in request.Messages.TakeLast(30))
        {
            if (message.Role is "user" or "assistant")
                sb.Append(message.Role == "user" ? "User: " : "Assistant: ").AppendLine(message.Content);
        }
        sb.AppendLine().Append("Respond to the latest user message. Keep the conversation in the user's language.");
        return sb.ToString();
    }

    private async Task<JsonObject> SendRequestAsync(string method, object parameters, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        await WriteMessageAsync(new { method, id, @params = parameters }, cancellationToken);
        try { return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(45), cancellationToken); }
        finally { _pending.TryRemove(id, out _); }
    }

    private Task SendNotificationAsync(string method, object parameters, CancellationToken cancellationToken) =>
        WriteMessageAsync(new { method, @params = parameters }, cancellationToken);

    private async Task WriteMessageAsync(object message, CancellationToken cancellationToken)
    {
        var writer = _stdin ?? throw new InvalidOperationException("Codex App Server is not running.");
        await writer.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), cancellationToken);
        await writer.FlushAsync(cancellationToken);
    }

    private async Task ReadOutputAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(cancellationToken);
                if (line is null)
                {
                    var stderr = _stderrTask is null ? "" : await _stderrTask;
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr)
                        ? "Codex App Server closed its output unexpectedly. Verify that the Codex CLI is installed and available on PATH."
                        : stderr.Trim());
                }
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonObject message;
                try { message = JsonNode.Parse(line)?.AsObject() ?? new JsonObject(); }
                catch { continue; }

                if (message["id"] is JsonNode idNode && _pending.TryGetValue(idNode.GetValue<int>(), out var pending))
                {
                    if (message["error"] is JsonNode error)
                        pending.TrySetException(new InvalidOperationException(error["message"]?.GetValue<string>() ?? error.ToJsonString()));
                    else
                        pending.TrySetResult(message["result"]?.DeepClone()?.AsObject() ?? new JsonObject());
                }

                var method = message["method"]?.GetValue<string>();
                var parameters = message["params"] as JsonObject;
                if (method == "account/login/completed")
                    _loginCompletion?.TrySetResult(parameters?["success"]?.GetValue<bool>() == true);
                else if (method == "item/agentMessage/delta" && parameters?["delta"] is JsonNode deltaNode)
                {
                    var delta = deltaNode.GetValue<string>();
                    _turnText.Append(delta);
                    TextDeltaReceived?.Invoke(delta);
                }
                else if (method == "item/completed")
                {
                    var item = parameters?["item"] as JsonObject;
                    if (item?["type"]?.GetValue<string>() == "agentMessage" && item["text"] is JsonNode textNode)
                    {
                        _turnText.Clear();
                        _turnText.Append(textNode.GetValue<string>());
                    }
                }
                else if (method == "turn/completed")
                {
                    var turn = parameters?["turn"] as JsonObject;
                    var status = turn?["status"]?.GetValue<string>();
                    if (status == "completed" && _turnText.Length > 0)
                        _turnCompletion?.TrySetResult(_turnText.ToString());
                    else
                        _turnCompletion?.TrySetException(new InvalidOperationException(turn?["error"]?["message"]?.GetValue<string>() ?? $"Codex turn ended with status: {status ?? "unknown"}."));
                }
            }
        }
        catch (Exception ex)
        {
            foreach (var pending in _pending.Values) pending.TrySetException(ex);
            _loginCompletion?.TrySetException(ex);
            _turnCompletion?.TrySetException(ex);
        }
    }

    internal static ProcessStartInfo CreateStartInfo()
    {
        var info = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            CreateNoWindow = true
        };
        info.ArgumentList.Add("/d");
        info.ArgumentList.Add("/s");
        info.ArgumentList.Add("/c");
        info.ArgumentList.Add("codex app-server");
        return info;
    }

    private async Task StopProcessAsync()
    {
        if (_process is null) return;
        try
        {
            if (!_process.HasExited)
            {
                _stdin?.Close();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await _process.WaitForExitAsync(timeout.Token);
            }
        }
        catch { try { _process.Kill(true); } catch { } }
        _process.Dispose();
        _process = null;
        _stdin = null;
        _initialized = false;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(CodexAppServerProvider));
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _gate.WaitAsync();
        try { await StopProcessAsync(); }
        finally { _gate.Release(); _gate.Dispose(); }
    }
}

