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
/// «Команды помощника»: свои команды (создать, изменить, выключить, удалить), встроенные группы с примерами фраз
/// (группу можно выключить, к команде — добавить свою фразу) и команды плагинов.
/// </summary>
public sealed class CommandsPage : ContentControl
{
    private readonly StackPanel _own = new();

    public CommandsPage()
    {
        var p = new StackPanel();
        var b = new Blocks(p);

        b.Section("Свои команды");
        b.Add(UI.Hint("Фраза — как вы её скажете (без имени помощника). «*» в конце — дальше любые слова, они попадут в {текст}: " +
                               "«найди на озоне *» → сайт https://www.ozon.ru/search/?text={текст}. Свои команды проверяются раньше встроенных."));
        b.Add(_own);
        b.Add(UI.Button("Создать команду…", () => Edit(new UserCommand()), left: true));

        b.Section("Встроенные команды");
        b.Add(UI.Hint("Галочка — группа включена. «+ фраза» — своя фраза для этой команды: например «музон» → «включи музыку». " +
                               "Вопросы, действия в программах и всё остальное понимает мозг — его не выключить."));
        foreach (CommandGroup g in CustomCommands.Groups) b.Add(Group(g));

        if (PluginHost.Plugins.Any(x => x.Running && x.Phrases.Count > 0))
        {
            b.Section("Команды плагинов");
            foreach (PluginInfo info in PluginHost.Plugins.Where(x => x.Running && x.Phrases.Count > 0))
                b.Add(UI.Hint($"{info.Name}: {string.Join(", ", info.Phrases.Select(Quote))}"));
        }

        Content = p;
        RenderOwn();
        CustomCommands.Changed += OnChanged;
        Unloaded += (_, _) => CustomCommands.Changed -= OnChanged;
    }

    private void OnChanged() => Dispatcher.BeginInvoke(RenderOwn);

    private static string Quote(string s) => "«" + s + "»";

    private static string Names(string example) => example.Replace("{имя}", AssistantName.Name, StringComparison.Ordinal);

