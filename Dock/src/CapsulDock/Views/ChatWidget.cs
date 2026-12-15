using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CapsulDock.Services;
using WikarIsland.Services;

namespace CapsulDock.Views;

/// <summary>Одна реплика чата: кто сказал и что (текст ответа дописывается, пока он приходит).</summary>
public sealed class ChatMessage
{
    public bool Mine { get; init; }
    public string Text { get; set; } = "";
    public DateTime At { get; init; } = DateTime.Now;
    /// <summary>Картинки в сообщении: прикреплённые или нарисованные.</summary>
    public List<string> Images { get; init; } = new();
    /// <summary>Прикреплённые документы (имена показываем плашками).</summary>
    public List<string> Files { get; init; } = new();
}

/// <summary>
/// Виджет «Чат с Капсулкой»: пишешь ей текстом — она отвечает здесь же тем мозгом, что выбран в настройках
/// (Groq, Gemini, Claude, ChatGPT), выполняет команды и, если включён динамик, говорит ответ голосом.
/// Переписка общая для всех копий виджета (рабочий стол, Капс-экран) и живёт, пока запущен док.
/// </summary>
public sealed class ChatPanel : LivePanel, IFlexWidget
{
    private const double PanelWidth = 340;
    private const int MaxMessages = 60;

    private static readonly List<ChatMessage> History = new();
    private static bool _busy;
    private static event Action? HistoryChanged;

    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBox _input;
    private readonly Button _send, _voice;
    private readonly TextBlock _status;
    private readonly WrapPanel _chips = new() { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly List<string> _attached = new();
    private readonly TextBlock _title;
    private readonly Button _mic;

    private const string MicOn = "\uE720", MicOff = "\uEC54", AttachGlyph = "\uE723", CloseGlyph = "\uE711";

    public ChatPanel()
    {
        Width = PanelWidth;

        // шапка: имя, состояние, динамик, очистка
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var clear = Glyph("", ClearHistory, 13);
        // микрофон помощника: выключить, чтобы он не слушал (печатать в чат можно и с выключенным)
        _mic = Glyph(MicOn, ToggleMic, 13);
        DockPanel.SetDock(_mic, Dock.Right);
        head.Children.Add(_mic);
        clear.ToolTip = "Очистить переписку";
        _voice = Glyph("", ToggleVoice, 14);
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(_voice, Dock.Right);
        head.Children.Add(clear);
        head.Children.Add(_voice);
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _title = Text(AssistantName.Name, 15, weight: FontWeights.SemiBold);
        title.Children.Add(_title);
        _status = Text("", 11.5, sub: true);
        title.Children.Add(_status);
        head.Children.Add(title);
        Children.Add(head);

        _scroll = new ScrollViewer
        {
            Height = 270,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _list,
            Focusable = false,
        };
        Children.Add(_scroll);

        // прикреплённые файлы — плашками над полем ввода
        Children.Add(_chips);

        // поле ввода, скрепка и кнопка отправки
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var attach = Glyph(AttachGlyph, PickFiles, 15);
        attach.ToolTip = "Прикрепить картинку или документ (можно перетащить файл в чат или вставить картинку Ctrl+V)";
        attach.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(attach, Dock.Left);
        row.Children.Add(attach);
        _send = Glyph("", () => _ = SendAsync(), 15);
        _send.ToolTip = "Отправить (Enter)";
        _send.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(_send, Dock.Right);
        row.Children.Add(_send);
        _input = new TextBox
        {
            Style = Res<Style>("GlassTextBox"),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 90,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ToolTip = "Enter — отправить, Shift+Enter — новая строка",
        };
        _input.PreviewKeyDown += OnInputKey;
        DataObject.AddPastingHandler(_input, OnPaste);
        // виджет обычно не берёт фокус (лежит под окнами) — по клику в поле он берёт клавиатуру, пока не потеряет фокус
        _input.PreviewMouseLeftButtonDown += (_, _) => FocusInput();
        row.Children.Add(_input);
        Children.Add(row);

        // файлы из Проводника — перетаскиванием прямо на чат
        AllowDrop = true;
        Background = Brushes.Transparent; // иначе перетаскивание ловится только над текстом
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped) AttachFiles(dropped);
            e.Handled = true;
        };
    }

    /// <summary>Высота виджета задана ручкой — лента сообщений занимает всё, что осталось от шапки и поля ввода.</summary>
    public void FitHeight(double height) => _scroll.Height = height > 0 ? Math.Max(100, height - 120) : 270;

    private void ToggleMic()
    {
        if (!WikarIsland.App.Started) return;
        WikarIsland.App.Voice.SetMuted(!WikarIsland.App.Settings.MicMuted);
        HistoryChanged?.Invoke();
    }

    // ---------- вложения ----------

    private void PickFiles()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Прикрепить к сообщению",
            Filter = DocumentText.DialogFilter,
            Multiselect = true,
        };
        if (dlg.ShowDialog() == true) AttachFiles(dlg.FileNames);
    }

    private void AttachFiles(IEnumerable<string> paths)
    {
        foreach (string p in paths)
        {
            if (!File.Exists(p) || _attached.Contains(p, StringComparer.OrdinalIgnoreCase)) continue;
            if (_attached.Count >= 6) break; // больше мозг всё равно не прочитает за раз
            _attached.Add(p);
        }
        RenderChips();
        FocusInput();
    }

    /// <summary>Ctrl+V с картинкой или файлами в буфере — прикрепить (картинку сохраняем во временный PNG).</summary>
    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        try
        {
            if (e.DataObject.GetDataPresent(DataFormats.FileDrop) && e.DataObject.GetData(DataFormats.FileDrop) is string[] files)
            {
                AttachFiles(files);
                e.CancelCommand();
                return;
            }
            if (!Clipboard.ContainsImage()) return;
            System.Windows.Media.Imaging.BitmapSource? img = Clipboard.GetImage();
            if (img == null) return;
            string dir = Path.Combine(Path.GetTempPath(), "CapsulDock-chat");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"вставка {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png");
            using (FileStream fs = File.Create(path))
            {
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
                enc.Save(fs);
            }
            AttachFiles(new[] { path });
            e.CancelCommand();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    private void RenderChips()
    {
        _chips.Children.Clear();
        foreach (string path in _attached)
        {
            string p = path;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var name = Text((DocumentText.IsImage(p) ? "🖼 " : "📄 ") + Shorten(Path.GetFileName(p), 26), 12);
            name.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(name);
            Button x = Glyph(CloseGlyph, () =>
            {
                _attached.Remove(p);
                RenderChips();
            }, 9);
            x.Width = x.Height = 20;
            x.Margin = new Thickness(4, 0, 0, 0);
            x.ToolTip = "Убрать";
            line.Children.Add(x);
            _chips.Children.Add(new Border
            {
                Background = Res<Brush>("TileBrush"),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 3, 4, 3),
                Margin = new Thickness(0, 0, 6, 4),
                ToolTip = p,
                Child = line,
            });
        }
        _chips.Visibility = _attached.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    // ---------- голосом попросили нарисовать ----------

    /// <summary>Голосом попросили нарисовать — картинка рисуется через ChatGPT и появляется в чате, готовность — голосом.</summary>
    public static void DrawFromVoice(string what)
    {
        Application.Current.Dispatcher.BeginInvoke(async () =>
        {
            Add(new ChatMessage { Mine = true, Text = "Нарисуй " + what });
            var reply = new ChatMessage { Mine = false };
            Add(reply);
            HistoryChanged?.Invoke();
            try
            {
                string path = await Task.Run(() => AssistantService.GenerateImageAsync(what));
                reply.Images.Add(path);
                reply.Text = "Готово — сохранено в «Изображения\\Капсула».";
                _ = WikarIsland.App.Speech.SpeakAsync("Картинка готова, сэр. Она в чате.");
            }
            catch (Exception ex)
            {
                reply.Text = "Не нарисовалось: " + ex.Message;
                _ = WikarIsland.App.Speech.SpeakAsync("Не получилось нарисовать, сэр.");
            }
            HistoryChanged?.Invoke();
        });
    }

    protected override void Subscribe() => HistoryChanged += Refresh;
    protected override void Unsubscribe() => HistoryChanged -= Refresh;

    protected override void Refresh()
    {
        _voice.Content = App.Config.ChatVoice ? "" : "";
        _voice.ToolTip = App.Config.ChatVoice ? "Ответы звучат голосом — выключить" : "Ответы только текстом — включить голос";
        _status.Text = _busy ? "думает…" : BrainName();
        _title.Text = AssistantName.Name;
        bool muted = WikarIsland.App.Started && WikarIsland.App.Settings.MicMuted;
        _mic.Content = muted ? MicOff : MicOn;
        _mic.Opacity = muted ? 0.55 : 1;
        _mic.ToolTip = muted ? "Микрофон выключен — включить" : "Микрофон включён — выключить";
        _send.IsEnabled = !_busy;

        _list.Children.Clear();
        if (History.Count == 0)
        {
            var hint = Text("Напишите Капсулке: вопрос («что такое квазар?») или команду («включи радио джаз», «следи за ценой Cyberpunk в Steam»).", 12.5, sub: true);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.TextTrimming = TextTrimming.None;
            hint.Margin = new Thickness(2, 6, 2, 0);
            _list.Children.Add(hint);
        }
        foreach (ChatMessage m in History) _list.Children.Add(Bubble(m));
        _scroll.ScrollToEnd();
    }

    /// <summary>Каким мозгом сейчас отвечает Капсулка — видно под именем.</summary>
    private static string BrainName()
    {
        if (!WikarIsland.App.Started) return "запускается…";
        return AssistantService.AiConfigured ? AssistantService.Preset.Name : "мозг не подключён — вопросы откроются в ChatGPT";
    }

    private static FrameworkElement Bubble(ChatMessage m)
    {
        bool typing = !m.Mine && m.Text.Length == 0 && m.Images.Count == 0;
        var text = new TextBlock
        {
            Text = typing ? "•••" : m.Text,
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = Res<FontFamily>("UiFont"),
            Foreground = Res<Brush>(typing ? "SubTextBrush" : "TextBrush"),
        };
        if (typing)
            text.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(600))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
            });

        // картинки (прикреплённые и нарисованные) — превью, по клику открываются; документы — плашками
        UIElement body = text;
        if (m.Images.Count > 0 || m.Files.Count > 0)
        {
            var stack = new StackPanel();
            foreach (string img in m.Images) stack.Children.Add(Thumb(img));
            foreach (string f in m.Files)
                stack.Children.Add(Text("📄 " + Shorten(Path.GetFileName(f), 34), 12, sub: true));
            if (m.Text.Length > 0 || typing) stack.Children.Add(text);
            body = stack;
        }

        var bubble = new Border
        {
            Child = body,
            Padding = new Thickness(11, 7, 11, 8),
            Margin = m.Mine ? new Thickness(48, 3, 2, 3) : new Thickness(2, 3, 48, 3),
            HorizontalAlignment = m.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            CornerRadius = m.Mine ? new CornerRadius(14, 14, 4, 14) : new CornerRadius(14, 14, 14, 4),
            Background = m.Mine ? MineBrush : Res<Brush>("TileBrush"),
            ToolTip = m.At.ToString("HH:mm"),
        };
        if (!typing) bubble.ContextMenu = CopyMenu(m.Text);
        return bubble;
    }

    private static FrameworkElement Thumb(string path)
    {
        var img = new Image { MaxWidth = 240, MaxHeight = 240, Stretch = Stretch.Uniform, Margin = new Thickness(0, 2, 0, 4), Cursor = Cursors.Hand, ToolTip = path };
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; // файл не держим открытым
            bmp.DecodePixelWidth = 480;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            img.Source = bmp;
        }
        catch
        {
            return Text("🖼 " + Path.GetFileName(path), 12, sub: true);
        }
        img.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error(ex); }
        };
        var menu = new ContextMenu();
        var show = new MenuItem { Header = "Показать в папке" };
        show.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Exception ex) { Log.Error(ex); }
        };
        var copy = new MenuItem { Header = "Копировать картинку" };
        copy.Click += (_, _) =>
        {
            try { if (img.Source is System.Windows.Media.Imaging.BitmapSource b) Clipboard.SetImage(b); } catch { /* буфер занят */ }
        };
        menu.Items.Add(show);
        menu.Items.Add(copy);
        img.ContextMenu = menu;
        return img;
    }

    /// <summary>Свои сообщения — полупрозрачным акцентом темы.</summary>
    private static Brush MineBrush
    {
        get
        {
            Color accent = Res<SolidColorBrush>("AccentBrush").Color;
            return new SolidColorBrush(Color.FromArgb(0x70, accent.R, accent.G, accent.B));
        }
    }

    private static ContextMenu CopyMenu(string text)
    {
        var menu = new ContextMenu();
        var copy = new MenuItem { Header = "Копировать" };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(text); } catch { /* буфер занят */ }
        };
        menu.Items.Add(copy);
        return menu;
    }

    private void FocusInput()
    {
        (Window.GetWindow(this) as ITypingHost)?.BeginTyping();
        Dispatcher.BeginInvoke(() =>
        {
            _input.Focus();
            Keyboard.Focus(_input);
        }, DispatcherPriority.Input);
    }

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        _ = SendAsync();
    }

    private void ToggleVoice()
    {
        App.Config.ChatVoice = !App.Config.ChatVoice;
        App.Config.Save();
        if (!App.Config.ChatVoice) WikarIsland.App.Speech?.Stop();
        HistoryChanged?.Invoke();
    }

    private static void ClearHistory()
    {
        if (_busy) return;
        History.Clear();
        HistoryChanged?.Invoke();
    }

    private static void Add(ChatMessage m)
    {
        History.Add(m);
        while (History.Count > MaxMessages) History.RemoveAt(0);
    }

    private async Task SendAsync()
    {
        string text = _input.Text.Trim();
        if ((text.Length == 0 && _attached.Count == 0) || _busy) return;
        if (!WikarIsland.App.Started)
        {
            _status.Text = "Капсулка ещё запускается — секунду…";
            return;
        }
        _input.Clear();
        var files = _attached.ToList();
        _attached.Clear();
        RenderChips();
        Add(new ChatMessage
        {
            Mine = true,
            Text = text,
            Images = files.Where(DocumentText.IsImage).ToList(),
            Files = files.Where(f => !DocumentText.IsImage(f)).ToList(),
        });
        var reply = new ChatMessage { Mine = false };
        Add(reply);
        _busy = true;
        HistoryChanged?.Invoke();

        Dispatcher ui = Dispatcher;
        bool voice = App.Config.ChatVoice;
        var streamed = new StringBuilder();
        Channel<string>? sentences = voice ? Channel.CreateUnbounded<string>() : null;
        Task? speaking = null;

        // ответ ИИ приходит по предложениям — показываем (и говорим) сразу, не дожидаясь конца
        void OnSentence(string sentence) => ui.BeginInvoke(() =>
        {
            if (streamed.Length > 0) streamed.Append(' ');
            streamed.Append(sentence.Trim());
            reply.Text = streamed.ToString();
            HistoryChanged?.Invoke();
            if (sentences != null)
            {
                speaking ??= WikarIsland.App.Speech.SpeakStreamAsync(sentences.Reader);
                sentences.Writer.TryWrite(sentence);
            }
        });

        try
        {
            // «нарисуй …» — картинка через ChatGPT прямо в чат
            if (files.Count == 0 && AssistantService.ImageRequest(text) is { } what)
            {
                if (!AssistantService.CanDraw)
                {
                    reply.Text = AssistantService.NeedChatGptForImages;
                    return;
                }
                _status.Text = "рисует…";
                string path = await Task.Run(() => AssistantService.GenerateImageAsync(what));
                reply.Images.Add(path);
                reply.Text = "Готово — сохранено в «Изображения\\Капсула».";
                return;
            }

            AssistantReply r = files.Count > 0
                ? await WikarIsland.App.Assistant.AskWithFilesAsync(text, files, OnSentence)
                : await WikarIsland.App.Assistant.HandleAsync(text, OnSentence);
            await ui.InvokeAsync(() => { }, DispatcherPriority.Background); // дождаться последних предложений
            string final = r.Text.Trim();
            if (final.Length > 0 && (!r.Spoken || streamed.Length == 0))
            {
                reply.Text = final;
                // ответ пришёл целиком (быстрая команда или короткий ответ) — тоже вслух, если включён голос
                if (sentences != null && !r.Spoken)
                {
                    speaking ??= WikarIsland.App.Speech.SpeakStreamAsync(sentences.Reader);
                    sentences.Writer.TryWrite(final);
                }
            }
            if (reply.Text.Length == 0 && reply.Images.Count == 0) reply.Text = "Готово.";
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            reply.Text = "Не получилось: " + ex.Message;
        }
        finally
        {
            sentences?.Writer.TryComplete();
            _busy = false;
            HistoryChanged?.Invoke();
            if (_input.IsKeyboardFocusWithin || Window.GetWindow(this)?.IsActive == true) _input.Focus();
        }
    }
}
