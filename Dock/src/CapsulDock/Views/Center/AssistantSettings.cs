using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CapsulDock.Services;
using WikarIsland.Services;

namespace CapsulDock.Views;

/// <summary>
/// Страницы «Центра Капсулы» про помощника: микрофон, имя (слово-активатор) и пол, язык ввода; долгая память;
/// DLL-плагины и их собственные страницы настроек. Применяются сразу.
/// </summary>
internal static class AssistantSettings
{
    private static AppSettings S => WikarIsland.App.Settings;

    /// <summary>«Помощник»: микрофон, имя и пол, язык ввода.</summary>
    public static void FillAssistant(Blocks b, FrameworkElement owner)
    {
        // ---------- микрофон ----------
        b.Section("Микрофон");
        var mic = UI.Check("Микрофон включён — помощник слушает слово-активатор", !S.MicMuted, v => WikarIsland.App.Voice.SetMuted(!v));
        b.Add(mic);
        b.Add(UI.Hint("Выключить можно и в разделе «Управление», в трее, кнопкой в чате или голосом: «выключи микрофон». " +
                               "Включить — там же или горячей клавишей помощника (" + S.VoiceHotkey + ")."));
        void SyncMic() => owner.Dispatcher.BeginInvoke(() =>
        {
            if (mic.IsChecked != !S.MicMuted) mic.IsChecked = !S.MicMuted;
        });
        WikarIsland.App.Voice.Changed += SyncMic;
        owner.Unloaded += (_, _) => WikarIsland.App.Voice.Changed -= SyncMic;

        // ---------- имя и пол ----------
        b.Section("Имя и пол");
        var name = new TextBox { Style = UI.BoxStyle, Text = S.AssistantName, Width = 220 };
        var nameNote = UI.Hint("");
        void NameNote()
        {
            string n = name.Text.Trim();
            nameNote.Text = n.Length == 0 || AssistantName.IsBuiltInName(n)
                ? "Сейчас — «Капсулка» (и Капсуль, Капсула, Капс). Своё имя станет словом-активатором."
                : $"Слово-активатор — «{n}». Офлайн-распознавание может не знать редкое имя: если помощник не откликается, " +
                  "выберите имя попроще или оставьте отклик на «Капсулка» ниже. Имя берётся и в подсказку мозгу.";
        }
        NameNote();
        var applyName = UI.Button("Сохранить имя", () =>
        {
            S.AssistantName = name.Text.Trim();
            S.Save();
            AssistantIdentity.Apply();
            NameNote();
        });
        b.Add(UI.Row("Имя помощника", name, applyName));
        b.Add(nameNote);
        b.Add(UI.Check("Откликаться и на «Капсулка»", S.AssistantKeepBuiltInName, v =>
        {
            S.AssistantKeepBuiltInName = v;
            S.Save();
            AssistantIdentity.Apply();
        }));

        var genderNote = UI.Hint("");
        b.Add(UI.Row("Пол", UI.Choice(new[] { ("", "Как в файле личности"), ("male", "Мужской"), ("female", "Женский") }, S.AssistantGender, v =>
        {
            S.AssistantGender = v;
            S.Save();
            string? voice = AssistantIdentity.MatchVoiceToGender();
            genderNote.Text = voice != null ? "Подобран голос того же пола: " + voice + "." : "Голос не менялся.";
        }), null));
        b.Add(UI.Hint("Пол — как помощник говорит о себе («я готов» / «я готова») и какой голос ему подходит. " +
                               "Свой голос Fish Audio не меняется — он ваш."));
        b.Add(genderNote);

        // ---------- язык ввода ----------
        b.Section("Язык ввода");
        var langNote = UI.Hint("");
        void LangNote() => langNote.Text = S.InputLanguage == "de"
            ? (VoiceService.GermanModelAvailable
                ? "Говорите по-немецки: слово-активатор и команды распознаются на немецком (офлайн-модель Vosk и Whisper). " +
                  "Быстрые команды — русские, немецкие фразы понимает мозг; отвечает по-русски, если не попросить иначе."
                : "Немецкой офлайн-модели в этой сборке нет — слово-активатор пока слушается по-русски, Whisper — по-немецки.")
            : "Говорите по-русски.";
        LangNote();
        b.Add(UI.Row("Я говорю", UI.Choice(new[] { ("ru", "Русский"), ("de", "Deutsch") }, S.InputLanguage, v =>
        {
            S.InputLanguage = v;
            S.Save();
            WikarIsland.App.Voice.ReloadLanguage();
            LangNote();
        }), null));
        b.Add(langNote);
    }

