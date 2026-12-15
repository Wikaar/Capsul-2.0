#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Capsule.Core;

namespace Capsule.AI;

public enum GeminiCliModelTier
{
    Flash,
    Pro
}

public sealed record GeminiCliOptions
{
    public string ExecutableName { get; init; } = "gemini";
    public string FlashModelId { get; init; } = "gemini-2.5-flash";
    public string ProModelId { get; init; } = "gemini-2.5-pro";
    public GeminiCliModelTier DefaultTier { get; init; } = GeminiCliModelTier.Flash;
    public string WorkingDirectory { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Wikaar", "Capsule", "GeminiCliSession");
    public string? SystemInstruction { get; init; }
    public IReadOnlyList<string> ExtraArguments { get; init; } = new[] { "--approval-mode", "plan" };
}

public sealed record GeminiStreamChunk(
    string TextDelta,
    bool IsFinal = false,
    string? SessionId = null,
    string? ActiveToolName = null,
    int? InputTokens = null,
    int? OutputTokens = null);

public sealed record GeminiCompletionResult(
    string Text,
    string? SessionId,
    string ModelId,
    int InputTokens,
    int OutputTokens);

/// <summary>
/// Gemini CLI adapter for Capsule. Authentication is owned by Gemini CLI; Capsule does not
/// read or persist Google credentials. CLI sessions are resumed for subsequent turns.
/// </summary>
public sealed class GeminiCliProvider : IChatProvider, IDisposable
{
    private readonly GeminiCliOptions _options;
    private readonly SemaphoreSlim _turnLock = new(1, 1);
    private string? _currentSessionId;
    private bool _disposed;

    public string Name => "Gemini CLI";
    public string? CurrentSessionId => _currentSessionId;

    public GeminiCliProvider(GeminiCliOptions? options = null, string? existingSessionId = null)
    {
        _options = options ?? new GeminiCliOptions();
        _currentSessionId = string.IsNullOrWhiteSpace(existingSessionId) ? null : existingSessionId.Trim();
    }

    public void ResetSession() => _currentSessionId = null;

    public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!string.IsNullOrWhiteSpace(_currentSessionId))
        {
            try
            {
                var resumed = await SendMessageAsync(BuildLatestUserPrompt(request), _options.DefaultTier, cancellationToken: cancellationToken).ConfigureAwait(false);
                return new ChatResponse(resumed.Text, Name, resumed.ModelId);
            }
            catch (InvalidOperationException) when (!cancellationToken.IsCancellationRequested)
            {
                // The saved CLI session can disappear (cleared history, another machine, CLI update).
                // Without this fallback every later request would fail on the same stale --resume.
                ResetSession();
            }
        }

        var result = await SendMessageAsync(BuildConversationPrompt(request), _options.DefaultTier, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new ChatResponse(result.Text, Name, result.ModelId);
    }

    public async Task<GeminiCompletionResult> SendMessageAsync(
        string userPrompt,
        GeminiCliModelTier? tier = null,
        string? overrideModelId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userPrompt);
        var modelId = ResolveModelId(tier ?? _options.DefaultTier, overrideModelId);
        var builder = new StringBuilder();
        var inputTokens = 0;
        var outputTokens = 0;

        await foreach (var chunk in StreamResponseAsync(userPrompt, tier, overrideModelId, cancellationToken).ConfigureAwait(false))
        {
            if (!string.IsNullOrEmpty(chunk.TextDelta)) builder.Append(chunk.TextDelta);
            if (chunk.InputTokens.HasValue) inputTokens = chunk.InputTokens.Value;
            if (chunk.OutputTokens.HasValue) outputTokens = chunk.OutputTokens.Value;
        }

