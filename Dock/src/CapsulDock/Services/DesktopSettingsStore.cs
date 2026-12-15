using System;
using System.Collections.Generic;
using System.Linq;
using Capsule.Desktop;

namespace CapsulDock.Services;

internal sealed class DesktopSettingsStore : IDesktopSettingsStore
{
    public CapsuleSettings Load()
    {
        var settings = SettingsStore.Load<CapsuleSettings>(SettingsStore.DesktopBlock, null);
        if (settings == null || string.IsNullOrWhiteSpace(settings.ProviderName))
            return CapsuleSettings.Defaults;
        var defaults = CapsuleSettings.Defaults;
        // JSON can hold nulls for missing or hand-edited values, and the deserializer rebuilds the
        // dictionary without the case-insensitive comparer the voice dictionary relies on.
        return settings with
        {
            BaseUrl = string.IsNullOrWhiteSpace(settings.BaseUrl) ? defaults.BaseUrl : settings.BaseUrl,
            Model = string.IsNullOrWhiteSpace(settings.Model) ? defaults.Model : settings.Model,
            PrimarySpeechCulture = string.IsNullOrWhiteSpace(settings.PrimarySpeechCulture) ? defaults.PrimarySpeechCulture : settings.PrimarySpeechCulture,
            SecondarySpeechCulture = string.IsNullOrWhiteSpace(settings.SecondarySpeechCulture) ? defaults.SecondarySpeechCulture : settings.SecondarySpeechCulture,
            VoiceDictionary = new Dictionary<string, string>(
                (settings.VoiceDictionary ?? new Dictionary<string, string>())
                    .Where(x => !string.IsNullOrWhiteSpace(x.Key) && !string.IsNullOrWhiteSpace(x.Value))
                    .DistinctBy(x => x.Key, StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase),
            FishAudioApiKeyProtected = settings.FishAudioApiKeyProtected ?? "",
            FishAudioVoiceId = settings.FishAudioVoiceId ?? "",
            FishAudioModel = string.IsNullOrWhiteSpace(settings.FishAudioModel) ? defaults.FishAudioModel : settings.FishAudioModel,
            FishAudioLatency = string.IsNullOrWhiteSpace(settings.FishAudioLatency) ? defaults.FishAudioLatency : settings.FishAudioLatency,
            FishAudioSpeed = double.IsFinite(settings.FishAudioSpeed) ? Math.Clamp(settings.FishAudioSpeed, 0.5, 2.0) : defaults.FishAudioSpeed,
            Language = settings.Language == "en" ? "en" : "ru"
        };
    }

    public void Save(CapsuleSettings settings) => SettingsStore.Save(SettingsStore.DesktopBlock, settings);
}