    /// <summary>«Память и обучение»: запоминать самой, без «запомни».</summary>
    public static void FillMemory(Blocks b)
    {
        b.Section("Долгая память");
        b.Add(UI.Check("Запоминать сама — без «запомни» и без переспроса", S.MemoryDirect, v =>
        {
            S.MemoryDirect = v;
            S.Save();
        }));
        b.Add(UI.Hint("Факты о вас из разговоров (Groq разбирает их после беседы) сразу попадают в «Память», а мозг сам вызывает " +
                               "«запомнить», когда вы рассказываете о себе. Выключено — найденное ждёт во «Входящих». " +
                               "Пароли, ключи и номера карт не запоминаются. Папка памяти: " + LongMemory.Folder));
        b.Add(UI.Button("Открыть папку памяти", () => UI.Open(LongMemory.Folder), left: true));
    }

    /// <summary>«Плагины»: список со включением; у плагина со своей страницей — кнопка «Настройки».</summary>
    public static void FillPlugins(Blocks b, FrameworkElement owner, Action<PluginInfo> openPage)
    {
        // ---------- плагины ----------
        b.Section("Плагины");
        var plugins = new StackPanel();
        b.Add(plugins);
        void RenderPlugins() => owner.Dispatcher.BeginInvoke(() =>
        {
            plugins.Children.Clear();
            IReadOnlyList<PluginInfo> list = PluginHost.Plugins;
            if (list.Count == 0) plugins.Children.Add(UI.Hint("Плагинов нет. Положите папку плагина (его DLL) в папку плагинов и нажмите «Найти новые»."));
            foreach (PluginInfo info in list)
            {
                string id = info.Id;
                var row = new DockPanel { LastChildFill = true };
                if (info.HasSettings)
                {
                    PluginInfo current = info;
                    Button open = UI.Button("Настройки", () => openPage(current));
                    DockPanel.SetDock(open, Dock.Right);
                    row.Children.Add(open);
                }
                row.Children.Add(UI.Check($"{info.Name} {info.Version}", info.Enabled, v => PluginHost.SetEnabled(id, v)));
                plugins.Children.Add(row);
                string details = info.Description;
                if (info.Phrases.Count > 0) details += (details.Length > 0 ? " " : "") + "Фразы: " + string.Join(", ", info.Phrases.Take(6)) + ".";
                if (info.Error != null) details += (details.Length > 0 ? " " : "") + "Ошибка: " + info.Error;
                if (details.Length > 0)
                {
                    var hint = UI.Hint(details);
                    hint.Margin = new Thickness(28, 0, 0, 4);
                    plugins.Children.Add(hint);
                }
            }
        });
        RenderPlugins();
        PluginHost.Changed += RenderPlugins;
        owner.Unloaded += (_, _) => PluginHost.Changed -= RenderPlugins;
        var pluginButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        pluginButtons.Children.Add(UI.Button("Папка плагинов", () => UI.Open(PluginHost.Folder), left: true));
        pluginButtons.Children.Add(UI.Button("Найти новые", PluginHost.LoadAll, left: true));
        b.Add(pluginButtons);
        b.Add(UI.Hint("Плагин — библиотека .NET (C#), которая ссылается на CapsulDock.PluginApi.dll (лежит рядом с CapsulDock.exe): " +
                               "добавляет голосовые команды, виджеты, инструменты мозга и свою страницу в этом разделе. Пример и инструкция — в папке plugins репозитория Capsul-Dock. " +
                               "Плагины выполняют свой код с вашими правами — ставьте только те, которым доверяете."));
    }
}
