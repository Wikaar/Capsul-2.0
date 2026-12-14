using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CapsulDock.Services;
using WikarIsland.Services;
using WikarIsland.Services.Habits;
using WikarIsland.Services.Learning;

namespace CapsulDock.Views;

/// <summary>
/// Привычки и обучение для раздела «Память и обучение»: переключатели журнала, карточек и голосовых вопросов, тихие часы,
/// пороги, список найденных привычек и выученных правил и команд с удалением каждого, полная очистка.
/// </summary>
internal static class LearningPage
{
    private static AppSettings S => WikarIsland.App.Settings;

    public static void Fill(Blocks b, FrameworkElement owner)
    {
        var habitsList = new StackPanel();
        var rulesList = new StackPanel();
        var status = UI.Hint("");
        var styleText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

        void Refresh()
        {
            if (!owner.Dispatcher.CheckAccess())
            {
                owner.Dispatcher.BeginInvoke(Refresh);
                return;
            }
            FillHabits(habitsList);
            FillRules(rulesList);
            status.Text = !S.HabitsLog
                ? "Журнал выключен: Капсулка не замечает привычки. Найденное раньше остаётся, пока его не удалить."
                : $"В журнале записей: {ActivityLog.Count()}. Найдено привычек: {HabitSuggester.Patterns.Count}. Анализ — раз в сутки в фоне; " +
                  $"привычка появляется, когда повторилась не меньше {S.HabitMinRepeats} разных дней.";
            int st = S.LearningStyle;
            styleText.Text = st <= -2 ? $"Сейчас: короче ({st})" : st >= 2 ? $"Сейчас: подробнее (+{st})" : $"Сейчас: обычный ({st:+0;-0;0})";
        }

        // ---------- привычки ----------
        b.Section("Привычки");
        b.Add(UI.Check("Вести журнал активности: программы, игры, голосовые команды", S.HabitsLog, v =>
        {
            S.HabitsLog = v;
            S.Save();
            Refresh();
        }));
        b.Add(UI.Hint("В журнал попадают только имена программ и время: без заголовков и содержимого окон, буфера обмена, паролей и ключей. " +
                      "Хранится только на этом компьютере: " + ActivityLog.FilePath + ". Записи старше 90 дней сворачиваются в статистику."));
        b.Add(UI.Check("Подсказки карточкой над глазами и строкой «Предложения» в Launchpad", S.HabitCards, v =>
        {
            S.HabitCards = v;
            S.Save();
        }));
        b.Add(UI.Check("Голосовые вопросы: «Сэр, пятница, вечер. Запустить Valheim и Discord?», ответ без слова-активатора", S.HabitVoice, v =>
        {
            S.HabitVoice = v;
            S.Save();
        }));
        b.Add(UI.Hint("Ответы: «да», «давай», «нет», «не сейчас», «только Discord», «не предлагай больше». Голосом не спрашиваю в игре, на полном экране, " +
                      "при выключенном микрофоне, во время звонка в Discord, в «Не беспокоить» и полчаса после «засыпай». " +
                      "В любой момент: «что я обычно делаю в это время?», «не предлагай мне это больше»."));

        var quiet = new StackPanel { Orientation = Orientation.Horizontal };
        quiet.Children.Add(TimeBox(S.HabitQuietFrom, v => S.HabitQuietFrom = v));
        quiet.Children.Add(new TextBlock { Text = "до", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        quiet.Children.Add(TimeBox(S.HabitQuietTo, v => S.HabitQuietTo = v));
        b.Add(UI.Row("Тихие часы: с", quiet, null));
        b.Add(UI.Row("Привычка — не меньше",
            Combo(new[] { 2, 3, 4, 5, 7, 10 }, S.HabitMinRepeats, x => $"{x} разных дней", v =>
            {
                S.HabitMinRepeats = v;
                S.Save();
            }), null));
        b.Add(UI.Row("И не реже чем",
            Combo(new[] { 40, 50, 60, 70, 80, 90 }, (int)Math.Round(S.HabitMinConfidence * 100), x => $"в {x} % таких дней", v =>
            {
                S.HabitMinConfidence = v / 100.0;
                S.Save();
            }), null));
        b.Add(UI.Row("Подсказка не чаще чем раз в",
            Combo(new[] { 15, 30, 60, 120, 240 }, S.HabitIntervalMinutes, x => x < 60 ? $"{x} минут" : x == 60 ? "час" : $"{x / 60} часа", v =>
            {
                S.HabitIntervalMinutes = v;
                S.Save();
            }), null));
        b.Add(status);
        b.Add(UI.Button("Пересчитать привычки сейчас", () => System.Threading.Tasks.Task.Run(() =>
        {
            HabitSuggester.Analyze();
            Refresh();
        }), left: true));

        b.Section("Найденные привычки");
        b.Add(UI.Hint("Отказ снижает вес привычки, три отказа подряд отключают её. ✕ удаляет привычку совсем."));
        b.Add(habitsList);

        // ---------- обучение в общении ----------
        b.Section("Обучение в общении");
        b.Add(UI.Check("Учиться на поправках и просьбах «короче» / «подробнее»", S.LearningEnabled, v =>
        {
            S.LearningEnabled = v;
            S.Save();
        }));
        b.Add(UI.Hint("Поправки («нет, я имел в виду…», «делай по-другому») становятся правилами, и мозг получает те, что подходят к команде. " +
                      "Разбор — через Groq, как у долгой памяти: нужен ключ Groq."));
        b.Add(UI.Check("Запоминать переформулировки: команда не распозналась, а другими словами сработала — «мои слова → действие» в свои команды",
            S.LearningPhrases, v =>
            {
                S.LearningPhrases = v;
                S.Save();
            }));
        b.Add(UI.Check("Подсказывать мозгу, что открыто и что вы обычно делаете в это время (коротко, только имена программ)", S.LearningContext, v =>
        {
            S.LearningContext = v;
            S.Save();
        }));
        b.Add(UI.Row("Стиль ответов", styleText, UI.Button("Сбросить", () =>
        {
            S.LearningStyle = 0;
            S.Save();
            Refresh();
        })));

        b.Section("Выученные правила и команды");
        b.Add(rulesList);
        b.Add(UI.Button("Открыть файл правил", () =>
        {
            string file = Path.Combine(LongMemory.Folder, "Правила.md");
            if (File.Exists(file))
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Error(ex); }
            }
            else
            {
                UI.Open(LongMemory.Folder);
            }
        }, left: true));

        // ---------- очистка ----------
        b.Section("Очистка");
        b.Add(UI.Hint("Удаляет журнал активности, найденные привычки, выученные правила и команды и стиль ответов. Долгая память («Память.md») остаётся."));
        b.Add(UI.Button("Очистить всё", () =>
        {
            if (MessageBox.Show("Удалить журнал активности, привычки, выученные правила, выученные команды и стиль ответов? Это нельзя отменить.",
                    "Память и обучение", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            HabitSuggester.ClearAll();
            LearningService.ClearAll();
            Refresh();
        }, left: true));

        Action onChange = Refresh;
        HabitSuggester.Changed += onChange;
        LearningService.Changed += onChange;
        owner.Unloaded += (_, _) =>
        {
            HabitSuggester.Changed -= onChange;
            LearningService.Changed -= onChange;
        };
        Refresh();
    }

    private static void FillHabits(StackPanel list)
    {
        list.Children.Clear();
        IReadOnlyList<HabitPattern> patterns = HabitSuggester.Patterns;
        if (patterns.Count == 0)
        {
            list.Children.Add(UI.Hint("Пока ничего: нужно несколько дней журнала."));
            return;
        }
        foreach (HabitPattern p in patterns.OrderBy(p => p.Type).ThenBy(p => p.Day).ThenBy(p => p.Slot))
        {
            HabitState? s = HabitSuggester.StateOf(p.Key);
            string state = s?.Disabled == true ? " · отключена"
                : p.Type != "voice" && s != null && s.Weight < 1 ? $" · вес {s.Weight:0.##}" : "";
            string text = $"{HabitSuggester.Describe(p)} ({Math.Round(p.Confidence * 100)} %, {p.Support} раз){state}";
            var buttons = new List<FrameworkElement>();
            string key = p.Key;
            if (s?.Disabled == true) buttons.Add(UI.Button("Включить", () => HabitSuggester.Enable(key)));
            buttons.Add(UI.Button("✕", () => HabitSuggester.Forget(key)));
            list.Children.Add(Item(text, buttons));
        }
    }

    private static void FillRules(StackPanel list)
    {
        list.Children.Clear();
        List<LearnedRule> rules = LearningService.Rules();
        IReadOnlyList<UserCommand> commands = LearningService.LearnedCommands;
        if (rules.Count == 0 && commands.Count == 0)
        {
            list.Children.Add(UI.Hint("Пока ничего не выучено."));
            return;
        }
        foreach (LearnedRule r in rules)
            list.Children.Add(Item("Правило: " + r.Line, new FrameworkElement[] { UI.Button("✕", () => LearningService.RemoveRule(r)) }));
        foreach (UserCommand c in commands)
        {
            string id = c.Id;
            list.Children.Add(Item($"Команда: «{string.Join("», «", c.Phrases)}» → «{c.Value}»", new FrameworkElement[]
            {
                UI.Button("✕", () =>
                {
                    CustomCommands.Remove(id);
                    FillRules(list);
                }),
            }));
        }
    }

    /// <summary>Строка списка: текст переносится, кнопки справа.</summary>
    private static FrameworkElement Item(string text, IEnumerable<FrameworkElement> buttons)
    {
        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 3, 0, 3) };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (FrameworkElement btn in buttons) panel.Children.Add(btn);
        DockPanel.SetDock(panel, Dock.Right);
        row.Children.Add(panel);
        row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static TextBox TimeBox(string value, Action<string> set)
    {
        TextBox box = UI.Box(value);
        box.Width = 70;
        box.Margin = new Thickness(0, 0, 8, 0);
        box.ToolTip = "ЧЧ:ММ";
        box.LostFocus += (_, _) =>
        {
            if (TimeSpan.TryParseExact(box.Text.Trim(), @"h\:mm", CultureInfo.InvariantCulture, out TimeSpan t) && t < TimeSpan.FromDays(1))
            {
                value = $"{t:hh\\:mm}";
                box.Text = value;
                set(value);
                S.Save();
            }
            else
            {
                box.Text = value;
            }
        };
        return box;
    }

    private static ComboBox Combo(int[] values, int current, Func<int, string> label, Action<int> set)
    {
        var combo = new ComboBox { Width = 220 };
        int pick = values.OrderBy(v => Math.Abs(v - current)).First();
        foreach (int v in values) combo.Items.Add(new ComboBoxItem { Content = label(v), Tag = v, IsSelected = v == pick });
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: int v }) set(v);
        };
        return combo;
    }
}
