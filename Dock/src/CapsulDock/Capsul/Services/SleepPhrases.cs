using System.Text.RegularExpressions;

namespace WikarIsland.Services;

/// <summary>
/// «Засыпай», «спи», «усни» — засыпает сам Капс (ждёт слово-активатор); компьютер — только по явной команде.
/// </summary>
public static class SleepPhrases
{
    private const RegexOptions Opt = RegexOptions.CultureInvariant;

    private static readonly Regex Assistant = new(
        @"^(?:(?:можешь|можно) )?(?:засыпай|засыпать|засни|усни|спи|спать|иди спать|ложись спать|баиньки)$", Opt);

    private static readonly Regex Computer = new(
        @"^(?:спящий режим|в сон|(?:усыпи|переведи|отправь) (?:компьютер|комп|пк)(?: в (?:сон|спящий режим))?)$", Opt);

    private static readonly Regex ComputerWords = new(@"(?<!\w)(?:компьютер\w*|комп|пк|спящ\w*|гибернац\w*)(?!\w)", Opt);

    /// <summary>Нижний регистр, без знаков препинания и имени Капса в начале или в конце: «Засыпай, Капсулка!» → «засыпай».</summary>
    public static string Normalize(string? t)
    {
        string s = Regex.Replace((t ?? "").ToLowerInvariant().Replace('ё', 'е'), @"[,.!?:;\-—«»""]", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return AssistantName.EdgeName.Replace(s, "").Trim(); // имя помощника (своё или «Капсулка»)
    }

    public static bool IsAssistantSleep(string t) => Assistant.IsMatch(Normalize(t));

    public static bool IsComputerSleep(string t) => Computer.IsMatch(Normalize(t));

    /// <summary>Во фразе прямо сказано про сон компьютера — без этого инструмент power не усыпляет ПК.</summary>
    public static bool MentionsComputerSleep(string? t) => ComputerWords.IsMatch(Normalize(t));
}
