using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace WikarIsland.Services;

/// <summary>Встроенная группа команд для списка «Команды помощника»: что умеет и как сказать.</summary>
public sealed record CommandGroup(string Id, string Title, string Description, string[] Examples, bool CanDisable = true);

/// <summary>
/// Команды помощника: список встроенных (с примерами фраз, группы можно выключать), свои фразы для встроенных
/// и свои команды (открыть программу или сайт, выполнить PowerShell, сказать несколько фраз подряд, просто ответить).
/// </summary>
public static class CustomCommands
{
    private static readonly object Lock = new();
    private static CommandsFile _file = new();

    public static string FilePath => Path.Combine(AppSettings.DataDir, "commands.json");

    public static event Action? Changed;

    /// <summary>Встроенные группы. Вызов мозга (вопросы, действия в программах, память) не выключается — это сам помощник.</summary>
    public static readonly CommandGroup[] Groups =
    {
        new("wake", "Имя и прерывание", "Слово-активатор и слова, которые работают всегда.",
            new[] { "{имя}", "{имя}, …команда", "стоп", "хватит", "замолчи", "засыпай", "спасибо", "пока" }, CanDisable: false),
        new("quick", "Быстрые команды", "Без мозга, мгновенно: время, погода, громкость, таймеры, окна, программы.",
            new[] { "который час", "какое сегодня число", "какая погода", "как там железо", "громкость 30", "поставь таймер на 10 минут",
                    "открой телеграм", "закрой хром", "сверни все окна", "сделай скриншот" }),
        new("music", "Музыка", "Встроенный плеер и сервисы: Яндекс Музыка, YouTube Music, Spotify.",
            new[] { "включи музыку", "включи Rammstein на яндексе", "следующий трек", "пауза", "громкость музыки 20" }),
        new("radio", "Интернет-радио", "Станции по названию и жанру, избранное.",
            new[] { "включи радио Европа Плюс", "включи радио джаз", "следующая станция", "выключи радио" }),
        new("video", "YouTube", "Видео во встроенном плеере.",
            new[] { "включи на ютубе обзор Dacia Bigster", "следующее видео", "перемотай на 5:30", "на весь экран" }),
        new("steam", "Steam", "Игры и загрузки Steam.", new[] { "что качает стим", "запусти Valheim" }),
        new("google", "Google Календарь и Задачи", "События и задачи из аккаунта Google.",
            new[] { "что у меня сегодня", "какие планы на завтра", "мои задачи" }),
        new("calendar", "Запись в календарь", "Запись события голосом (через мозг) в календарь из настроек.",
            new[] { "запиши в календарь завтра в 15 стоматолог", "отмени последнюю запись" }),
        new("files", "Файлы", "Поиск и открытие файлов и папок.", new[] { "найди файл отчёт", "открой загрузки", "покажи, где лежит Valheim" }),
        new("chat", "Режим беседы", "Подробные ответы и разговор.", new[] { "давай поболтаем", "расскажи подробнее", "короче" }),
        new("draw", "Рисование", "Картинки через ChatGPT (вход в аккаунт) — появляются в чате.",
            new[] { "нарисуй кота в шляпе", "сгенерируй обои с горами" }),
        new("mic", "Микрофон", "Выключить микрофон голосом (включить — кнопкой или горячей клавишей).",
            new[] { "выключи микрофон" }, CanDisable: false),
    };

    public static IReadOnlyList<UserCommand> Commands
    {
        get
        {
            lock (Lock) return _file.Commands.ToList();
        }
    }

    public static void Load()
    {
        lock (Lock)
        {
            try
            {
                _file = File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<CommandsFile>(File.ReadAllText(FilePath)) ?? new CommandsFile()
                    : new CommandsFile();
            }
            catch (Exception ex)
            {
                App.LogError(new InvalidOperationException("commands.json не прочитался — свои команды пока выключены", ex));
                _file = new CommandsFile();
            }
        }
    }