        return new GeminiCompletionResult(
            builder.ToString().Trim(), _currentSessionId, modelId, inputTokens, outputTokens);
    }

    public async IAsyncEnumerable<GeminiStreamChunk> StreamResponseAsync(
        string userPrompt,
        GeminiCliModelTier? tier = null,
        string? overrideModelId = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(userPrompt);
        var modelId = ResolveModelId(tier ?? _options.DefaultTier, overrideModelId);

        await _turnLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_options.WorkingDirectory);
            var executable = ResolveExecutablePath(_options.ExecutableName);
            var prompt = BuildEffectivePrompt(userPrompt);
            var startInfo = CreateStartInfo(executable, modelId);

            var channel = Channel.CreateUnbounded<GeminiStreamChunk>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = true
            });

            var readerTask = RunProcessAndPumpEventsAsync(startInfo, prompt, channel.Writer, cancellationToken);
            await foreach (var chunk in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return chunk;

            await readerTask.ConfigureAwait(false);
        }
        finally
        {
            _turnLock.Release();
        }
    }

    // The prompt itself goes through stdin: Gemini CLI prepends stdin to --prompt. On the command line a
    // long conversation overflows the 32,767-character Windows limit (the Base64 PowerShell wrapper below
    // inflates Cyrillic text about 7x), and the npm .cmd shim cuts arguments at the first line break.
    internal const string PromptArgument = "Respond to the latest user message above. Keep the conversation in the user's language.";

    private ProcessStartInfo CreateStartInfo(string executable, string modelId)
    {
        var args = new List<string>
        {
            "--output-format", "stream-json",
            "--model", modelId
        };
        if (!string.IsNullOrWhiteSpace(_currentSessionId))
        {
            args.Add("--resume");
            args.Add(_currentSessionId);
        }
        foreach (var extra in _options.ExtraArguments)
            if (!string.IsNullOrWhiteSpace(extra)) args.Add(extra);
        args.Add("--prompt");
        args.Add(PromptArgument);

        var info = new ProcessStartInfo
        {
            WorkingDirectory = _options.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            StandardInputEncoding = new UTF8Encoding(false)
        };

        if (OperatingSystem.IsWindows())
        {
            // npm installs Gemini CLI as a .cmd shim. Run it through PowerShell and pass
            // every value as UTF-8 Base64 so prompts cannot be interpreted as shell syntax.
            var script = new StringBuilder();
            script.AppendLine("$OutputEncoding = [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)");
            script.AppendLine("[Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)");
            script.AppendLine("$stdinText = [Console]::In.ReadToEnd()");
            script.Append("$exe = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('")
                .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(executable))).AppendLine("'))");
            script.AppendLine("$cliArgs = @()");
            foreach (var arg in args)
            {
                script.Append("$cliArgs += [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('")
                    .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(arg))).AppendLine("'))");
            }
            script.AppendLine("$stdinText | & $exe @cliArgs");
            script.AppendLine("exit $LASTEXITCODE");

            info.FileName = "powershell.exe";
            info.ArgumentList.Add("-NoLogo");
            info.ArgumentList.Add("-NoProfile");
            info.ArgumentList.Add("-NonInteractive");
            info.ArgumentList.Add("-ExecutionPolicy");
            info.ArgumentList.Add("Bypass");
            info.ArgumentList.Add("-EncodedCommand");
            info.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script.ToString())));
        }
        else
        {
            info.FileName = executable;
            foreach (var arg in args) info.ArgumentList.Add(arg);
        }

        return info;
    }

    private async Task RunProcessAndPumpEventsAsync(
        ProcessStartInfo startInfo,
        string prompt,
        ChannelWriter<GeminiStreamChunk> writer,
        CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Не удалось запустить Gemini CLI. Проверьте установку Gemini CLI и PATH.");

            var stdinTask = WritePromptAsync(process.StandardInput, prompt, cancellationToken);
            var stderrBuffer = new StringBuilder();
            var stderrTask = DrainStderrAsync(process.StandardError, stderrBuffer, cancellationToken);
            var accumulatedText = new StringBuilder();
            string? cliError = null;

            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;
                var trimmed = line.TrimStart();
                if (!trimmed.StartsWith('{')) continue;

                try
                {
                    ParseStreamJsonLine(trimmed, accumulatedText, writer, ref cliError);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                {
                    // Ignore non-event JSON diagnostics; the process exit code remains authoritative.
                }
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await stderrTask.ConfigureAwait(false);
            try { await stdinTask.ConfigureAwait(false); }
            catch (IOException) { /* The CLI exited before reading stdin; its exit code is reported below. */ }

            if (!string.IsNullOrWhiteSpace(cliError))
                throw new InvalidOperationException($"Gemini CLI вернул ошибку: {cliError}");

            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"Gemini CLI завершился с кодом {process.ExitCode}. {stderrBuffer.ToString().Trim()}".Trim());

            writer.TryComplete();
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            writer.TryComplete();
            throw;
        }
        catch (Exception ex)
        {
            TryKillProcessTree(process);
            writer.TryComplete(ex);
            throw;
        }
    }

    private void ParseStreamJsonLine(
        string jsonLine,
        StringBuilder accumulatedText,
        ChannelWriter<GeminiStreamChunk> writer,
        ref string? cliError)
    {
        using var doc = JsonDocument.Parse(jsonLine);
        var root = doc.RootElement;
        if (!root.TryGetProperty("type", out var typeProp)) return;

        switch (typeProp.GetString())
        {
            case "init":
                if (root.TryGetProperty("session_id", out var sessionProp))
                {
                    var sessionId = sessionProp.GetString();
                    if (!string.IsNullOrWhiteSpace(sessionId))
                    {
                        _currentSessionId = sessionId;
                        writer.TryWrite(new GeminiStreamChunk(string.Empty, SessionId: sessionId));
                    }
                }
                break;

            case "message":
                var role = root.TryGetProperty("role", out var roleProp) ? roleProp.GetString() : null;
                if (!string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase)) break;
                var content = root.TryGetProperty("content", out var contentProp) ? contentProp.GetString() : null;
                if (string.IsNullOrEmpty(content)) break;

                var isDelta = root.TryGetProperty("delta", out var deltaProp) &&
                              deltaProp.ValueKind == JsonValueKind.True;
                string deltaText;
                if (isDelta)
                {
                    deltaText = content;
                    accumulatedText.Append(deltaText);
                }
                else
                {
                    var sent = accumulatedText.ToString();
                    deltaText = content.StartsWith(sent, StringComparison.Ordinal)
                        ? content[sent.Length..]
                        : content;
                    accumulatedText.Clear();
                    accumulatedText.Append(content);
                }
                if (deltaText.Length > 0)
                    writer.TryWrite(new GeminiStreamChunk(deltaText, SessionId: _currentSessionId));
                break;

            case "tool_use":
                var toolName = root.TryGetProperty("tool_name", out var toolProp) ? toolProp.GetString() : null;
                if (!string.IsNullOrWhiteSpace(toolName))
                    writer.TryWrite(new GeminiStreamChunk(string.Empty, SessionId: _currentSessionId, ActiveToolName: toolName));
                break;

            case "result":
                int? inputTokens = null;
                int? outputTokens = null;
                if (root.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
                {
                    if (stats.TryGetProperty("input_tokens", out var input) && input.TryGetInt32(out var inputValue))
                        inputTokens = inputValue;
                    if (stats.TryGetProperty("output_tokens", out var output) && output.TryGetInt32(out var outputValue))
                        outputTokens = outputValue;
                }
                writer.TryWrite(new GeminiStreamChunk(string.Empty, IsFinal: true,
                    SessionId: _currentSessionId, InputTokens: inputTokens, OutputTokens: outputTokens));
                break;

            case "error":
                cliError = root.TryGetProperty("message", out var errorProp)
                    ? errorProp.GetString() : "Неизвестная ошибка Gemini CLI.";
                break;
        }
    }

    private string ResolveModelId(GeminiCliModelTier tier, string? overrideModelId)
    {
        if (!string.IsNullOrWhiteSpace(overrideModelId)) return overrideModelId.Trim();
        return tier == GeminiCliModelTier.Pro ? _options.ProModelId : _options.FlashModelId;
    }

    private string BuildEffectivePrompt(string userPrompt)
    {
        if (string.IsNullOrWhiteSpace(_currentSessionId) && !string.IsNullOrWhiteSpace(_options.SystemInstruction))
            return $"{_options.SystemInstruction.Trim()}\n\n{userPrompt.Trim()}";
        return userPrompt.Trim();
    }

    private static string BuildLatestUserPrompt(ChatRequest request)
    {
        var latestUserMessage = request.Messages.LastOrDefault(
            message => message.Role.Equals("user", StringComparison.OrdinalIgnoreCase));
        if (latestUserMessage is null)
            throw new InvalidOperationException("Gemini CLI requires at least one user message.");
        return latestUserMessage.Content;
    }

    private static string BuildConversationPrompt(ChatRequest request)
    {
        var prompt = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            prompt.AppendLine(request.SystemPrompt.Trim()).AppendLine();

        foreach (var message in request.Messages.TakeLast(30))
        {
            if (message.Role.Equals("user", StringComparison.OrdinalIgnoreCase))
                prompt.Append("User: ").AppendLine(message.Content);
            else if (message.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase))
                prompt.Append("Assistant: ").AppendLine(message.Content);
        }
        return prompt.ToString().TrimEnd();
    }

    private static string ResolveExecutablePath(string executableName)
    {
        if (Path.IsPathRooted(executableName) && File.Exists(executableName)) return executableName;
        if (!OperatingSystem.IsWindows()) return executableName;

        var candidates = executableName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                         executableName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? new[] { executableName }
            : new[] { $"{executableName}.cmd", $"{executableName}.exe", executableName };

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var clean = directory.Trim().Trim('"');
            foreach (var candidate in candidates)
            {
                var fullPath = Path.Combine(clean, candidate);
                if (File.Exists(fullPath)) return fullPath;
            }
        }
        throw new FileNotFoundException(
            $"Не найден Gemini CLI ('{executableName}'). Установите его и проверьте PATH, затем перезапустите Capsule.");
    }

    private static async Task WritePromptAsync(StreamWriter stdin, string prompt, CancellationToken cancellationToken)
    {
        try
        {
            await stdin.WriteAsync(prompt.AsMemory(), cancellationToken).ConfigureAwait(false);
            await stdin.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try { stdin.Close(); } catch (IOException) { }
        }
    }

    private static async Task DrainStderrAsync(StreamReader stderr, StringBuilder buffer, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var line = await stderr.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null) break;
                if (buffer.Length < 8192) buffer.AppendLine(line);
            }
        }
        catch (OperationCanceledException) { }
    }

    private static void TryKillProcessTree(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(GeminiCliProvider));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _turnLock.Dispose();
    }
}
