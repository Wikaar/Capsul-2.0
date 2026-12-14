using System;
using System.Runtime.InteropServices;
using System.Text;

namespace CapsulDock.Services;

/// <summary>
/// Выделенный файл в активном окне Проводника (с учётом вкладок Windows 11) или на рабочем столе — через COM оболочки.
/// Вызывать в STA-потоке (потоке окон).
/// </summary>
internal static class ExplorerSelection
{
    public sealed record Item(string Path, bool IsFolder);

    /// <summary>Выделенный файл в окне hwnd (Проводник или рабочий стол). null — ничего не выделено или окно не то.</summary>
    public static Item? Get(IntPtr hwnd)
    {
        try
        {
            string cls = ClassName(hwnd);
            if (cls == "CabinetWClass") return FromExplorer(hwnd);
            if (cls is "Progman" or "WorkerW") return FromDesktop();
        }
        catch (Exception ex)
        {
            Log.Write("быстрый просмотр: не получилось узнать выделенный файл — " + ex.Message);
        }
        return null;
    }

    private static Item? FromExplorer(IntPtr hwnd)
    {
        Type? t = Type.GetTypeFromProgID("Shell.Application");
        if (t == null) return null;
        dynamic shell = Activator.CreateInstance(t)!;
        // Windows 11: у окна с вкладками несколько объектов с одним HWND — активная вкладка первая среди ShellTabWindowClass
        IntPtr activeTab = FindWindowEx(hwnd, IntPtr.Zero, "ShellTabWindowClass", null);
        try
        {
            foreach (dynamic w in shell.Windows())
            {
                try
                {
                    if (new IntPtr((long)w.HWND) != hwnd) continue;
                    if (activeTab != IntPtr.Zero && BrowserWindow((object)w) is IntPtr tab && tab != IntPtr.Zero && tab != activeTab) continue;
                    return First(w.Document);
                }
                catch (COMException)
                {
                    // окно закрылось
                }
                finally
                {
                    Marshal.ReleaseComObject(w);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(shell);
        }
        return null;
    }

    /// <summary>Окно вкладки, которую показывает этот объект Проводника (IShellBrowser::GetWindow).</summary>
    private static IntPtr? BrowserWindow(object window)
    {
        if (ShellBrowser(window) is not IShellBrowser sb) return null;
        try { return sb.GetWindow(out IntPtr h) == 0 ? h : null; }
        finally { Marshal.ReleaseComObject(sb); }
    }

    private static IShellBrowser? ShellBrowser(object o)
    {
        if (o is not IServiceProvider sp) return null;
        Guid sid = SID_STopLevelBrowser, iid = typeof(IShellBrowser).GUID;
        return sp.QueryService(ref sid, ref iid, out object? obj) == 0 ? obj as IShellBrowser : null;
    }

    /// <summary>Рабочий стол: IShellWindows.FindWindowSW(SWC_DESKTOP) → браузер → активный вид → ShellFolderView.</summary>
    private static Item? FromDesktop()
    {
        var windows = (IShellWindows)new CShellWindows();
        object? view = null;
        try
        {
            object loc = 0; // CSIDL_DESKTOP
            object? root = null;
            object disp = windows.FindWindowSW(ref loc, ref root!, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);
            IShellBrowser? sb = ShellBrowser(disp);
            if (sb == null || sb.QueryActiveShellView(out IShellView sv) != 0) return null;
            Guid iid = IID_IDispatch;
            if (sv.GetItemObject(SVGIO_BACKGROUND, ref iid, out view) != 0 || view == null) return null;
            return First(view);
        }
        finally
        {
            if (view != null) Marshal.ReleaseComObject(view);
            Marshal.ReleaseComObject(windows);
        }
    }

    /// <summary>Первый выделенный объект ShellFolderView.</summary>
    private static Item? First(dynamic folderView)
    {
        dynamic? items = folderView.SelectedItems();
        if (items is null) return null;
        if ((int)items!.Count == 0) return null;
        dynamic? item = items!.Item(0);
        if (item is null) return null; // выделение успело сброситься
        string? path = item!.Path;
        // zip для оболочки тоже «папка» — смотрим на диск
        return string.IsNullOrEmpty(path) ? null : new Item(path, System.IO.Directory.Exists(path));
    }

    public static string ClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    // ---------- COM ----------

    private static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IID_IDispatch = new("00020400-0000-0000-C000-000000000046");
    private const int SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1;
    private const uint SVGIO_BACKGROUND = 0;

    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    private class CShellWindows { }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object Item([In, Optional] object index);
        [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
        void Register([MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass, out int cookie);
        void RegisterPending(int threadId, [In] ref object loc, [In] ref object locRoot, int swClass, out int cookie);
        void Revoke(int cookie);
        void OnNavigate(int cookie, [In] ref object loc);
        void OnActivated(int cookie, bool active);
        [return: MarshalAs(UnmanagedType.IDispatch)] object FindWindowSW([In] ref object loc, [In] ref object locRoot, int swClass, out int hwnd, int options);
        void OnCreated(int cookie, [MarshalAs(UnmanagedType.IUnknown)] object punk);
        void ProcessAttachDetach(bool attach);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
        [PreserveSig] int ContextSensitiveHelp(bool enter);
        [PreserveSig] int InsertMenusSB(IntPtr shared, IntPtr widths);
        [PreserveSig] int SetMenuSB(IntPtr shared, IntPtr olemenu, IntPtr active);
        [PreserveSig] int RemoveMenusSB(IntPtr shared);
        [PreserveSig] int SetStatusTextSB(IntPtr text);
        [PreserveSig] int EnableModelessSB(bool enable);
        [PreserveSig] int TranslateAcceleratorSB(IntPtr msg, short id);
        [PreserveSig] int BrowseObject(IntPtr pidl, uint flags);
        [PreserveSig] int GetViewStateStream(uint mode, out IntPtr stream);
        [PreserveSig] int GetControlWindow(uint id, out IntPtr hwnd);
        [PreserveSig] int SendControlMsg(uint id, uint msg, IntPtr w, IntPtr l, out IntPtr ret);
        [PreserveSig] int QueryActiveShellView(out IShellView view);
        [PreserveSig] int OnViewWindowActive(IShellView view);
        [PreserveSig] int SetToolbarItems(IntPtr buttons, uint count, uint flags);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
        [PreserveSig] int ContextSensitiveHelp(bool enter);
        [PreserveSig] int TranslateAccelerator(IntPtr msg);
        [PreserveSig] int EnableModeless(bool enable);
        [PreserveSig] int UIActivate(uint state);
        [PreserveSig] int Refresh();
        [PreserveSig] int CreateViewWindow(IntPtr previous, IntPtr settings, IntPtr browser, IntPtr rect, out IntPtr hwnd);
        [PreserveSig] int DestroyViewWindow();
        [PreserveSig] int GetCurrentInfo(IntPtr settings);
        [PreserveSig] int AddPropertySheetPages(uint reserved, IntPtr fn, IntPtr lparam);
        [PreserveSig] int SaveViewState();
        [PreserveSig] int SelectItem(IntPtr pidl, uint flags);
        [PreserveSig] int GetItemObject(uint item, ref Guid riid, [MarshalAs(UnmanagedType.IDispatch)] out object? ppv);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
}
