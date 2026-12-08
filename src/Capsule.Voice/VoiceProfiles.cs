using System.Text;
using System.Text.RegularExpressions;

namespace Capsule.Voice;

/// <summary>
/// User-configurable wake phrase profile. Windows SAPI can compile the configured
/// phrase into a local recognition grammar; no separate acoustic model is required.
/// </summary>
public sealed record WakeWordProfile(
    string Id,
    string DisplayName,
    string ModelPath = "",
    bool Enabled = true);

/// <summary>
/// Language preferences for command transcription and post-processing.
/// Auto mode does not magically make a single-language Windows recognizer bilingual;
/// the selected recognizer must support the requested language(s).
/// </summary>
public sealed record VoiceLanguageProfile(
    string PrimaryCulture = "ru-RU",
    string SecondaryCulture = "en-US",
    bool AutoDetect = true,
    bool AllowMixedLanguageCommands = true);

/// <summary>
/// A personal phrase dictionary maps what the recognizer heard to a canonical
/// application/server/project name. Matching is case-insensitive and longest-first.
/// </summary>
public sealed class PersonalVoiceDictionary
{
    private readonly Dictionary<string, string> _entries =
        new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Entries => _entries;

    public void Clear() => _entries.Clear();

    public void Set(string spokenForm, string canonicalName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spokenForm);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalName);
        _entries[NormalizeWhitespace(spokenForm)] = NormalizeWhitespace(canonicalName);
    }

    public bool Remove(string spokenForm) =>
        !string.IsNullOrWhiteSpace(spokenForm) &&
        _entries.Remove(NormalizeWhitespace(spokenForm));

    public string Normalize(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript))
            return string.Empty;

        var result = NormalizeWhitespace(transcript);
        foreach (var pair in _entries.OrderByDescending(x => x.Key.Length))
        {
            var pattern = $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(pair.Key)}(?![\p{{L}}\p{{N}}])";
            result = Regex.Replace(result, pattern, _ => pair.Value,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        return result;
    }

    private static string NormalizeWhitespace(string value) =>
        Regex.Replace(value.Trim().Normalize(NormalizationForm.FormKC), @"\s+", " ");
}
