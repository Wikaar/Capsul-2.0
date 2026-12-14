using Capsule.Desktop;

namespace CapsulDock.Services;

internal sealed class DesktopSettingsStore : IDesktopSettingsStore
{
    public CapsuleSettings Load()
    {
        var settings = SettingsStore.Load<CapsuleSettings>(SettingsStore.DesktopBlock, null);
        if (settings == null || string.IsNullOrWhiteSpace(settings.ProviderName))
            return CapsuleSettings.Defaults;
        return settings with
        {
            Language = settings.Language == "en" ? "en" : "ru",
            VoiceDictionary = settings.VoiceDictionary ?? new(System.StringComparer.OrdinalIgnoreCase)
        };
    }

    public void Save(CapsuleSettings settings) => SettingsStore.Save(SettingsStore.DesktopBlock, settings);
}
