using Capsule.Infrastructure;

namespace Capsule.Desktop;

public sealed record CapsuleSettings(string ProviderName, string BaseUrl, string Model)
{
    public bool EnableAgentTools { get; init; } = true;
    public string PrimarySpeechCulture { get; init; } = "ru-RU";
    public string SecondarySpeechCulture { get; init; } = "en-US";
    public Dictionary<string, string> VoiceDictionary { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string Language { get; init; } = "ru";
    public string FishAudioApiKeyProtected { get; init; } = "";
    public string FishAudioVoiceId { get; init; } = "";
    public string FishAudioModel { get; init; } = "s2.1-pro-free";
    public string FishAudioLatency { get; init; } = "balanced";
    public double FishAudioSpeed { get; init; } = 1.0;
    public static CapsuleSettings Defaults => new("Codex", "http://127.0.0.1", "Codex App Server");
    [System.Text.Json.Serialization.JsonIgnore]
    public string FishAudioApiKey => string.IsNullOrEmpty(FishAudioApiKeyProtected)
        ? "" : WindowsSecretProtector.Unprotect(FishAudioApiKeyProtected);
}

public interface IDesktopSettingsStore
{
    CapsuleSettings Load();
    void Save(CapsuleSettings settings);
}

/// <summary>Голос Fish Audio: ключ, ID голоса, модель, режим задержки и скорость.</summary>
public sealed record FishAudioVoice(string ApiKey, string VoiceId, string Model, string Latency, double Speed = 1.0)
{
    // ключ не должен попасть в журнал через ToString записи
    public override string ToString() => $"FishAudioVoice {{ VoiceId = {VoiceId}, Model = {Model}, Latency = {Latency}, Speed = {Speed} }}";
}
