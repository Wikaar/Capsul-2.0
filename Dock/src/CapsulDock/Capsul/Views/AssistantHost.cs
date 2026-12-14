using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WikarIsland.Services;
using WF = System.Windows.Forms;

namespace WikarIsland.Views;

/// <summary>Nonvisual Windows message target for shortcuts and clipboard updates.</summary>
public sealed class AssistantHost : Window
{
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private HotkeyService? _hotkey;
    private HotkeyService? _commandHotkey;
    private HotkeyService? _voiceHotkey;

    public AssistantHost()
    {
        ShowInTaskbar = false;
        ShowActivated = false;
        _clockTimer.Tick += (_, _) =>
        {
            FocusService.Poll();
            App.Game.Tick();
            App.FocusTimer.Tick();
            App.Reminders.Tick();
            UpdateDnd();
            CheckDiscordFocused();
            UpdateActivity();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        IntPtr handle = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExStyle(handle, NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW);

        _hotkey = new HotkeyService(this);
        _hotkey.Pressed += () => CapsulDock.App.OpenAssistant(false);
        _hotkey.Register(App.Settings.Hotkey, out _);
        _commandHotkey = new HotkeyService(this, 0xB002);
        _commandHotkey.Pressed += OpenCommandBar;
        _commandHotkey.Register(App.Settings.CommandHotkey, out _);
        _voiceHotkey = new HotkeyService(this, 0xB003);
        _voiceHotkey.Pressed += () => App.Voice.ListenNow();
        if (App.Settings.VoiceEnabled) _voiceHotkey.Register(App.Settings.VoiceHotkey, out _);

        _clockTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _clockTimer.Stop();
        _hotkey?.Dispose();
        _commandHotkey?.Dispose();
        _voiceHotkey?.Dispose();
        base.OnClosed(e);
    }

    public bool SetCommandHotkey(string text, out string error)
    {
        error = "";
        if (_commandHotkey == null) return false;
        if (!_commandHotkey.Register(text, out error))
        {
            _commandHotkey.Register(App.Settings.CommandHotkey, out _);
            return false;
        }
        App.Settings.CommandHotkey = text;
        App.Settings.Save();
        return true;
    }

    public void OpenCommandBar() => CapsulDock.App.GetAssistant()?.ShowPage(new CommandWindow());

    public bool SetVoiceHotkey(string text, out string error)
    {
        error = "";
        if (_voiceHotkey == null) return false;
        if (string.IsNullOrWhiteSpace(text) || !App.Settings.VoiceEnabled)
        {
            _voiceHotkey.Unregister();
            return true;
        }
        if (!_voiceHotkey.Register(text, out error))
        {
            _voiceHotkey.Register(App.Settings.VoiceHotkey, out _);
            return false;
        }
        App.Settings.VoiceHotkey = text;
        App.Settings.Save();
        return true;
    }

    public bool SetHotkey(string text, out string error)
    {
        error = "";
        if (_hotkey == null) return false;
        if (!_hotkey.Register(text, out error))
        {
            _hotkey.Register(App.Settings.Hotkey, out _); // вернуть прежнюю
            return false;
        }
        App.Settings.Hotkey = text;
        App.Settings.Save();
        return true;
    }

    public void ApplySettings() => App.Panel.ApplyMusicOutline();

    public static Color? MusicOutlineColor()
    {
        AppSettings s = App.Settings;
        MediaInfo? m = App.Media?.Current;
        if (!s.MusicOutline || m is not { IsPlaying: true, Accent: Color accent }) return null;
        return Lighten(accent);
    }

    public static readonly (string key, string name, Color color)[] Themes =
    {
        ("black", "Чёрная", Theme.Rgb(0x0B, 0x0B, 0x0E)),
        ("graphite", "Графит", Theme.Rgb(0x25, 0x26, 0x2D)),
        ("navy", "Ночная синяя", Theme.Rgb(0x10, 0x1A, 0x36)),
        ("plum", "Слива", Theme.Rgb(0x26, 0x14, 0x36)),
        ("forest", "Хвоя", Theme.Rgb(0x0F, 0x28, 0x22)),
        ("wine", "Вино", Theme.Rgb(0x2E, 0x10, 0x18)),
    };

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Тёмные обложки дают почти чёрные столбики — подсветляем.</summary>
    private static Color Lighten(Color c)
    {
        double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        return lum >= 0.55 ? c : Blend(c, Colors.White, 0.55 - lum);
    }

    private int _missed;
    private bool _dndWas;


    /// <summary>Уведомление пришло в режиме «Не беспокоить» — запоминаем, покажем итог потом.</summary>
    public void CountMissed()
    {
        _missed++;

    }

    public void UpdateDnd()
    {
        bool active = FocusService.Active;
        if (_dndWas && !active && _missed > 0)
        {
            int n = _missed;
            _missed = 0;
            ShowNotification(new NotificationItem
            {
                AppId = "wikar.dnd",
                AppName = "Wikar Dynamic Capsul",
                Title = "Пока было «Не беспокоить»",
                Body = $"Пришло уведомлений: {n}. Нажми, чтобы посмотреть",
                Time = DateTime.Now,
                Click = () => App.Panel.ShowTab("control", activate: true),
            });
        }
        _dndWas = active;

    }

    public void ShowUpdateAvailable(string tag) => ShowNotification(new NotificationItem
    {
        AppId = "wikar.update",
        AppName = "Wikar Dynamic Capsul",
        Title = $"Доступна версия {tag}",
        Body = "Открыть настройки Capsul",
        Time = DateTime.Now,
        Click = () => App.Panel.ShowTab("settings", activate: true),
    });

    private void CheckDiscordFocused()
    {
        if (App.Notifications == null || App.Notifications.DiscordUnread == 0) return;
        try
        {
            NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint pid);
            using Process p = Process.GetProcessById((int)pid);
            if (p.ProcessName.Equals("Discord", StringComparison.OrdinalIgnoreCase))
                App.Notifications.ResetDiscord();
        }
        catch
        {
            // процесс уже закрылся
        }
    }


