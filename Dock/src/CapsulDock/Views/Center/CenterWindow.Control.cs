using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CapsulDock.Services;
using WikarIsland.Services;

namespace CapsulDock.Views;

/// <summary>
/// «Управление» — всё, что раньше было в меню глаз Капсулки, и быстрые действия: микрофон, «усни», мозг, голос,
/// «что у меня на экране», Neural Core, «Не беспокоить», таймер выключения и вкладки панели Капсулы.
/// </summary>
public sealed partial class CenterWindow
{
    private void BuildControlPage(Blocks b, bool capsul)
    {
        if (!capsul)
        {
            b.Section("Капсула");
            b.Add(UI.Hint("Капсула ещё не запущена: сейчас открыта отдельная Wikar Dynamic Capsul, или ядро запускается. " +
                          "Капсула в доке включится сама, как только отдельную закроют (значок в трее → «Выход»)."));
            return;
        }
        AppSettings s = WikarIsland.App.Settings;

        // ---------- микрофон и сон ----------
        b.Section("Микрофон и сон");
        var micState = UI.Hint("");
        var mic = UI.Button("", () =>
        {
            if (!s.VoiceEnabled || WikarIsland.App.Voice.State == VoiceState.Off) Navigate("assistant");
            else WikarIsland.App.Voice.SetMuted(!s.MicMuted);
        }, left: true);
        void SyncMic()
        {
            if (!s.VoiceEnabled || WikarIsland.App.Voice.State == VoiceState.Off)
            {
                mic.Content = "Настроить пробуждение";
                micState.Text = WikarIsland.App.Voice.Problem ?? "Пробуждение по имени не активно. Можно писать в чат.";
                return;
            }
            mic.Content = s.MicMuted ? "Включить микрофон" : "Выключить микрофон";
            micState.Text = s.MicMuted
                ? "Микрофон выключен: Капсулка не слушает слово-активатор, пока его не включат."
                : "Микрофон включён: Капсулка ждёт «" + AssistantName.Name + "».";
        }
        SyncMic();
        void OnVoice() => Dispatcher.BeginInvoke(SyncMic);
        WikarIsland.App.Voice.Changed += OnVoice;
        Unloaded += (_, _) => WikarIsland.App.Voice.Changed -= OnVoice;
        var sleep = UI.Button("Усни", () => WikarIsland.App.Voice.Cancel(), left: true);
        sleep.ToolTip = "Замолчать и перестать слушать — до следующего «" + AssistantName.Name + "» (как «Капсулка, засыпай»)";
        b.Add(new WrapPanel { Children = { mic, sleep } });
        b.Add(micState);

        // ---------- мозг ----------
        b.Section("Мозг");
        var brainNote = UI.Hint("");
        void BrainNote() => brainNote.Text =
            (s.LiveEnabled ? "Сначала отвечает Gemini Live, " : "Отвечает ") + "основной мозг: " + AssistantService.Preset.Name +
            (s.GroqBackup ? "; если он недоступен — подменяет Groq." : ".");
        BrainNote();
        b.Add(UI.Check("Живой разговор через Gemini Live", s.LiveEnabled, v =>
        {
            s.LiveEnabled = v;
            s.Save();
            BrainNote();
        }));
        b.Add(brainNote);
        b.Add(UI.Button("Выбрать основной мозг, ключи и модели…", () => Navigate("brains", "МОЗГ ДЛЯ РАЗГОВОРА"), left: true));

        // ---------- голос ----------
        b.Section("Голос");
        var voices = new ComboBox { MinWidth = 320 };
        foreach ((string id, string name) in SpeechService.Voices) voices.Items.Add(new ComboBoxItem { Content = name, Tag = id });
        voices.SelectedIndex = Math.Max(0, Array.FindIndex(SpeechService.Voices, v => v.id == s.VoiceName));
        voices.SelectionChanged += (_, _) =>
        {
            if ((voices.SelectedItem as ComboBoxItem)?.Tag is not string id || id == s.VoiceName) return;
            s.VoiceName = id;
            s.Save();
            if (s.VoiceGreet) WikarIsland.App.Speech.PrecacheButler(); // фразы дворецкого — новым голосом
        };
        b.Add(UI.Row("Голос Капсулки", voices, UI.Button("Прослушать", async () =>
        {
            try { await WikarIsland.App.Speech.SpeakAsync("Слушаю, сэр."); }
            catch (Exception ex) { Log.Error(ex); }
        })));
        b.Add(UI.Hint("Свой голос Fish Audio, скорость, громкость и приглушение музыки — в разделе «Голос»."));

        // ---------- быстрые действия ----------
        b.Section("Быстрые действия");
        var actions = new WrapPanel();
        if (App.Config.ScreenAskEnabled)
            actions.Children.Add(UI.Button("Что у меня на экране?", () =>
                ScreenAsk.Start("что у меня на экране", ScreenAskRules.DefaultQuestion), left: true));
        actions.Children.Add(UI.Button("Вернуться к диалогу", App.ReturnToChat, left: true));
        actions.Children.Add(UI.Button("Быстрая строка", () => WikarIsland.App.Pill.OpenCommandBar(), left: true));
        b.Add(actions);

        var dnd = UI.Check("Не беспокоить — уведомления не всплывают, Капсулка не заговаривает сама", s.DndManual, v => WikarIsland.App.SetDnd(v));
        b.Add(dnd);
        var dndFor = new WrapPanel { Margin = new Thickness(28, 0, 0, 0) };
        foreach ((int minutes, string title) in new[] { (30, "на 30 мин"), (60, "на 1 ч"), (120, "на 2 ч") })
            dndFor.Children.Add(UI.Button(title, () => WikarIsland.App.SetDndFor(TimeSpan.FromMinutes(minutes)), left: true));
        b.Add(dndFor);

        var timerState = UI.Hint("");
        void TimerText() => timerState.Text = WikarIsland.App.PowerTimer.Active
            ? "Таймер выключения запущен — подробности и отмена во вкладке «Пункт управления»."
            : "Таймер выключения не запущен.";
        TimerText();
        var timer = new WrapPanel();
        foreach ((int minutes, string title) in new[] { (30, "Выключить ПК через 30 мин"), (60, "через 1 ч"), (120, "через 2 ч") })
            timer.Children.Add(UI.Button(title, () =>
            {
                WikarIsland.App.PowerTimer.StartIn(TimeSpan.FromMinutes(minutes), PowerAction.Shutdown);
                TimerText();
            }, left: true));
        timer.Children.Add(UI.Button("Отменить таймер", () =>
        {
            WikarIsland.App.PowerTimer.Cancel();
            TimerText();
        }, left: true));
        b.Add(timer);
        b.Add(timerState);

        // «Не беспокоить» меняется и голосом, и в пункте управления — галочку держим в согласии
        var sync = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        sync.Tick += (_, _) =>
        {
            if (dnd.IsChecked != s.DndManual) dnd.IsChecked = s.DndManual;
            TimerText();
        };
        sync.Start();
        Unloaded += (_, _) => sync.Stop();

        // ---------- панель Капсулы ----------
        b.Section("Инструменты");
        b.Add(UI.Hint("Плеер, заметки, буфер обмена, погода, показатели ПК и ИИ-чаты открываются внутри помощника."));
        var tabs = new WrapPanel();
        foreach ((string tab, string title) in new[]
                 {
                     ("home", "Главная и заметки"), ("control", "Пункт управления"), ("music", "Музыка и видео"), ("weather", "Погода"),
                     ("clipboard", "Буфер обмена"), ("system", "Показатели ПК"), ("chatgpt", "ИИ-чаты"),
                 })
            tabs.Children.Add(UI.Button(title, () => WikarIsland.App.Panel.ShowTab(tab, activate: true), left: true));
        b.Add(tabs);
    }

    /// <summary>«Музыка и видео»: где входить в сервисы и что показывать в доке.</summary>
    private void BuildMusicPage(Blocks b, bool capsul)
    {
        b.Section("Музыкальные сервисы");
        b.Add(UI.Hint("Яндекс Музыка, YouTube Music, Spotify, радио и Discord-бот: вход и выбор сервиса — во вкладке «Музыка» панели Капсулы, " +
                      "прямо в плеере. Капсулка включает музыку во встроенном плеере, если вы вошли в сервис."));
        if (capsul)
            b.Add(UI.Button("Открыть плеер Капсулы", () => WikarIsland.App.Panel.ShowTab("music", activate: true), left: true));
        b.Add(UI.Check("Музыка в доке (что играет сейчас)", App.Config.ShowMusic, v =>
        {
            App.Config.ShowMusic = v;
            App.Config.Save();
            App.RebuildDocks();
        }));
        b.Add(UI.Check("Озвучивать ответы в виджете «Чат с Капсулкой»", App.Config.ChatVoice, v =>
        {
            App.Config.ChatVoice = v;
            App.Config.Save();
        }));
    }
}
