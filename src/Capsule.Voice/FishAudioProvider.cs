using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Capsule.Voice;

/// <summary>Fish Audio TTS adapter. Uses the documented /v1/tts endpoint and returns MP3 bytes.</summary>
public sealed class FishAudioProvider : Capsule.Core.ITextToSpeechProvider, IDisposable
{
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _voiceId;
    private readonly string _model;
    private readonly string _latency;
    private readonly double _speed;
    private readonly bool _ownsHttpClient;

    public string Name => "Fish Audio";

    public FishAudioProvider(string apiKey, string voiceId, string model = "s2.1-pro-free",
        string latency = "balanced", double speed = 1.0, HttpClient? httpClient = null)
    {
        _apiKey = apiKey;
        _voiceId = ExtractVoiceId(voiceId);
        _model = string.IsNullOrWhiteSpace(model) ? "s2.1-pro-free" : model;
        _latency = latency is "normal" or "low" ? latency : "balanced";
        _speed = Math.Clamp(speed, 0.5, 2.0);
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    public async Task<byte[]> SynthesizeAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_apiKey)) throw new InvalidOperationException("Fish Audio API key is not configured.");
        if (string.IsNullOrWhiteSpace(_voiceId)) throw new InvalidOperationException("Fish Audio voice ID is not configured.");

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.fish.audio/v1/tts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey.Trim());
        request.Headers.TryAddWithoutValidation("model", _model);
        request.Content = JsonContent.Create(new
        {
            text,
            reference_id = _voiceId,
            format = "mp3",
            mp3_bitrate = 128,
            latency = _latency,
            normalize = true,
            prosody = new { speed = _speed }
        });

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(8 + text.Length / 20, 12, 30)));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(timeout.Token);
            throw new HttpRequestException($"Fish Audio returned {(int)response.StatusCode}: {detail}", null, response.StatusCode);
        }
        var audio = await response.Content.ReadAsByteArrayAsync(timeout.Token);
        if (audio.Length < 200) throw new InvalidDataException("Fish Audio returned an empty audio payload.");
        return audio;
    }

    public void Dispose()
    {
        if (_ownsHttpClient) _http.Dispose();
    }

    public static string ExtractVoiceId(string input)
    {
        var value = (input ?? "").Trim().TrimEnd('/');
        foreach (var key in new[] { "modelId", "model_id", "reference_id" })
        {
            var marker = key + "=";
            var index = value.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                var start = index + marker.Length;
                var end = value.IndexOfAny(new[] { '&', '#'}, start);
                return value[start..(end < 0 ? value.Length : end)];
            }
        }
        var query = value.IndexOfAny(new[] { '?', '#' });
        if (query >= 0) value = value[..query].TrimEnd('/');
        var slash = value.LastIndexOf('/');
        return slash >= 0 ? value[(slash + 1)..] : value;
    }
}
