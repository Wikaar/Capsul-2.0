using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Capsule.Desktop;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Настройки окна помощника (чат и диктовка), раньше жившие отдельным разделом «Чат и диктовка».
/// Провайдер текстового чата — в «Моделях для команд», язык окна, языки диктовки и словарь — в «Помощнике».
/// Голос Fish Audio один на всю программу и задаётся в разделе «Голос».
/// </summary>
internal static class ChatSettings
{
    /// <summary>«Модели для команд»: кто отвечает в текстовом чате окна помощника.</summary>
    public static void FillProvider(Blocks b, MainWindow window)
    {
        CapsuleSettings s = window.CurrentSettings;
        b.Section("Текстовый чат в окне помощника");
        var provider = UI.Box(s.ProviderName);
        var endpoint = UI.Box(s.BaseUrl);
        var model = UI.Box(s.Model);
        b.Add(UI.Row("Провайдер", provider, null));
        b.Add(UI.Row("URL API (совместимый с OpenAI)", endpoint, null));
        b.Add(UI.Row("Модель", model, null));
        b.Add(UI.Hint("Codex — вход через аккаунт ChatGPT (кнопка в окне помощника). Gemini CLI: провайдер «Gemini CLI», модель " +
                      "gemini-2.5-flash или gemini-2.5-pro; один раз запустите gemini в PowerShell для входа. " +
                      "Для других провайдеров ключ задаётся переменной окружения CAPSULE_AI_API_KEY."));
        var tools = UI.Check("Разрешить локальные инструменты агента (время, состояние ПК, открыть и закрыть приложение)", s.EnableAgentTools, _ => { });
        b.Add(tools);
        var note = UI.Hint("");
        b.Add(UI.Button("Сохранить", () =>
        {
            if (!Uri.TryCreate(endpoint.Text.Trim(), UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                note.Text = "Укажите корректный адрес HTTP или HTTPS.";
                return;
            }
            if (string.IsNullOrWhiteSpace(provider.Text) || string.IsNullOrWhiteSpace(model.Text))
            {
                note.Text = "Укажите провайдера и модель.";
                return;
            }
            Apply(window, window.CurrentSettings with
            {
                ProviderName = provider.Text.Trim(),
                BaseUrl = uri.ToString().TrimEnd('/'),
                Model = model.Text.Trim(),
                EnableAgentTools = tools.IsChecked == true,
            }, note, $"Сохранено: {provider.Text.Trim()} / {model.Text.Trim()}.");
        }, left: true));
        b.Add(note);
    }

    /// <summary>«Помощник»: язык окна, язык диктовки и личный словарь произношения.</summary>
    public static void FillDictation(Blocks b, MainWindow window)
    {
        CapsuleSettings s = window.CurrentSettings;
        b.Section("Окно помощника и диктовка");
        var note = UI.Hint("");
        b.Add(UI.Row("Язык окна", UI.Choice(new[] { ("ru", "Русский"), ("en", "English") }, s.Language, v =>
            Apply(window, window.CurrentSettings with { Language = v }, note, "Язык окна сохранён.")), null));
        string primary = s.PrimarySpeechCulture.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "ru-RU";
        b.Add(UI.Row("Диктовка сначала на", UI.Choice(new[] { ("ru-RU", "Русском"), ("en-US", "English") }, primary, v =>
            Apply(window, window.CurrentSettings with
            {
                PrimarySpeechCulture = v,
                SecondarySpeechCulture = v == "ru-RU" ? "en-US" : "ru-RU",
            }, note, "Язык диктовки сохранён.")), null));
        b.Add(UI.Hint("Диктовка распознаётся на этом компьютере моделью Vosk. Кнопка RU / EN в окне помощника переключает язык на ходу; " +
                      "автоопределения языка нет."));

        b.Add(UI.Hint("Личный словарь произношения: один вариант на строку, «произнесённое = точное имя». Например: вандерер = Wanderer"));
        var dictionary = new TextBox
        {
            Style = UI.BoxStyle,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 90,
            MaxWidth = 640,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 6, 0, 0),
            Text = string.Join(Environment.NewLine, s.VoiceDictionary.Select(x => $"{x.Key} = {x.Value}")),
        };
        b.Add(dictionary);
        b.Add(UI.Button("Сохранить словарь", () =>
        {
            Dictionary<string, string> parsed = ParseDictionary(dictionary.Text, out int skipped);
            string done = $"Словарь сохранён: {parsed.Count} слов.";
            if (skipped > 0) done += $" Пропущено строк без «=»: {skipped} — допишите их в виде «произнесённое = имя».";
            Apply(window, window.CurrentSettings with { VoiceDictionary = parsed }, note, done);
        }, left: true));
        b.Add(note);
    }

    internal static Dictionary<string, string> ParseDictionary(string text, out int skipped)
    {
        skipped = 0;
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = line.IndexOf('=');
            if (line.Trim().Length == 0) continue;
            if (separator <= 0 || separator == line.Length - 1)
            {
                skipped++;
                continue;
            }
            string alias = line[..separator].Trim();
            string canonical = line[(separator + 1)..].Trim();
            if (alias.Length > 0 && canonical.Length > 0) result[alias] = canonical;
            else skipped++;
        }
        return result;
    }

    private static async void Apply(MainWindow window, CapsuleSettings next, TextBlock note, string done)
    {
        try
        {
            await window.ApplySettingsAsync(next);
            note.Text = done;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            note.Text = "Не удалось сохранить: " + ex.Message;
        }
    }
}
