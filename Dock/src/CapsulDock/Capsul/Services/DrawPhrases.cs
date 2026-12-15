using System.Text.RegularExpressions;

namespace WikarIsland.Services;

/// <summary>
/// Просьба нарисовать картинку — голосом или в чате (без WPF, покрыта тестами).
/// «нарисуй кота в шляпе», «нарисуйте закат», «можешь нарисовать дракона», «сгенерируй картинку с горами»,
/// «сделай мне аватарку с котом», «хочу картинку: море на рассвете»; по-немецки — «zeichne …», «erstelle ein Bild …».
/// </summary>
public static class DrawPhrases
{
    private const string Kind = @"(?:картинк\w*|изображени\w*|рисун\w*|иллюстраци\w*|арт|обои|логотип\w*|аватарк\w*|постер\w*|обложк\w*|картин\w*)";
    private const string Polite = @"(?:(?:ну\s+|а\s+)?(?:пожалуйста|будь добра?|слушай)\s+)?";
    private const string Ask = @"(?:(?:можешь|можете|могла? бы|мог бы|не могла? бы|сможешь|попробуй|хочу,? чтобы ты|хочу чтоб ты)\s+(?:мне\s+)?)";

    private static readonly Regex Draw = new(
        // «нарисуй …», «нарисуй-ка …», «нарисуйте …», «изобрази …», «можешь нарисовать …»
        "^" + Polite + @"(?:(?:нарисуй(?:те)?|изобрази(?:те)?)(?:-ка)?|" + Ask + @"(?:нарисовать|изобразить))\s+(?:мне\s+|нам\s+)?(?:пожалуйста\s+)?(?:" + Kind + @"\s*[:,-]?\s*)?(?<what>.+)$|" +
        // «сгенерируй картинку …», «создай изображение …», «сделай аватарку …», «можешь сгенерировать обои …»
        "^" + Polite + @"(?:(?:сгенерируй(?:те)?|создай(?:те)?|сделай(?:те)?|нагенерируй)|" + Ask + @"(?:сгенерировать|создать|сделать))\s+(?:мне\s+|нам\s+)?(?:пожалуйста\s+)?(?:новую\s+|новое\s+|новый\s+)?" + Kind + @"\s*[:,-]?\s*(?<what>.*)$|" +
        // «хочу картинку …», «нужна картинка …»
        "^" + Polite + @"(?:хочу|нужн[аоы]|нужен)\s+(?:мне\s+)?" + Kind + @"\s*[:,-]?\s*(?<what>.+)$|" +
        @"^(?:bitte\s+)?(?:zeichne|male|generiere|erstelle)\s+(?:mir\s+)?(?:ein\s+|eine\s+)?(?:bild|foto|illustration|logo)?\s*(?<what>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Фраза — просьба нарисовать? Возвращает, что рисовать (без «нарисуй»), иначе null.</summary>
    public static string? Request(string text)
    {
        string t = Regex.Replace(text.ToLowerInvariant().Replace('ё', 'е'), @"\s+", " ").Trim().TrimEnd('.', '!', '?');
        t = AssistantName.LeadingName.Replace(t, "");
        Match m = Draw.Match(t);
        if (!m.Success) return null;
        string what = m.Groups["what"].Value.Trim().Trim(',', ':', '-', ' ');
        // «нарисуй пожалуйста» / «сгенерируй картинку» без описания — рисовать нечего, пусть мозг переспросит
        if (Regex.IsMatch(what, @"^(?:пожалуйста|что[- ]нибудь|мне|бы)?$")) return null;
        return what.Length >= 2 ? what : null;
    }
}
