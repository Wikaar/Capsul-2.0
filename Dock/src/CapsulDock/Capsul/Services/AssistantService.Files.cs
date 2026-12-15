using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WikarIsland.Services;

/// <summary>
/// Файлы в чате и картинки по просьбе:
/// документы (Word, Excel, PDF, текст) — их текст уходит любому мозгу: изучить, сравнить, перевести, сделать по ним новое;
/// картинки разбирает и рисует ChatGPT (вход в аккаунт, без ключа API) — у него есть зрение и генерация изображений.
/// </summary>
public sealed partial class AssistantService
{
    /// <summary>Сколько текста одного файла отдаём мозгу (Groq считает токены в минуту — больше не влезет).</summary>
    private const int FileBudget = 12000;

    /// <summary>Куда сохраняются нарисованные картинки: Изображения\Капсула.</summary>
    public static string ImagesFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Капсула");

    /// <summary>Рисовать умеет только ChatGPT по входу в аккаунт.</summary>
    public static bool CanDraw => CodexBrain.SignedIn;

    public const string NeedChatGptForImages =
        "Картинки разбирает и рисует мозг ChatGPT — войдите в аккаунт ChatGPT в настройках Капсулки (раздел «Мозг»), ключ API не нужен.";

    /// <summary>Фраза — просьба нарисовать? Возвращает, что рисовать (без «нарисуй»), иначе null. Разбор — в DrawPhrases.</summary>
    public static string? ImageRequest(string text) => DrawPhrases.Request(text);

    /// <summary>Спросить мозг напрямую, мимо быстрых команд (для плагинов). Ответ — текстом.</summary>
    public async Task<string> AskBrainAsync(string prompt)
    {
        if (!AiConfigured) return "Мозг помощника не подключён.";
        AssistantReply r = await AskAiAsync(prompt);
        return r.Text;
    }

    /// <summary>Сообщение из чата с прикреплёнными файлами.</summary>
    public async Task<AssistantReply> AskWithFilesAsync(string text, IReadOnlyList<string> files, Action<string>? speak)
    {
        var images = files.Where(DocumentText.IsImage).ToList();
        var docs = files.Where(f => !DocumentText.IsImage(f)).ToList();
        string ask = text.Trim().Length > 0 ? text.Trim() : "Изучи прикреплённые файлы и коротко расскажи, что в них.";
        LastUserUtterance = ask;
        App.LogVoice($"Чат: «{ask}» + файлы: {string.Join(", ", files.Select(Path.GetFileName))}");

        var sb = new StringBuilder();
        sb.Append("Сообщение из текстового чата — ответ читают глазами: можно абзацами, но без markdown, таблиц и кода, если о них не просили. ");
        sb.Append("Если просят перевести — переведи полностью; сравнить — назови сходства и различия; сделать по файлу новый текст — напиши его целиком.\n\n");
        sb.Append(ask);
        foreach (string doc in docs)
        {
            string body = await Task.Run(() => DocumentText.Extract(doc, FileBudget));
            sb.Append("\n\n=== Файл «").Append(Path.GetFileName(doc)).Append("» ===\n");
            sb.Append(body.Length > 0 ? body : "(текста в файле не нашлось: скан, картинка или незнакомый формат)");
        }
        if (images.Count > 0)
            sb.Append("\n\nПрикреплены картинки: ").Append(string.Join(", ", images.Select(Path.GetFileName))).Append('.');

        if (images.Count > 0)
        {
            if (!CanDraw) return new AssistantReply(NeedChatGptForImages, Silent: true);
            var splitter = speak != null ? new SentenceSplitter(speak) : null;
            try
            {
                string answer = await CodexBrain.AskAsync(sb.ToString(), ChatGptInstructions, splitter == null ? null : splitter.Push,
                    CancellationToken.None, images);
                splitter?.Flush();
                return new AssistantReply(answer.Trim().Length > 0 ? answer.Trim() : "Посмотрел, сэр.", Spoken: splitter?.Emitted == true);
            }
            catch (Exception ex)
            {
                App.LogError(new InvalidOperationException("ChatGPT не разобрал картинку", ex));
                return new AssistantReply(CodexBrain.Explain(ex), Silent: true);
            }
        }
        if (!AiConfigured) return new AssistantReply("Чтобы изучать файлы, подключите мозг Капсулки в настройках.", Silent: true);
        return await AskAiAsync(sb.ToString(), speak);
    }

