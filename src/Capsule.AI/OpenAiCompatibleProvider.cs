using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Capsule.AI;

/// <summary>Adapter for OpenAI-compatible chat-completions endpoints (Ollama, OpenRouter, Groq and compatible APIs).</summary>
public sealed class OpenAiCompatibleProvider : Capsule.Core.IChatProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _model;
    private readonly string _apiKey;
    private readonly bool _ownsHttpClient;

    public string Name { get; }

    public OpenAiCompatibleProvider(string name, string baseUrl, string model, string apiKey = "", HttpClient? httpClient = null)
    {
        Name = name;
        _baseUrl = baseUrl.TrimEnd('/');
        _model = model;
        _apiKey = apiKey;
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
    }

    public async Task<Capsule.Core.ChatResponse> CompleteAsync(Capsule.Core.ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_baseUrl) || string.IsNullOrWhiteSpace(_model))
            throw new InvalidOperationException("AI provider URL and model must be configured.");

        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            messages.Add(new { role = "system", content = request.SystemPrompt });
        messages.AddRange(request.Messages.Select(ToApiMessage));

        var payload = new Dictionary<string, object>
        {
            ["model"] = _model,
            ["messages"] = messages,
            ["stream"] = false,
            ["temperature"] = 0.7
        };
        if (request.Tools is { Count: > 0 })
        {
            var tools = request.Tools.Select(tool =>
            {
                using var schema = JsonDocument.Parse(tool.ParametersJson);
                return new
                {
                    type = "function",
                    function = new
                    {
                        name = tool.Name,
                        description = tool.Description,
                        parameters = schema.RootElement.Clone()
                    }
                };
            }).ToArray();
            payload["tools"] = tools;
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/chat/completions")
        {
            Content = JsonContent.Create(payload)
        };
        if (!string.IsNullOrWhiteSpace(_apiKey))
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"AI provider {Name} returned {(int)response.StatusCode}: {body}", null, response.StatusCode);

        using var json = JsonDocument.Parse(body);
        var assistant = json.RootElement.GetProperty("choices")[0].GetProperty("message");
        var text = assistant.TryGetProperty("content", out var contentNode) && contentNode.ValueKind == JsonValueKind.String
            ? contentNode.GetString() ?? ""
            : "";
        var toolCalls = new List<Capsule.Core.ChatToolCall>();
        if (assistant.TryGetProperty("tool_calls", out var callsNode) && callsNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var call in callsNode.EnumerateArray())
            {
                var function = call.GetProperty("function");
                var arguments = function.TryGetProperty("arguments", out var argsNode)
                    ? argsNode.ValueKind == JsonValueKind.String ? argsNode.GetString() ?? "{}" : argsNode.GetRawText()
                    : "{}";
                toolCalls.Add(new Capsule.Core.ChatToolCall(
                    call.TryGetProperty("id", out var idNode) ? idNode.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N"),
                    function.GetProperty("name").GetString() ?? "",
                    arguments));
            }
        }

        return new Capsule.Core.ChatResponse(text, Name, _model, toolCalls);
    }

    public void Dispose()
    {
        if (_ownsHttpClient) _http.Dispose();
    }

    private static object ToApiMessage(Capsule.Core.ChatMessage message)
    {
        if (message.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) && message.ToolCalls is { Count: > 0 })
        {
            var calls = message.ToolCalls.Select(call => new
            {
                id = call.Id,
                type = "function",
                function = new { name = call.Name, arguments = call.ArgumentsJson }
            }).ToArray();
            return new { role = "assistant", content = message.Content, tool_calls = calls };
        }

        if (message.Role.Equals("tool", StringComparison.OrdinalIgnoreCase))
            return new { role = "tool", tool_call_id = message.ToolCallId, name = message.Name, content = message.Content };

        return new { role = message.Role, content = message.Content };
    }
}
