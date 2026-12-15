using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WikarIsland.Services;

/// <summary>Что просили сделать с громкостью программы: уровень (0–1), шаг (±) или выключить/включить звук.</summary>
public sealed record AppVolumeRequest(string App, float? Level, float? Delta, bool? Mute);

/// <summary>«закрой всё, кроме …»: какие программы оставить и трогать ли игру.</summary>
public sealed record CloseAllRequest(List<string> Except, bool Games);

/// <summary>
/// Разбор голосовых фраз помощника — чистая логика без окон и звука, проверяется тестами.
/// Само действие (громкость в микшере, закрытие программ) выполняет AssistantService.
/// </summary>
public static class VoiceParse
{
    private static readonly Regex MusicWord = new(
        @"^(?:(?:вс[юяе]|эт[уао]|мою|моя|наш[уа]|встроенн\w*|плеер\w*|громкость|звук|в|у|для)\s+)*(?:музык\w*|музон\w*|радио|песн[июяе]\w*|трек\w*|music)$");

    /// <summary>«музыка», «музыки», «радио», «песню», «всю музыку» — значит, встроенный плеер.</summary>
    public static bool IsMusic(string app) => MusicWord.IsMatch(app.Trim().ToLowerInvariant());

    /// <summary>«сделай чуть потише», «давай погромче» — это общая громкость, а не программа.</summary>
    public static bool Filler(string words) =>
        Regex.IsMatch(words.Trim(), @"^(?:(?:сделай|сделать|давай|звук|музык\w*|все|еще|чуть|чуть-чуть|чуточку|немного|немножко|слегка|можно|пожалуйста|ну|капельку|его|ее|это|мне|громкость|на|системы|общ\w*|компьютера)\s*)+$");

    /// <summary>Программа или музыка, а не просто «сделай потише».</summary>
    private static bool Target(string words) => !Filler(words) || IsMusic(words);

    /// <summary>
    /// Громкость отдельной программы: «сделай дискорд потише», «громкость браузера 30», «выключи звук в дискорде»,
    /// «громкость музыки на 20%». null — фраза не про громкость программы. Фраза уже нормализована (нижний регистр, ё → е).
    /// </summary>
    public static AppVolumeRequest? AppVolume(string t)
    {
        Match m;
        string? app = null;
        float? level = null, delta = null;
        bool? mute = null;
        if ((m = Regex.Match(t, @"^(?:сделай\s+|сделать\s+)?(?:звук\s+(?:в|у)\s+)?(.+?)\s+(потише|погромче|тише|громче)$")).Success
            && Target(m.Groups[1].Value))
        {
            app = m.Groups[1].Value;
            delta = m.Groups[2].Value.Contains("тише") ? -0.15f : 0.15f;
        }
        else if ((m = Regex.Match(t, @"^(?:сделай\s+)?(потише|погромче|тише|громче)\s+(?:звук\s+)?(?:в|у)\s+(.+)$")).Success)
        {
            app = m.Groups[2].Value;
            delta = m.Groups[1].Value.Contains("тише") ? -0.15f : 0.15f;
        }
        else if ((m = Regex.Match(t, @"^(?:громкость|звук)\s+(?:в|у|для)?\s*(.+?)\s+(?:на\s+)?(\d{1,3})(?:\s*(?:процент\w*|%))?$")).Success
                 && Target(m.Groups[1].Value))
        {
            app = m.Groups[1].Value;
            level = Math.Clamp(int.Parse(m.Groups[2].Value), 0, 100) / 100f;
        }
        else if ((m = Regex.Match(t, @"^(?:сделай|поставь|убавь|выставь)\s+(.+?)\s+(?:на\s+|до\s+)?(\d{1,3})\s*(?:процент\w*|%)$")).Success
                 || ((m = Regex.Match(t, @"^(?:сделай|поставь|убавь|выставь)\s+(.+?)\s+(?:на\s+|до\s+)?(\d{1,3})$")).Success && IsMusic(m.Groups[1].Value)))
        {
            app = m.Groups[1].Value;
            level = Math.Clamp(int.Parse(m.Groups[2].Value), 0, 100) / 100f;
        }
        else if ((m = Regex.Match(t, @"^(выключи|отключи|заглуши|убери|включи|верни)\s+звук\s+(?:в|у)\s+(.+)$")).Success)
        {
            app = m.Groups[2].Value;
            mute = m.Groups[1].Value is not ("включи" or "верни");
        }
        else if ((m = Regex.Match(t, @"^(заглуши|приглуши)\s+(.+)$")).Success)
        {
            app = m.Groups[2].Value;
            if (m.Groups[1].Value == "заглуши") mute = true;
            else delta = -0.3f;
        }
        if (app == null) return null;
        app = Regex.Replace(app, @"^(?:звук\s+|громкость\s+)?(?:в|у)\s+", "").Trim();
        return new AppVolumeRequest(app, level, delta, mute);
    }

    /// <summary>Имя программы без «громкость/звук для …» («сделай громкость дискорда на 20%» → «дискорда»).</summary>
    public static string CleanAppName(string app) => Regex.Replace(app, @"^(?:громкость|звук)\s+(?:в|у|для)?\s*", "").Trim();

    /// <summary>Общая громкость: «громкость 40», «звук на 70». null — не про это.</summary>
    public static int? SystemVolume(string t)
    {
        Match m = Regex.Match(t, @"(громкость|звук)( на)? (\d{1,3})");
        return m.Success ? Math.Clamp(int.Parse(m.Groups[3].Value), 0, 100) : null;
    }

    /// <summary>Встроенные команды музыки: pause, play, next, previous; null — фраза не про это.</summary>
    public static string? MediaCommand(string t)
    {
        if (Regex.IsMatch(t, @"^(пауза|поставь на паузу|останови музыку|стоп музыка|выключи музыку)$")) return "pause";
        if (Regex.IsMatch(t, @"^(продолжи|играй|включи музыку|сними с паузы|продолжай)$")) return "play";
        if (Regex.IsMatch(t, @"^(следующ\w*( трек| песня| песню)?|дальше|переключи( трек)?|некст)$")) return "next";
        if (Regex.IsMatch(t, @"^(предыдущ\w*( трек| песня| песню)?|верни( трек)?|назад)$")) return "previous";
        return null;
    }

    /// <summary>«закрой всё, кроме телеграма и хрома», «закрой все программы и игры тоже». null — фраза не про это.</summary>
    public static CloseAllRequest? CloseAllExcept(string t)
    {
        Match m = Regex.Match(t, @"^(?:закрой|закрыть|позакрывай)\s+(?:все|всё)(?:\s+(?:программы|окна|приложения|лишнее))?(?:\s*,?\s*(?:и|включая|вместе с)\s+игр\w*(?:\s+тоже)?)?(?:\s*,?\s*кроме\s+(.+))?$");
        if (!m.Success) return null;
        string except = m.Groups[1].Value;
        bool games = Regex.IsMatch(t, @"\b(и|включая|вместе с)\s+игр");
        except = Regex.Replace(except, @"\s*,?\s*(?:и|включая|вместе с)\s+игр\w*.*$", "");
        return new CloseAllRequest(SplitNames(except), games);
    }

    /// <summary>«телеграм, хром и дискорд» → три имени.</summary>
    public static List<string> SplitNames(string text) =>
        Regex.Split(text, @"\s*(?:,|\bи\b|\bа также\b)\s*").Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
}