    private NotificationItem? _notice;
    private DateTime _until;

    public void ShowNotification(NotificationItem item)
    {
        _notice = item;
        _until = DateTime.UtcNow.AddSeconds(Math.Max(6, item.Seconds));
        if (!CapsulDock.App.AssistantVisible) CapsulDock.App.Notify(item);
        UpdateActivity();
    }

    public void RemoveNotifications(string appId)
    {
        if (_notice?.AppId != appId) return;
        _notice = null;
        UpdateActivity();
    }

    public void UpdateActivity()
    {
        if (!App.Started || !CapsulDock.App.AssistantVisible) return;
        string? text = null;
        Action? action = null;
        if (App.PowerTimer.InWarning)
        {
            text = $"{PowerTimerService.ActionName(App.PowerTimer.Action)} через {Math.Ceiling(App.PowerTimer.Remaining.TotalSeconds)} с · Отменить";
            action = () => App.PowerTimer.Cancel();
        }
        else if (App.Recorder.IsRecording || App.AudioRecorder.IsRecording)
        {
            text = "Идёт запись · Остановить";
            action = () => { App.Recorder.Stop(); App.AudioRecorder.Stop(); };
        }
        else if (App.Voice.State is VoiceState.Listening or VoiceState.Thinking or VoiceState.Speaking)
        {
            text = "Остановить голос";
            action = () => App.Voice.Cancel();
        }
        else if (_notice is { } item && DateTime.UtcNow < _until)
        {
            text = $"{item.Title}  {item.Body}";
            action = () => { _notice = null; item.OpenApp(); };
        }
        else if (App.FocusTimer.Active)
        {
            text = $"{App.FocusTimer.Label} · {FocusTimerService.Format(App.FocusTimer.Remaining)}";
            action = App.Panel.ShowFocus;
        }
        else if (App.Settings.GoogleInPill && App.Google.NextForPill() is { } next)
        {
            text = $"{next.Start:HH:mm} · {next.Title}";
            action = () => App.Panel.ShowTab("home", true);
        }
        else if (App.Settings.DownloadsInPill && App.Downloads.Items.FirstOrDefault() is { } file)
        {
            text = file.Total > 0 ? $"{file.Name} · {file.Done * 100d / file.Total:0}%" : file.Name;
            action = () => App.Panel.ShowTab("home", true);
        }
        else if (App.Game.Active)
        {
            text = App.Game.Fps is double fps ? $"{App.Game.Name} · {fps:0} FPS" : App.Game.Name;
            action = () => App.Panel.ShowTab("system", true);
        }
        CapsulDock.App.SetActivity(text, action);
    }
}
