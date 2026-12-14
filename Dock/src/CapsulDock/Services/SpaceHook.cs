using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace CapsulDock.Services;

/// <summary>
/// Пробел в Проводнике и на рабочем столе — быстрый просмотр. Низкоуровневый перехват клавиатуры в отдельном потоке
/// (чтобы занятый поток окон дока не тормозил клавиатуру всей системы). Пробел забирается только когда фокус
/// в списке файлов: не при переименовании, не в адресной строке и поиске, не в меню, без Ctrl/Alt/Shift/Win.
/// </summary>
internal static class SpaceHook
{
    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, VK_SPACE = 0x20;
    private const uint LLKHF_INJECTED = 0x10, WM_QUIT = 0x12;

    private static Thread? _thread;
    private static uint _threadId;
    private static IntPtr _hook;
    private static HookProc? _proc; // держим делегат, иначе сборщик мусора его уберёт
    private static bool _swallowUp;

    /// <summary>Пробел забран у Проводника: окно, где он нажат.</summary>
    public static event Action<IntPtr>? Pressed;

    public static bool Running => _thread != null;

    public static void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "QuickLook.SpaceHook" };
        _thread.Start();
    }

    public static void Stop()
    {
        if (_thread == null) return;
        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread = null;
    }

    private static void Loop()
    {
        _threadId = GetCurrentThreadId();
        _proc = Hook;
        using (Process p = Process.GetCurrentProcess())
        using (ProcessModule? m = p.MainModule)
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(m?.ModuleName), 0);
        if (_hook == IntPtr.Zero)
        {
            Log.Write("быстрый просмотр: перехват пробела не установлен, код " + Marshal.GetLastWin32Error());
            _thread = null;
            return;
        }
        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();
            if (k.vkCode == VK_SPACE && (k.flags & LLKHF_INJECTED) == 0)
            {
                if (msg == WM_KEYUP && _swallowUp)
                {
                    _swallowUp = false;
                    return new IntPtr(1);
                }
                if (msg == WM_KEYDOWN)
                {
                    try
                    {
                        IntPtr fg = GetForegroundWindow();
                        if (ShouldIntercept(fg))
                        {
                            _swallowUp = true;
                            Pressed?.Invoke(fg);
                            return new IntPtr(1);
                        }
                    }
                    catch
                    {
                        // при любой ошибке пробел работает как обычно
                    }
                }
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static bool ShouldIntercept(IntPtr fg)
    {
        if (fg == IntPtr.Zero) return false;
        string fgClass = ExplorerSelection.ClassName(fg);
        if (fgClass is not ("CabinetWClass" or "Progman" or "WorkerW")) return false;
        uint tid = GetWindowThreadProcessId(fg, out _);
        var gi = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(tid, ref gi)) return false;
        bool inMenu = (gi.flags & (0x4 | 0x10 | 0x2)) != 0; // GUI_INMENUMODE, GUI_POPUPMENUMODE, GUI_INMOVESIZE
        string focus = ExplorerSelection.ClassName(gi.hwndFocus);
        var parents = new List<string>();
        IntPtr h = gi.hwndFocus;
        for (int i = 0; i < 12 && h != IntPtr.Zero; i++)
        {
            h = GetParent(h);
            if (h != IntPtr.Zero) parents.Add(ExplorerSelection.ClassName(h));
        }
        bool mods = Down(0x11) || Down(0x12) || Down(0x10) || Down(0x5B) || Down(0x5C);
        return QuickLookRules.ShouldIntercept(fgClass, focus, parents, mods, inMenu);
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    // ---------- WinAPI ----------

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
}
