using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CapsulDock.Services;

namespace CapsulDock.Views;

/// <summary>
/// Настройки дока для «Центра Капсулы»: каждый метод Fill… дописывает блоки в свою страницу (раньше всё это было
/// одной длинной колонкой окна «Настройки Capsul Dock»). Применяются сразу.
/// </summary>
internal static partial class DockSettings
{
    private static DockConfig C => App.Config;

    /// <summary>«Основные»: запуск вместе с Windows.</summary>
    public static void FillGeneral(Blocks b)
    {
        b.Section("Запуск");
        b.Add(Check("Запускать вместе с Windows", C.AutoStart, v =>
        {
            C.AutoStart = v;
            C.Save();
            AutoStart.Apply(v);
        }));
    }

    /// <summary>«Основные»: резервная копия всех настроек.</summary>
    public static void FillGeneralMid(Blocks b)
    {
        b.Section("Резервная копия настроек");
        b.Add(BackupSettings());
    }

    /// <summary>«Основные» → «Дополнительно»: датчик температуры и где лежит файл настроек.</summary>
    public static void FillGeneralMore(Blocks b)
    {
        b.Section("Датчик температуры процессора");
        b.Add(SensorSettings());

        b.Section("Файл настроек");
        b.Add(Hint("Все настройки Дока и Капсулы — в одном файле: " + SettingsStore.FilePath + ". " +
                   "Старые отдельные файлы (config.json, Capsul\\settings.json, ewelink.json) после переноса лежат рядом с окончанием .bak."));
        b.Add(UI.Button("Показать в папке", () =>
        {
            try
            {
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + SettingsStore.FilePath + "\"");
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }, left: true));
    }

    /// <summary>«Док и панель»: значки, мониторы, положение, поведение, стопки, поиск, обзор окон, быстрый просмотр, раскладки.</summary>
    public static void FillDock(Blocks b)
    {
        b.Section("Оформление");
        b.Add(SliderRow("Прозрачность панели и окна ИИ", 0, Capsule.Neural.GlassSurface.MaxTransparency,
            C.GlassTransparency, v => $"{v:0}%", v =>
            {
                C.GlassTransparency = (int)Math.Round(v);
                App.RefreshGlass();
                C.Save();
            }));
        b.Add(Hint("0% — сплошной фон. Размытие окна зависит от версии Windows и системных эффектов прозрачности."));
        b.Section("Значки");
        b.Add(SliderRow("Размер", 32, 80, C.IconSize, v => $"{v:0} px", v =>
        {
            C.IconSize = Math.Round(v);
            ApplyDock();
        }));
        b.Add(Check("Увеличение под курсором, как в macOS", C.Magnify, v =>
        {
            C.Magnify = v;
            ApplyDock();
        }));
        b.Add(SliderRow("Сила увеличения", 1.2, 2.2, C.MagnifyScale, v => $"×{v:0.0}", v =>
        {
            C.MagnifyScale = Math.Round(v, 1);
            ApplyDock();
        }));

        b.Section("Справа в панели");
        b.Add(Check("Запущенные программы", C.ShowRunning, v => { C.ShowRunning = v; ApplyDock(); }));
        b.Add(Check("Скрытые значки (трей)", C.ShowTray, v => { C.ShowTray = v; ApplyDock(); }));
        b.Add(Check("Раскладка, сеть и громкость", C.ShowStatus, v => { C.ShowStatus = v; ApplyDock(); }));
        b.Add(Check("Музыка (что играет сейчас)", C.ShowMusic, v => { C.ShowMusic = v; ApplyDock(); }));

        b.Section("Панель на мониторах");
        List<MonitorInfo> monitors = Monitors.All();
        foreach (MonitorInfo m in monitors)
        {
            string device = m.Device;
            b.Add(Check(m.Title, !C.DisabledMonitors.Contains(device), v => App.SetMonitorEnabled(device, v)));
        }
        b.Add(Hint("Новый монитор подхватывается сам. На отключённом мониторе панели нет; " +
                            "правый клик по панели → «Убрать панель с этого монитора» — то же самое."));

        b.Section("Положение панели");
        b.Add(Check("Панель откреплена — двигать мышью за пустое место между значками", C.DockUnlocked, DockWindow.SetUnlocked));
        var reset = new Button
        {
            Content = "Вернуть все панели вниз по центру",
            Style = UI.ButtonStyle,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0),
        };
        reset.Click += (_, _) =>
        {
            foreach (DockWindow d in App.Docks) d.ResetPlacement();
        };
        b.Add(reset);
        b.Add(Hint("Передвинутая панель не резервирует место у края экрана: окна могут заходить под неё."));