    /// <summary>
    /// Нарисовать картинку через ChatGPT (инструмент генерации изображений Codex). Возвращает путь к PNG в «Изображения\Капсула».
    /// Картинку ловим тремя способами: из события хода (base64 или путь), из пути в ответе, из папки Codex со свежими картинками.
    /// </summary>
    public static async Task<string> GenerateImageAsync(string what, CancellationToken token = default)
    {
        if (!CanDraw) throw new InvalidOperationException(NeedChatGptForImages);
        Directory.CreateDirectory(ImagesFolder);
        DateTime started = DateTime.Now.AddSeconds(-2);
        string? saved = null;
        App.LogVoice($"Рисую: «{what}»");

        void OnItem(JsonObject item)
        {
            if (saved != null) return;
            try
            {
                saved = FindImage(item, what);
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }

        string prompt =
            "Сгенерируй изображение встроенным инструментом генерации изображений (image generation) по описанию: «" + what + "». " +
            "Ничего не уточняй и не спрашивай — сразу рисуй, описание переведи на английский сам, если так лучше. " +
            "Если сохранил файл — в ответе напиши полный путь к нему. " +
            "Если инструмента генерации изображений у тебя нет — ответь ровно: НЕТ_ГЕНЕРАЦИИ.";
        string answer = await CodexBrain.AskAsync(prompt, ChatGptInstructions, null, token, null, OnItem);

        if (saved == null)
        {
            // путь к файлу в ответе
            foreach (Match m in Regex.Matches(answer, @"[A-Za-z]:\\[^\r\n""'<>|*?]+?\.(?:png|jpe?g|webp)", RegexOptions.IgnoreCase))
                if (File.Exists(m.Value))
                {
                    saved = CopyToFolder(m.Value, what);
                    break;
                }
        }
        if (saved == null)
        {
            // свежая картинка в папке Codex (generated_images и т. п.)
            try
            {
                string? fresh = Directory.EnumerateFiles(CodexBrain.CodexHome, "*.*", SearchOption.AllDirectories)
                    .Where(f => DocumentText.IsImage(f) && File.GetLastWriteTime(f) >= started)
                    .OrderByDescending(File.GetLastWriteTime)
                    .FirstOrDefault();
                if (fresh != null) saved = CopyToFolder(fresh, what);
            }
            catch (Exception ex)
            {
                App.LogError(ex);
            }
        }
        if (saved != null)
        {
            App.LogVoice($"  нарисовано: {saved}");
            return saved;
        }
        if (answer.Contains("НЕТ_ГЕНЕРАЦИИ", StringComparison.Ordinal))
            throw new InvalidOperationException("ChatGPT в этой версии Codex не умеет рисовать. Обновите Codex в настройках мозга ChatGPT.");
        throw new InvalidOperationException("ChatGPT не вернул картинку" + (answer.Trim().Length > 0 ? ": " + answer.Trim() : "."));
    }

    /// <summary>Картинка в событии Codex: путь к существующему файлу или base64 PNG/JPEG в любом поле.</summary>
    private static string? FindImage(JsonNode? node, string what)
    {
        switch (node)
        {
            case JsonObject o:
                foreach ((string _, JsonNode? v) in o)
                    if (FindImage(v, what) is { } found) return found;
                return null;
            case JsonArray a:
                foreach (JsonNode? v in a)
                    if (FindImage(v, what) is { } found) return found;
                return null;
            case JsonValue v when v.TryGetValue(out string? s) && s != null:
                if (s.Length < 600 && DocumentText.IsImage(s) && File.Exists(s)) return CopyToFolder(s, what);
                string b64 = s.StartsWith("data:image", StringComparison.Ordinal) && s.IndexOf(',') is var comma and > 0 ? s[(comma + 1)..] : s;
                if (b64.Length > 2000 && (b64.StartsWith("iVBOR", StringComparison.Ordinal) || b64.StartsWith("/9j/", StringComparison.Ordinal)))
                {
                    byte[] bytes = Convert.FromBase64String(b64);
                    string path = NewPath(what, b64.StartsWith("/9j/", StringComparison.Ordinal) ? ".jpg" : ".png");
                    File.WriteAllBytes(path, bytes);
                    return path;
                }
                return null;
            default:
                return null;
        }
    }

    private static string CopyToFolder(string source, string what)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(source))?.Equals(ImagesFolder, StringComparison.OrdinalIgnoreCase) == true) return source;
        string path = NewPath(what, Path.GetExtension(source));
        File.Copy(source, path, overwrite: false);
        return path;
    }

    /// <summary>Имя файла по описанию: «кот в шляпе 2026-12-10 06-15.png».</summary>
    private static string NewPath(string what, string ext)
    {
        string name = Regex.Replace(what, @"[^\p{L}\p{Nd} \-]", "").Trim();
        if (name.Length > 40) name = name[..40].Trim();
        if (name.Length == 0) name = "картинка";
        string baseName = $"{name} {DateTime.Now:yyyy-MM-dd HH-mm-ss}";
        string path = Path.Combine(ImagesFolder, baseName + ext);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(ImagesFolder, $"{baseName} ({i}){ext}");
        return path;
    }
}
