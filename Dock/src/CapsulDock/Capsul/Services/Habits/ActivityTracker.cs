using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace WikarIsland.Services.Habits;

/// <summary>
/// Слежение за программами для журнала привычек: запуск и закрытие программ с окнами, смена активного окна
/// (в журнал — только если окно было активно дольше 2 минут). Берётся только имя процесса: заголовки окон не читаются.
/// Раз в 5 секунд — активное окно, раз в 15 — список программ с окнами.
/// </summary>
public static class ActivityTracker
{
    private static readonly TimeSpan FocusMin = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ChainWindow = TimeSpan.FromMinutes(10);

    /// <summary>Системные процессы и сам Док — не программы пользователя.</summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "capsuldock", "applicationframehost", "searchhost", "searchapp", "shellexperiencehost", "startmenuexperiencehost",
        "textinputhost", "lockapp", "dwm", "systemsettings", "securityhealthsystray", "rundll32", "dllhost", "conhost", "taskmgr",
        "widgets", "gamebar", "gamebarftserver", "nvidia overlay", "msedgewebview2", "openwith", "pickerhost", "credentialuibroker",
        "consent", "sihost", "ctfmon", "capsulsensors", "codex",
    };

    private static Timer? _timer;
    private static int _busy, _tick;
    private static HashSet<string>? _running;                  // программы с окнами при прошлой проверке
    private static readonly Dictionary<string, DateTime> _startedAt = new(StringComparer.OrdinalIgnoreCase);
    private static string _focus = "";
    private static DateTime _focusSince = DateTime.Now;
    private static string _prevFocus = "";                     // предыдущая программа (для цепочек)
    private static DateTime _prevFocusAt = DateTime.MinValue;
    private static readonly object Lock = new();

    /// <summary>Последняя запущенная программа и когда (для цепочек «после A обычно B»).</summary>
    public static (string app, DateTime at) LastStart { get; private set; } = ("", DateTime.MinValue);

    /// <summary>Открытые программы (с окном сейчас или ушедшие в трей; имена процессов, нижний регистр).</summary>
    public static IReadOnlyCollection<string> Running
    {
        get
        {
            lock (Lock) return _running?.ToList() ?? new List<string>();
        }
    }

    /// <summary>Сейчас активная программа.</summary>
    public static string Focused
    {
        get
        {
            lock (Lock) return _focus;
        }
    }

    public static event Action<string>? Started;

    public static void Start() => _timer ??= new Timer(_ => Tick(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5));

    private static void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            // журнал выключен — всё равно знаем, что открыто (для сводки мозгу и цепочек), но ничего не пишем
            TrackFocus();
            if (++_tick % 3 == 0) TrackRunning();
        }
        catch (Exception ex)
        {
            App.LogError(ex);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private static void TrackFocus()
    {
        string now = ForegroundApp();
        lock (Lock)
        {
            if (now == _focus) return;
            if (_focus.Length > 0)
            {
                TimeSpan held = DateTime.Now - _focusSince;
                if (held >= FocusMin)
                    ActivityLog.Add(new ActivityEvent(_focusSince, "focus", _focus, held.TotalSeconds, Recent(_prevFocus, _prevFocusAt, _focusSince)));
                _prevFocus = _focus;
                _prevFocusAt = DateTime.Now;
            }
            _focus = now;
            _focusSince = DateTime.Now;
        }
    }

    private static string Recent(string app, DateTime at, DateTime now) => app.Length > 0 && now - at <= ChainWindow ? app : "";

    private static void TrackRunning()
    {
        Dictionary<string, int> now = WindowedApps();
        var names = now.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<string> started = new(), closed = new();
        lock (Lock)
        {
            if (_running == null)
            {
                // первая проверка: то, что уже открыто, — не «запуски»
                _running = names;
                foreach (string n in names) _startedAt[n] = DateTime.Now;
                return;
            }
            // программа ушла в трей (Discord, Steam) — окна нет, но она работает: закрытой считаем, только когда процесса нет совсем
            HashSet<string> alive = AliveProcesses();
            started = names.Where(n => !_running.Contains(n)).ToList();
            closed = _running.Where(n => !names.Contains(n) && !alive.Contains(n)).ToList();
            _running = _running.Where(alive.Contains).Concat(names).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        foreach (string app in started)
        {
            // предыдущая — последняя активная или запущенная программа за 10 минут
            string prev;
            lock (Lock)
            {
                prev = _focus.Length > 0 && !_focus.Equals(app, StringComparison.OrdinalIgnoreCase) ? _focus : Recent(_prevFocus, _prevFocusAt, DateTime.Now);
                if (prev.Length == 0 || prev.Equals(app, StringComparison.OrdinalIgnoreCase))
                    prev = Recent(LastStart.app, LastStart.at, DateTime.Now);
                if (prev.Equals(app, StringComparison.OrdinalIgnoreCase)) prev = "";
                _startedAt[app] = DateTime.Now;
            }
            ActivityLog.Add(new ActivityEvent(DateTime.Now, "start", app, 0, prev));
            RememberDisplay(app, now[app]);
            LastStart = (app, DateTime.Now);
            try { Started?.Invoke(app); } catch (Exception ex) { App.LogError(ex); }
        }
        foreach (string app in closed)
        {
            double seconds;
            lock (Lock)
            {
                seconds = _startedAt.TryGetValue(app, out DateTime at) ? (DateTime.Now - at).TotalSeconds : 0;
                _startedAt.Remove(app);
            }
            ActivityLog.Add(new ActivityEvent(DateTime.Now, "close", app, seconds));
        }
    }

    private static HashSet<string> AliveProcesses()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process p in Process.GetProcesses())
        {
            try { set.Add(p.ProcessName.ToLowerInvariant()); }
            catch { /* уже завершился */ }
            finally { p.Dispose(); }
        }
        return set;
    }

    private static readonly HashSet<string> _named = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Как называть программу: описание из exe («Discord», «Valheim»), иначе имя процесса.</summary>
    private static void RememberDisplay(string app, int pid)
    {
        if (!_named.Add(app)) return;
        string display = DisplayOf(pid) ?? "";
        if (display.Length > 0) ActivityLog.SetDisplay(app, display);
    }

    private static string? DisplayOf(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            string? file = p.MainModule?.FileName;
            if (file == null) return null;
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(file);
            string d = (v.FileDescription ?? "").Trim();
            if (d.Length == 0 || d.Length > 40) d = (v.ProductName ?? "").Trim();
            return d.Length is > 0 and <= 40 ? d : null;
        }
        catch
        {
            return null; // чужой процесс с правами администратора — оставим имя процесса
        }
    }

    /// <summary>Имя процесса активного окна (нижний регистр) или "".</summary>
    private static string ForegroundApp()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return "";
        NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
        string name = NameOf((int)pid);
        return Ignored.Contains(name) || pid == Environment.ProcessId ? "" : name;
    }

    private static string NameOf(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return p.ProcessName.ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }

    // ---------- программы с видимыми окнами ----------

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    private const uint GW_OWNER = 4;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80;

    /// <summary>Имя процесса → pid для всех программ с обычными видимыми окнами (без чтения заголовков: только их наличие).</summary>
    private static Dictionary<string, int> WindowedApps()
    {
        var pids = new HashSet<uint>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            if ((GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return true;
            if (GetWindowTextLength(h) == 0) return true;
            NativeMethods.GetWindowThreadProcessId(h, out uint pid);
            pids.Add(pid);
            return true;
        }, IntPtr.Zero);
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (uint pid in pids)
        {
            if (pid == Environment.ProcessId) continue;
            string name = NameOf((int)pid);
            if (name.Length == 0 || Ignored.Contains(name)) continue;
            result.TryAdd(name, (int)pid);
        }
        return result;
    }
}