        b.Section("Поведение");
        b.Add(Check("Прятать панель задач Windows (полностью, пока работает док)", C.HideTaskbar, v =>
        {
            C.HideTaskbar = v;
            C.Save();
            App.ApplyTaskbar();
        }));
        b.Add(Check("Не перекрывать окна (развёрнутые окна заканчиваются над доком)", C.ReserveSpace, v =>
        {
            C.ReserveSpace = v;
            C.Save();
            App.RepositionDocks();
        }));
        b.Add(Check("Прятать док в полноэкранных играх и видео", C.HideInFullscreen, v =>
        {
            C.HideInFullscreen = v;
            C.Save();
        }));
        b.Section("Стопки");
        b.Add(Check("Стопки в доке: папка раскрывается веером или сеткой (как в macOS)", C.StacksEnabled, v =>
        {
            C.StacksEnabled = v;
            C.Save();
            App.RebuildDocks();
        }));
        b.Add(Hint("Правый клик по доку → «Добавить стопку «Загрузки»» или «Добавить стопку из папки…». " +
                            "Правый клик по стопке — вид (веер или сетка) и сортировка."));

        b.Section("Быстрый поиск");
        b.Add(SearchSettings());

        b.Section("Обзор окон и активные углы");
        b.Add(OverviewSettings());

        b.Section("Быстрый просмотр");
        b.Add(QuickLookSettings());