    public static void Save()
    {
        lock (Lock)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataDir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(_file, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Встроенная группа включена (по умолчанию все включены).</summary>
    public static bool GroupEnabled(string id)
    {
        lock (Lock) return !_file.DisabledGroups.Contains(id);
    }

    public static void SetGroupEnabled(string id, bool on)
    {
        lock (Lock)
        {
            _file.DisabledGroups.Remove(id);
            if (!on) _file.DisabledGroups.Add(id);
        }
        Save();
    }

    public static void Upsert(UserCommand cmd)
    {
        lock (Lock)
        {
            int i = _file.Commands.FindIndex(c => c.Id == cmd.Id);
            if (i >= 0) _file.Commands[i] = cmd;
            else _file.Commands.Add(cmd);
        }
        Save();
    }

    public static void Remove(string id)
    {
        lock (Lock) _file.Commands.RemoveAll(c => c.Id == id);
        Save();
    }

    private static int _depth; // фраза команды может вызвать другую свою команду — но не бесконечно

    /// <summary>Сказанное подошло к своей команде — выполнить. null — своей команды на эту фразу нет.</summary>
    public static async Task<AssistantReply?> TryHandleAsync(string text, AssistantService assistant, Action<string>? speak)
    {
        (UserCommand cmd, string rest)? found;
        lock (Lock) found = CommandMatcher.Find(_file.Commands, text);
        if (found == null) return null;
        (UserCommand c, string r) = found.Value;
        App.LogVoice($"  своя команда «{c.Name}» ({c.Action})");
        string value = CommandMatcher.Fill(c.Value, r);
        string reply = CommandMatcher.Fill(c.Reply, r).Trim();
        try
        {
            switch (c.Action)
            {
                case "say":
                    return new AssistantReply(reply.Length > 0 ? reply : value, Silent: true);
                case "open":
                    Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'))) { UseShellExecute = true });
                    return Done(reply);
                case "url":
                    string url = c.Value.Contains("{текст}", StringComparison.OrdinalIgnoreCase) || c.Value.Contains("{text}", StringComparison.OrdinalIgnoreCase)
                        ? CommandMatcher.Fill(c.Value, Uri.EscapeDataString(r))
                        : value;
                    if (!url.Contains("://", StringComparison.Ordinal)) url = "https://" + url.Trim();
                    Process.Start(new ProcessStartInfo(url.Trim()) { UseShellExecute = true });
                    return Done(reply);
                case "powershell":
                    string output = await RunPowerShellAsync(c.Value, r);
                    if (reply.Length > 0) return new AssistantReply(reply, Silent: true);
                    return output.Length > 0 ? new AssistantReply(output.Length > 300 ? output[..300] : output, Silent: true) : Done("");
                default: // phrase: по строке — как будто сказали помощнику
                    if (_depth > 3) return new AssistantReply("Команды ссылаются друг на друга по кругу, сэр.", Silent: true);
                    string last = "";
                    _depth++;
                    try
                    {
                        foreach (string line in value.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
                        {
                            AssistantReply sub = await assistant.HandleAsync(line, speak);
                            if (sub.Text.Length > 0) last = sub.Text;
                        }
                    }
                    finally
                    {
                        _depth--;
                    }
                    return new AssistantReply(reply.Length > 0 ? reply : last, Silent: true);
            }
        }
        catch (Exception ex)
        {
            App.LogError(new InvalidOperationException($"Своя команда «{c.Name}» не выполнилась", ex));
            return new AssistantReply("Не получилось выполнить команду «" + c.Name + "», сэр: " + ex.Message, Silent: true);
        }
    }

    private static AssistantReply Done(string reply) =>
        new(reply.Length > 0 ? reply : App.Settings.VoiceAcknowledge ? Personality.Pick(Personality.Acks) : "", Silent: true);

    /// <summary>PowerShell без окна; сказанное после «*» — переменная $text (не вставляется в код — без подмены команды).</summary>
    private static async Task<string> RunPowerShellAsync(string script, string text)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add("[Console]::OutputEncoding=[Text.Encoding]::UTF8; $text = $env:CAPSUL_TEXT; " +
                             script.Replace("{текст}", "$text", StringComparison.OrdinalIgnoreCase).Replace("{text}", "$text", StringComparison.OrdinalIgnoreCase));
        psi.Environment["CAPSUL_TEXT"] = text;
        using Process p = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell не запустился");
        Task<string> read = p.StandardOutput.ReadToEndAsync();
        // поток ошибок тоже читаем: иначе при большом выводе ошибок PowerShell встаёт, заполнив буфер, и команда «висит» 30 секунд
        Task<string> errors = p.StandardError.ReadToEndAsync();
        Task waited = p.WaitForExitAsync();
        if (await Task.WhenAny(waited, Task.Delay(TimeSpan.FromSeconds(30))) != waited)
        {
            try { p.Kill(true); } catch { /* уже закрылся */ }
            throw new TimeoutException("команда работает дольше 30 секунд — остановил");
        }
        string output = (await read).Trim();
        string error = (await errors).Trim();
        // вывода нет, а команда упала — честно сказать, что не вышло (раньше молча отвечало «готово»)
        return output.Length == 0 && p.ExitCode != 0 && error.Length > 0 ? "Ошибка: " + error : output;
    }
}