    private FrameworkElement Group(CommandGroup g)
    {
        var box = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (g.CanDisable)
            box.Children.Add(UI.Check(g.Title, CustomCommands.GroupEnabled(g.Id), v => CustomCommands.SetGroupEnabled(g.Id, v)));
        else
            box.Children.Add(new TextBlock { Text = g.Title + " (всегда включено)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
        var desc = UI.Hint(g.Description);
        desc.Margin = new Thickness(28, 0, 0, 2);
        box.Children.Add(desc);
        var examples = new WrapPanel { Margin = new Thickness(26, 2, 0, 0) };
        foreach (string ex in g.Examples)
        {
            string phrase = Names(ex);
            var chip = new Border
            {
                Background = (Brush)Application.Current.Resources["TileBrush"],
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 3, 4, 3),
                Margin = new Thickness(0, 0, 6, 6),
            };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock { Text = phrase, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            if (g.Id != "wake" && !phrase.Contains('…'))
            {
                var add = new Button
                {
                    Content = "+ фраза",
                    FontSize = 11,
                    Style = UI.ButtonStyle,
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    ToolTip = $"Своя фраза, которая делает то же, что «{phrase}»",
                };
                add.Click += (_, _) => Edit(new UserCommand { Name = phrase, Action = "phrase", Value = phrase });
                line.Children.Add(add);
            }
            chip.Child = line;
            examples.Children.Add(chip);
        }
        box.Children.Add(examples);
        return box;
    }

    private void RenderOwn()
    {
        _own.Children.Clear();
        IReadOnlyList<UserCommand> list = CustomCommands.Commands;
        if (list.Count == 0)
        {
            _own.Children.Add(UI.Hint("Своих команд пока нет."));
            return;
        }
        foreach (UserCommand c in list)
        {
            UserCommand cmd = c;
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var del = UI.Button("Удалить", () =>
            {
                if (MessageBox.Show(Window.GetWindow(this)!, $"Удалить команду «{cmd.Name}»?", "Команды помощника", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    CustomCommands.Remove(cmd.Id);
            });
            var edit = UI.Button("Изменить", () => Edit(Clone(cmd)));
            DockPanel.SetDock(del, Dock.Right);
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(del);
            row.Children.Add(edit);
            var check = UI.Check($"{cmd.Name} — {string.Join(", ", cmd.Phrases.Select(Quote))}", cmd.Enabled, v =>
            {
                cmd.Enabled = v;
                CustomCommands.Upsert(cmd);
            });
            check.ToolTip = Describe(cmd);
            row.Children.Add(check);
            _own.Children.Add(row);
        }
    }

    private static string Describe(UserCommand c) => c.Action switch
    {
        "open" => "Открыть: " + c.Value,
        "url" => "Сайт: " + c.Value,
        "powershell" => "PowerShell: " + c.Value,
        "say" => "Ответить: " + c.Value,
        _ => "Сказать помощнику: " + c.Value.Replace("\n", " → "),
    };

    private static UserCommand Clone(UserCommand c) => new()
    {
        Id = c.Id, Enabled = c.Enabled, Name = c.Name, Phrases = c.Phrases.ToList(), Action = c.Action, Value = c.Value, Reply = c.Reply,
    };

    private void Edit(UserCommand cmd)
    {
        var dlg = new CommandEditDialog(cmd) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true) CustomCommands.Upsert(dlg.Result);
    }
}

/// <summary>Создание и правка своей команды.</summary>
public sealed class CommandEditDialog : GlassWindow
{
    private static readonly (string value, string title)[] Actions =
    {
        ("phrase", "Сказать помощнику"),
        ("open", "Открыть программу или файл"),
        ("url", "Открыть сайт"),
        ("powershell", "PowerShell"),
        ("say", "Просто ответить"),
    };

    public UserCommand Result { get; }

    public CommandEditDialog(UserCommand cmd) : base(cmd.Phrases.Count == 0 && cmd.Value.Length == 0 ? "Новая команда" : "Команда", 560, 640)
    {
        // поля диалога в стиле Центра (тема Капсулы) — и фон с текстом берём из той же темы, иначе в светлой теме не читается
        Foreground = UI.TextBrush;
        if (Content is Border glass) glass.Background = UI.WindowBrush;
        Result = cmd;
        string action = cmd.Action;
        var p = new StackPanel();

        TextBox Box(string text, bool multi = false) => new()
        {
            Style = UI.BoxStyle,
            Text = text,
            AcceptsReturn = multi,
            TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MinHeight = multi ? 70 : 0,
            Margin = new Thickness(0, 4, 0, 0),
        };

        p.Children.Add(new TextBlock { Text = "Название", Margin = new Thickness(0, 4, 0, 0) });
        TextBox name = Box(cmd.Name);
        p.Children.Add(name);

        p.Children.Add(new TextBlock { Text = "Фразы — каждая с новой строки (без имени помощника)", Margin = new Thickness(0, 10, 0, 0) });
        TextBox phrases = Box(string.Join("\n", cmd.Phrases), multi: true);
        p.Children.Add(phrases);

        p.Children.Add(new TextBlock { Text = "Что сделать", Margin = new Thickness(0, 10, 0, 4) });
        var valueTitle = new TextBlock { Margin = new Thickness(0, 10, 0, 0) };
        var valueHint = UI.Hint("");
        TextBox value = Box(cmd.Value, multi: true);
        void Describe()
        {
            (valueTitle.Text, valueHint.Text) = action switch
            {
                "open" => ("Программа, файл или папка", "Путь к .exe, ярлыку, документу или папке. Переменные окружения работают: %USERPROFILE%\\Downloads."),
                "url" => ("Адрес сайта", "Например https://www.youtube.com/results?search_query={текст} — {текст} заменится сказанным после «*»."),
                "powershell" => ("Команда PowerShell", "Выполняется без окна, до 30 секунд. Сказанное после «*» — в переменной $text. " +
                                                     "Если «Ответ» пуст, помощник прочитает вывод команды."),
                "say" => ("Что ответить", "Помощник просто скажет этот текст."),
                _ => ("Что сказать помощнику", "Одна или несколько команд, каждая с новой строки, — как если бы вы сказали их по очереди: " +
                                                "«включи радио джаз», «громкость 30»."),
            };
        }
        Describe();
        p.Children.Add(UI.Choice(Actions, action, v =>
        {
            action = v;
            Describe();
        }));
        p.Children.Add(valueTitle);
        p.Children.Add(value);
        p.Children.Add(valueHint);

        p.Children.Add(new TextBlock { Text = "Ответ (необязательно)", Margin = new Thickness(0, 10, 0, 0) });
        TextBox reply = Box(cmd.Reply);
        p.Children.Add(reply);

        var error = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x8A)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        p.Children.Add(error);

        var ok = new Button { Content = "Сохранить", Style = UI.AccentStyle, IsDefault = false };
        ok.Click += (_, _) =>
        {
            List<string> list = phrases.Text.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();
            if (list.Count == 0)
            {
                error.Text = "Нужна хотя бы одна фраза.";
                return;
            }
            if (value.Text.Trim().Length == 0 && action != "say")
            {
                error.Text = "Заполните, что сделать.";
                return;
            }
            Result.Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : list[0];
            Result.Phrases = list;
            Result.Action = action;
            Result.Value = value.Text.Trim();
            Result.Reply = reply.Text.Trim();
            DialogResult = true;
        };
        var cancel = new Button { Content = "Отмена", Style = UI.ButtonStyle, Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => DialogResult = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        p.Children.Add(buttons);

        Body.Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