        b.Section("Раскладки окон");
        b.Add(LayoutSettings());
    }

    /// <summary>«Капс-экран»: монитор и виджеты.</summary>
    public static void FillCaps(Blocks b)
    {
        b.Section("Капс-экран");
        b.Add(CapsScreenSettings(Monitors.All()));
    }

    /// <summary>«Календарь»: откуда виджет берёт события.</summary>
    public static void FillCalendar(Blocks b)
    {
        b.Section("Календарь");
        b.Add(CalendarSettings());
    }

    /// <summary>«Устройства и дом»: телефон, «что у меня на экране», расход Claude API.</summary>
    public static void FillDevices(Blocks b)
    {
        b.Section("Телефон");
        b.Add(PhoneSettings());

        b.Section("Что у меня на экране?");
        b.Add(Check("Капса может посмотреть на экран — только когда вы сами попросите («что у меня на экране?» или раздел «Управление»)",
            C.ScreenAskEnabled, v =>
            {
                C.ScreenAskEnabled = v;
                App.Config.Save();
            }));
        b.Add(Check("Снимать весь монитор (иначе — только активное окно; «посмотри на весь экран» работает всегда)",
            C.ScreenAskWholeMonitor, v =>
            {
                C.ScreenAskWholeMonitor = v;
                App.Config.Save();
            }));
        b.Add(Check("Читать ответ вслух", C.ScreenAskSpeak, v =>
        {
            C.ScreenAskSpeak = v;
            App.Config.Save();
        }));
        b.Add(Hint("Нужен вход в ChatGPT (раздел «Мозги»). Перед отправкой снимок обводится рамкой, " +
                            "ответ — голосом и карточкой над глазами. ChatGPT в этом режиме не получает инструментов и доступа к компьютеру, " +
                            "снимок удаляется сразу после ответа. Примеры: «посмотри на экран и скажи, где ошибка», «что в этом окне»."));

        Blocks more = b.More("Дополнительно: расход Claude API");
        more.Section("Расход Claude API");
        more.Add(Hint("Расход — виджетом на рабочем столе: раздел «Виджеты» → «Добавить виджет…» → «Расход Claude»."));
        more.Add(ClaudeSettings());
    }

    /// <summary>«О программе»: подсказки.</summary>
    public static void FillAbout(Blocks b)
    {
        b.Section("Подсказки");
        b.Add(Hint("• Перетащите программу или ярлык из Проводника на док, чтобы закрепить.\n" +
                            "• Значок в доке можно перетащить: вбок — переставить, вверх — убрать.\n" +
                            "• Запущенные программы — справа; правый клик → «Закрепить в панели».\n" +
                            "• Launchpad: значок в доке, Ctrl+Alt+Пробел или клик по значку в трее. Tab — «Программы» ↔ «Игры».\n" +
                            "• Игры Steam, Epic Games и Battle.net находятся сами: Launchpad → «Игры» → «Добавить».\n" +
                            "• Правый клик по доку — меню и «Настройки», по значку — действия с программой.\n" +
                            "• Клик по глазам Капсулки — «Центр Капсулы» на разделе «Управление»."));
    }

    /// <summary>Пополнение, порог голосового предупреждения, Admin-ключ для сверки.</summary>
    private static FrameworkElement ClaudeSettings()
    {
        var box = new StackPanel();
        var status = Hint("");

        TextBox Field(string value) => new()
        {
            Text = value, Width = 120, HorizontalAlignment = HorizontalAlignment.Left,
            Style = UI.BoxStyle,
        };
        static bool Money(string text, out double v) =>
            double.TryParse(text.Replace(',', '.').Replace("$", "").Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out v) && v >= 0;

        var topUp = Field(App.Config.ClaudeTopUp > 0 ? App.Config.ClaudeTopUp.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "");
        var saveTopUp = ActionButton("Пополнил — считать заново");
        saveTopUp.Click += (_, _) =>
        {
            if (!Money(topUp.Text, out double v)) { status.Text = "Сумма — число, например 10 или 10.50."; return; }
            ClaudeUsage.SetTopUp(v);
            status.Text = v > 0 ? $"Остаток считаю от ${v:0.00} с этой минуты." : "Остаток не считаю.";
        };
        box.Children.Add(Row("Сумма пополнения, $", topUp, saveTopUp));

        var warn = Field(App.Config.ClaudeWarnBelow.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        var saveWarn = ActionButton("Сохранить");
        saveWarn.Click += (_, _) =>
        {
            if (!Money(warn.Text, out double v)) { status.Text = "Порог — число, например 1."; return; }
            App.Config.ClaudeWarnBelow = v;
            App.Config.Save();
            ClaudeUsage.ThresholdChanged();
            status.Text = $"Капсула скажет, когда останется меньше ${v:0.00}.";
        };
        box.Children.Add(Row("Предупредить ниже, $", warn, saveWarn));

        box.Children.Add(Hint("Остаток — оценка: сумма пополнения минус расход, посчитанный Доком по ценам моделей. " +
                              "Расход с других программ и с этого же ключа вне Дока сюда не попадает."));

        var admin = new PasswordBox
        {
            Password = App.Config.ClaudeAdminKey, Width = 220, HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(6, 4, 6, 4),
        };
        var keyName = Field(App.Config.ClaudeKeyName);
        var saveAdmin = ActionButton("Сохранить и сверить");
        saveAdmin.Click += async (_, _) =>
        {
            App.Config.ClaudeAdminKey = admin.Password;
            App.Config.ClaudeKeyName = keyName.Text.Trim().Length > 0 ? keyName.Text.Trim() : "Capsul";
            App.Config.Save();
            status.Text = "Сверяю…";
            status.Text = await ClaudeUsage.SyncAsync();
        };
        box.Children.Add(Row("Admin-ключ (необяз.)", admin, null));
        box.Children.Add(Row("Имя ключа Капсулы", keyName, saveAdmin));
        box.Children.Add(Hint("Admin-ключ (sk-ant-admin01-…) создаётся в консоли Anthropic → Admin keys. Раз в день Док берёт " +
                              "из отчёта Anthropic расход ключа с этим именем за месяц и поправляет свой счёт. Без него всё считается локально."));

        var reset = ActionButton("Обнулить счётчики токенов");
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 8, 0, 0);
        reset.Click += (_, _) =>
        {
            ClaudeUsage.ResetCounters();
            status.Text = "Счётчики за день, месяц и всего обнулены (остаток не тронут).";
        };
        box.Children.Add(reset);
        box.Children.Add(status);
        return box;
    }

    /// <summary>Откуда виджет «Календарь» берёт события: Google или свой сервер WCalendar (только просмотр).</summary>
    private static FrameworkElement CalendarSettings()
    {
        var box = new StackPanel();
        box.Children.Add(Hint("Виджет «Календарь» показывает события WCalendar — месяц с отметками и ближайшие дела. Только просмотр: " +
                              "записывать — в WCalendar или голосом («запиши в календарь …»)."));
        var server = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var status = new TextBlock { Style = UI.HintStyle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        void Status()
        {
            status.Text = App.Config.CalendarSource == "wcalendar"
                ? (WCalendarClient.SignedIn ? $"Вход выполнен: {App.Config.WCalendarEmail} ({App.Config.WCalendarUrl})." : "Войдите в свой сервер WCalendar.")
                : "События из Google — тех же календарей, что WCalendar видит при входе через Google. Вход в Google — ниже, в блоке «Google: аккаунт».";
            server.Visibility = App.Config.CalendarSource == "wcalendar" ? Visibility.Visible : Visibility.Collapsed;
        }
        box.Children.Add(UI.Row("Источник", UI.Choice(new[] { ("google", "Google (как в WCalendar)"), ("wcalendar", "Сервер WCalendar") },
            App.Config.CalendarSource, v =>
            {
                App.Config.CalendarSource = v;
                App.Config.Save();
                Status();
                CalendarFeed.Reload();
            }), null));

        var url = new TextBox { Style = UI.BoxStyle, Text = App.Config.WCalendarUrl, Width = 220 };
        var email = new TextBox { Style = UI.BoxStyle, Text = App.Config.WCalendarEmail, Width = 220 };
        PasswordBox password = UI.Password();
        server.Children.Add(UI.Row("Адрес сервера", url, null));
        server.Children.Add(UI.Row("Почта", email, null));
        server.Children.Add(UI.Row("Пароль", password, null));
        var buttons = new WrapPanel();
        buttons.Children.Add(UI.Button("Войти", async () =>
        {
            status.Text = "Вхожу…";
            string? err = await WCalendarClient.SignInAsync(url.Text, email.Text, password.Password);
            password.Clear();
            Status();
            if (err != null) status.Text = err;
            else CalendarFeed.Reload();
        }, left: true));
        buttons.Children.Add(UI.Button("Выйти", () =>
        {
            WCalendarClient.SignOut();
            Status();
            CalendarFeed.Reload();
        }, left: true));
        server.Children.Add(buttons);
        server.Children.Add(Hint("Пароль не сохраняется: Док хранит только токен входа (зашифрованным для вашей учётной записи Windows)."));
        box.Children.Add(server);
        box.Children.Add(status);
        Status();
        return box;
    }

    /// <summary>Обзор окон (горячая клавиша) и активные углы каждого монитора.</summary>
    private static FrameworkElement OverviewSettings()
    {
        var box = new StackPanel();
        var status = Hint("");
        var hotkey = new TextBox { Style = UI.BoxStyle, Text = App.Config.OverviewHotkey, Width = 160 };
        var apply = ActionButton("Применить");
        void Apply()
        {
            App.Config.OverviewHotkey = hotkey.Text.Trim();
            App.Config.Save();
            status.Text = App.ApplyOverviewHotkey(out string error)
                ? (App.Config.OverviewEnabled ? $"Обзор окон: {App.Config.OverviewHotkey}" : "Обзор окон выключен")
                : $"Не получилось: {error}";
        }
        apply.Click += (_, _) => Apply();
        box.Children.Add(Check("Обзор окон: все окна монитора плиткой с живыми миниатюрами (клик — перейти, средняя кнопка — закрыть)",
            App.Config.OverviewEnabled, v =>
            {
                App.Config.OverviewEnabled = v;
                Apply();
            }));
        box.Children.Add(Row("Горячая клавиша", hotkey, apply));
        box.Children.Add(Hint("Ещё: активный угол или Капсу — «покажи все окна»."));
        box.Children.Add(status);

        var corners = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        box.Children.Add(Check("Активные углы: курсор в углу экрана — действие (не срабатывают в полноэкранной игре)",
            App.Config.HotCornersEnabled, v =>
            {
                App.Config.HotCornersEnabled = v;
                App.Config.Save();
                HotCorners.Apply();
                corners.IsEnabled = v;
            }));
        corners.IsEnabled = App.Config.HotCornersEnabled;
        box.Children.Add(SliderRow("Задержка", 0, 1500, App.Config.HotCornerDelay, v => $"{v:0} мс", v =>
        {
            App.Config.HotCornerDelay = (int)Math.Round(v / 50) * 50;
            App.Config.Save();
        }));
        foreach (MonitorInfo m in Monitors.All())
        {
            corners.Children.Add(new TextBlock { Text = m.Title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2) });
            foreach (string corner in OverviewLayout.Corners)
            {
                string key = HotCorners.Key(m.Device, corner);
                var combo = new ComboBox { Width = 200 };
                foreach (var (id, name) in HotCorners.Actions) combo.Items.Add(new ComboBoxItem { Content = name, Tag = id });
                string current = App.Config.HotCorners.TryGetValue(key, out string? a) ? a : "none";
                combo.SelectedIndex = Math.Max(0, Array.FindIndex(HotCorners.Actions, x => x.Id == current));
                combo.SelectionChanged += (_, _) =>
                {
                    string id = (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? "none";
                    if (id == "none") App.Config.HotCorners.Remove(key);
                    else App.Config.HotCorners[key] = id;
                    App.Config.Save();
                    HotCorners.Apply();
                };
                corners.Children.Add(Row(OverviewLayout.CornerName(corner), combo, null));
            }
        }
        box.Children.Add(corners);
        return box;
    }

    /// <summary>Быстрый просмотр: пробел в Проводнике и своя горячая клавиша.</summary>
    private static FrameworkElement QuickLookSettings()
    {
        var box = new StackPanel();
        var status = Hint("");
        var hotkey = new TextBox { Style = UI.BoxStyle, Text = App.Config.QuickLookHotkey, Width = 160 };
        var apply = ActionButton("Применить");
        var inner = new StackPanel();
        void Apply()
        {
            App.Config.QuickLookHotkey = hotkey.Text.Trim();
            App.Config.Save();
            status.Text = App.ApplyQuickLook(out string error)
                ? (App.Config.QuickLookEnabled ? "Работает" : "Выключен")
                : $"Не получилось: {error}";
            inner.IsEnabled = App.Config.QuickLookEnabled;
        }
        apply.Click += (_, _) => Apply();
        box.Children.Add(Check("Быстрый просмотр выделенного файла: картинки, PDF, видео, музыка, текст",
            App.Config.QuickLookEnabled, v =>
            {
                App.Config.QuickLookEnabled = v;
                Apply();
            }));
        inner.Children.Add(Check("Открывать пробелом в Проводнике и на рабочем столе (не мешает переименованию и поиску)",
            App.Config.QuickLookSpace, v =>
            {
                App.Config.QuickLookSpace = v;
                Apply();
            }));
        inner.Children.Add(Row("Своя горячая клавиша", hotkey, apply));
        inner.Children.Add(Hint("Необязательно, например Ctrl+Alt+Q. Пробел или Esc — закрыть, Enter — открыть файл в программе."));
        inner.IsEnabled = App.Config.QuickLookEnabled;
        box.Children.Add(inner);
        box.Children.Add(status);
        return box;
    }

    /// <summary>Быстрый поиск: включить и сменить горячую клавишу.</summary>
    private static FrameworkElement SearchSettings()
    {
        var box = new StackPanel();
        var status = Hint("");
        var hotkey = new TextBox { Style = UI.BoxStyle, Text = App.Config.SearchHotkey, Width = 160 };
        var apply = ActionButton("Применить");
        void Apply()
        {
            App.Config.SearchHotkey = hotkey.Text.Trim();
            App.Config.Save();
            status.Text = App.ApplySearchHotkey(out string error)
                ? (App.Config.SearchEnabled ? $"Работает: {App.Config.SearchHotkey}" : "Выключен")
                : $"Не получилось: {error}. Попробуйте, например, Ctrl+Alt+Space или Win+Alt+F.";
        }
        apply.Click += (_, _) => Apply();
        box.Children.Add(Check("Окно поиска по горячей клавише: программы, игры, файлы, калькулятор, единицы, команды и вопрос Капсу",
            App.Config.SearchEnabled, v =>
            {
                App.Config.SearchEnabled = v;
                Apply();
            }));
        box.Children.Add(Row("Горячая клавиша", hotkey, apply));
        box.Children.Add(Hint("Например: Alt+Space, Ctrl+Alt+Space, Win+Alt+F. Стрелки — выбор, Enter — открыть, " +
                              "Ctrl+Enter — показать файл в папке, Esc — закрыть. Примеры: «2+2*3», «15% от 200», «5 км в милях», «100 F в C»."));
        box.Children.Add(status);
        return box;
    }

    /// <summary>Копия %AppData%\CapsulDock в выбранную папку (можно сетевую) и восстановление из неё.</summary>
    private static FrameworkElement BackupSettings()
    {
        var box = new StackPanel();
        box.Children.Add(Hint("Настройки Дока и Капсулы: док, виджеты, заметки, свои команды, напоминания. " +
                              "Ключи и пароли в копии остаются зашифрованными Windows — на другом компьютере их нужно ввести заново."));
        var folder = new TextBox
        {
            Style = UI.BoxStyle,
            Text = App.Config.BackupFolder,
            Width = 220,
            ToolTip = @"Например, \\NAS\backup\CapsulDock",
        };
        var pick = ActionButton("Выбрать…");
        var status = Hint("");
        void SaveFolder()
        {
            string f = folder.Text.Trim();
            if (f == App.Config.BackupFolder) return;
            App.Config.BackupFolder = f;
            App.Config.Save();
            Status();
        }
        void Status()
        {
            string f = App.Config.BackupFolder;
            status.Text = f.Length == 0
                ? "Папка не выбрана."
                : App.Config.LastBackup is DateTime last
                    ? $"Последняя копия: {last:dd.MM.yyyy HH:mm}."
                    : "Копий ещё не было.";
        }
        folder.LostKeyboardFocus += (_, _) => SaveFolder();
        pick.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Папка для резервных копий Capsul Dock",
                UseDescriptionForTitle = true,
                SelectedPath = folder.Text.Trim(),
            };
            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            folder.Text = dialog.SelectedPath;
            SaveFolder();
        };
        box.Children.Add(Row("Папка", folder, pick));

        var save = ActionButton("Сохранить копию");
        save.Margin = new Thickness(0, 6, 8, 0);
        var restore = ActionButton("Восстановить…");
        restore.Margin = new Thickness(0, 6, 0, 0);
        save.Click += async (_, _) =>
        {
            SaveFolder();
            if (App.Config.BackupFolder.Length == 0)
            {
                status.Text = "Сначала выберите папку.";
                return;
            }
            save.IsEnabled = false;
            status.Text = "Сохраняю…";
            try
            {
                string zip = await SettingsBackup.SaveAsync(App.Config.BackupFolder, auto: false);
                status.Text = $"Сохранено: {System.IO.Path.GetFileName(zip)}";
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                status.Text = "Не удалось сохранить: " + ex.Message;
            }
            save.IsEnabled = true;
        };
        restore.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Резервная копия Capsul Dock (*.zip)|*.zip",
                InitialDirectory = System.IO.Directory.Exists(App.Config.BackupFolder) ? App.Config.BackupFolder : "",
            };
            if (dialog.ShowDialog() != true) return;
            try
            {
                string text = SettingsBackup.Describe(dialog.FileName);
                if (MessageBox.Show(text + "\n\nВосстановить?", "Восстановить из копии",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                SettingsBackup.Restore(dialog.FileName);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                status.Text = "Не удалось восстановить: " + ex.Message;
            }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(save);
        buttons.Children.Add(restore);
        box.Children.Add(buttons);
        box.Children.Add(Check("Автокопия раз в день (старые автокопии чистятся, остаются последние 14)", App.Config.BackupDaily, v =>
        {
            App.Config.BackupDaily = v;
            App.Config.Save();
        }));
        box.Children.Add(status);
        Status();
        return box;
    }

    /// <summary>
    /// Помощник CapsulSensors: температуру Ryzen видно только с правами администратора и драйвером PawnIO,
    /// а сам Док от администратора запускать нельзя (перестанет работать перетаскивание файлов из Проводника).
    /// </summary>
    private static FrameworkElement SensorSettings()
    {
        var box = new StackPanel();
        box.Children.Add(Hint("Отдельный маленький помощник с правами администратора: только читает датчики (температура, частота, мощность) " +
                              "и отдаёт их Доку. Сам Док остаётся обычным. Включается один раз — Windows спросит разрешение."));
        var status = new TextBlock { Style = UI.HintStyle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var enable = new Button { Content = "Включить датчик (нужны права администратора)", Style = UI.ButtonStyle, Margin = new Thickness(0, 0, 6, 6) };
        var disable = new Button { Content = "Выключить и удалить задачу", Style = UI.ButtonStyle, Margin = new Thickness(0, 0, 6, 6) };
        var pawn = new Button { Content = "Скачать драйвер PawnIO", Style = UI.ButtonStyle, Margin = new Thickness(0, 0, 6, 6) };
        buttons.Children.Add(enable);
        buttons.Children.Add(disable);
        buttons.Children.Add(pawn);
        box.Children.Add(buttons);
        box.Children.Add(status);

        async void Refresh(string? note = null)
        {
            status.Text = "Проверяю…";
            bool installed = await System.Threading.Tasks.Task.Run(SensorBridge.Installed);
            bool refresh = installed && await System.Threading.Tasks.Task.Run(SensorBridge.NeedsRefresh);
            await System.Threading.Tasks.Task.Run(() => SensorBridge.Read()); // свежие показания
            enable.Content = refresh ? "Обновить помощник (нужны права администратора)" : "Включить датчик (нужны права администратора)";
            enable.Visibility = installed && !refresh ? Visibility.Collapsed : Visibility.Visible;
            disable.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
            pawn.Visibility = !installed || SensorBridge.NoDriver ? Visibility.Visible : Visibility.Collapsed;
            string state = !installed ? "Выключен."
                : !SensorBridge.Running ? "Включён, но помощник сейчас не отвечает — запустится с Доком или при следующем входе в Windows."
                : SensorBridge.NoDriver ? "Работает, но температуры процессора нет: установите драйвер PawnIO и перезагрузите компьютер."
                : "Работает: температура процессора — в виджете «Система» и в голосовом «состояние системы».";
            if (refresh)
                state = "Помощник нужно обновить: теперь он ставится в Program Files, где его не может подменить другая программа. " +
                        "Нажмите «Обновить помощник» — Windows один раз спросит разрешение.";
            status.Text = (note != null ? note + " " : "") + state;
        }

        enable.Click += async (_, _) =>
        {
            enable.IsEnabled = false;
            status.Text = "Жду разрешения Windows…";
            string err = "";
            bool ok = await System.Threading.Tasks.Task.Run(() => SensorBridge.Install(out err));
            if (ok) await System.Threading.Tasks.Task.Delay(2500); // помощнику нужно открыть датчики
            enable.IsEnabled = true;
            Refresh(ok ? null : "Не включился: " + err);
        };
        disable.Click += async (_, _) =>
        {
            disable.IsEnabled = false;
            string err = "";
            bool ok = await System.Threading.Tasks.Task.Run(() => SensorBridge.Uninstall(out err));
            disable.IsEnabled = true;
            Refresh(ok ? "Удалён." : "Не удалось: " + err);
        };
        pawn.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SensorBridge.PawnIoUrl) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error(ex); }
        };
        box.Loaded += (_, _) => Refresh();
        return box;
    }

    private static Button ActionButton(string text) => new()
    {
        Content = text,
        Style = UI.ButtonStyle,
        Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static FrameworkElement Row(string title, FrameworkElement field, FrameworkElement? action) => UI.Row(title, field, action);

    private static void ApplyDock()
    {
        App.Config.Save();
        App.RebuildDocks();
    }

    /// <summary>Капс-экран: включить и выбрать монитор (один).</summary>
    private static FrameworkElement CapsScreenSettings(List<MonitorInfo> monitors)
    {
        CapsScreenConfig cfg = C.CapsScreen;
        var box = new StackPanel();
        box.Children.Add(Hint("Один монитор целиком отдаётся Капсулю: оформление, ядро по центру и виджеты, расставленные как удобно. " +
                              "Экран лежит под всеми окнами; правый клик по пустому месту — добавить виджет."));
        var choices = new List<(CheckBox Box, string Device)>();
        var monitorsPanel = new StackPanel { Margin = new Thickness(22, 4, 0, 0) };
        void Refresh()
        {
            foreach (var (b, d) in choices) b.IsChecked = d == cfg.Device;
            monitorsPanel.IsEnabled = cfg.Enabled;
        }
        box.Children.Add(Check("Включить Капс-экран", cfg.Enabled, v =>
        {
            cfg.Enabled = v;
            // монитор не выбран — берём неосновной (рабочим обычно остаётся основной)
            if (v && (cfg.Device == null || monitors.All(m => m.Device != cfg.Device)))
            {
                MonitorInfo? pick = monitors.FirstOrDefault(m => !m.Primary) ?? monitors.FirstOrDefault();
                cfg.Device = pick?.Device;
                cfg.DeviceId = pick?.Id;
            }
            App.Config.Save();
            Refresh();
            CapsScreenWindow.Apply();
        }));
        foreach (MonitorInfo m in monitors)
        {
            string device = m.Device;
            CheckBox c = Check(m.Title, device == cfg.Device, v =>
            {
                if (!v)
                {
                    Refresh(); // снять выбор нельзя — выберите другой монитор
                    return;
                }
                if (cfg.Device == device) return;
                cfg.Device = device;
                cfg.DeviceId = m.Id;
                App.Config.Save();
                Refresh();
                CapsScreenWindow.Apply();
            });
            choices.Add((c, device));
            monitorsPanel.Children.Add(c);
        }
        box.Children.Add(monitorsPanel);

        var reset = new Button
        {
            Content = "Сбросить расстановку виджетов",
            Style = UI.ButtonStyle,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0),
        };
        reset.Click += (_, _) =>
        {
            cfg.Widgets = CapsLayout.Default();
            App.Config.Save();
            CapsScreenWindow.RebuildWidgets();
        };
        box.Children.Add(reset);
        Refresh();
        return box;
    }

    private static TextBlock Hint(string text) => UI.Hint(text);

    private static CheckBox Check(string text, bool value, Action<bool> changed) => UI.Check(text, value, changed);

    private static FrameworkElement SliderRow(string title, double min, double max, double value, Func<double, string> format, Action<double> changed)
    {
        var label = new TextBlock { Text = format(value), Width = 56, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
        // док пересобирается, когда ползунок отпущен — иначе он перестраивается десятки раз за движение
        slider.ValueChanged += (_, e) => label.Text = format(e.NewValue);
        slider.PreviewMouseLeftButtonUp += (_, _) => changed(slider.Value);
        slider.LostKeyboardFocus += (_, _) => changed(slider.Value);
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var name = new TextBlock { Text = title, Width = 190, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(name, Dock.Left);
        DockPanel.SetDock(label, Dock.Right);
        row.Children.Add(name);
        row.Children.Add(label);
        row.Children.Add(slider);
        return row;
    }
}
