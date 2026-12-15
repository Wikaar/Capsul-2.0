using System;
using System.Collections.Generic;
using System.Windows.Interop;

namespace CapsulDock.Services;

/// <summary>
/// Глобальные горячие клавиши новых функций Дока (быстрый поиск, обзор окон…): одно невидимое окно-получатель,
/// у каждой функции свой номер. Сочетание записывается как в Капсуле: «Alt+Space», «Ctrl+Alt+Tab».
/// </summary>
internal static class GlobalHotkeys
{
    public const int Search = 0xC101;
    public const int Overview = 0xC102;
    public const int QuickLook = 0xC103;

    private static HwndSource? _source;
    private static readonly Dictionary<int, Action> Actions = new();

    private static HwndSource Source()
    {
        if (_source != null) return _source;
        // окно только для сообщений (HWND_MESSAGE): его не видно и оно не попадает в Alt+Tab
        _source = new HwndSource(new HwndSourceParameters("CapsulDock.Hotkeys") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _source.AddHook(Hook);
        return _source;
    }

    /// <summary>«пробел» → Space, «Альт» → Alt: сочетание можно записать по-русски.</summary>
    public static string Normalize(string text) =>
        text.Replace("Пробел", "Space", StringComparison.OrdinalIgnoreCase)
            .Replace("Альт", "Alt", StringComparison.OrdinalIgnoreCase)
            .Replace("Шифт", "Shift", StringComparison.OrdinalIgnoreCase)
            .Replace("Вин", "Win", StringComparison.OrdinalIgnoreCase);

    /// <summary>Назначить (или снять — пустая строка) горячую клавишу. false — сочетание неверное или занято.</summary>
    public static bool Set(int id, string text, Action action, out string error)
    {
        error = "";
        HwndSource src = Source();
        Clear(id);
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!WikarIsland.Services.HotkeyService.TryParse(Normalize(text), out uint mods, out uint vk, out error)) return false;
        if (!Native.RegisterHotKey(src.Handle, id, mods | Native.MOD_NOREPEAT, vk))
        {
            error = "Это сочетание уже занято другой программой";
            return false;
        }
        Actions[id] = action;
        return true;
    }

    public static void Clear(int id)
    {
        if (_source == null || !Actions.Remove(id)) return;
        Native.UnregisterHotKey(_source.Handle, id);
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && Actions.TryGetValue(wParam.ToInt32(), out Action? action))
        {
            handled = true;
            try { action(); }
            catch (Exception ex) { Log.Error(ex); }
        }
        return IntPtr.Zero;
    }
}
