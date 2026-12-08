using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Capsule.AI;

/// <summary>Adapter for OpenAI-compatible chat-completions endpoints (Ollama, OpenRouter, Groq and compatible APIs).</summary>
public sealed class OpenAiCompatibleProvider : Capsule.Core.IChatProvider
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _model;
    private readonly string _apiKey;

    public string Name { get; }

    public OpenAiCompatibleProvider(string name, string baseUrl, string model, string apiKey = "", HttpClient? httpClient = null)
    {
        Name = name;
        _baseUrl = baseUrl.TrimEnd('/');
        _model = model;
        _apiKey = apiKey;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
    }

    public async Task<Capsule.Core.ChatResponse> CompleteAsync(Capsule.Core.ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_baseUrl) || string.IsNullOrWhiteSpace(_model))
            throw new InvalidOperationException("AI provider URL and model must be configured.");

        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            messages.Add(new { role = "system", content = request.SystemPrompt });
        messages.AddRange(request.Messages.Select(m => (object)new { role = m.Role, content = m.Content }));

        using var message = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/chat/completions")
        {
            Content = JsonContent.Create(new { model = _model, messages, stream = false, temperature = 0.7 })
        };
        if (!string.IsNullOrWhiteSpace(_apiKey))
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"AI provider {Name} returned {(int)response.StatusCode}: {body}", null, response.StatusCode);

        using var json = JsonDocument.Parse(body);
        var text = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
        return new Capsule.Core.ChatResponse(text, Name, _model);
    }
}
