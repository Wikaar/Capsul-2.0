using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace CapsulDock.Services;

/// <summary>
/// Большие значки программ (до 256×256) — как в Проводнике в режиме «Огромные значки».
/// Загружаются в отдельном STA-потоке (оболочке Windows нужен STA) и кэшируются.
/// </summary>
internal static class IconLoader
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int size, ref BITMAP bmp);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

    private const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<(string path, int size, TaskCompletionSource<ImageSource?> tcs)> Queue = new();

    static IconLoader()
    {
        var t = new Thread(Worker) { IsBackground = true, Name = "IconLoader" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    public static Task<ImageSource?> GetAsync(string path, int size = 256)
    {
        if (string.IsNullOrWhiteSpace(path)) return Task.FromResult<ImageSource?>(null);
        return Cache.GetOrAdd(path + "|" + size, _ =>
        {
            var tcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Queue.Add((path, size, tcs));
            return tcs.Task;
        });
    }

    /// <summary>Превью файла (картинка, видео, PDF — как в Проводнике), для остальных — значок.</summary>
    public static Task<ImageSource?> ThumbAsync(string path, int size = 256)
    {
        if (string.IsNullOrWhiteSpace(path)) return Task.FromResult<ImageSource?>(null);
        return Cache.GetOrAdd(path + "|t" + size, _ =>
        {
            var tcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Queue.Add((path, -size, tcs)); // отрицательный размер — превью, а не значок
            return tcs.Task;
        });
    }

    public static void Forget(string path)
    {
        foreach (string key in Cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
            Cache.TryRemove(key, out _);
    }

    private static void Worker()
    {
        foreach (var (path, size, tcs) in Queue.GetConsumingEnumerable())
        {
            ImageSource? img = null;
            try { img = Load(path, size); }
            catch (Exception ex) { Log.Write($"icon {path}: {ex.Message}"); }
            tcs.TrySetResult(img);
        }
    }

    private static ImageSource? Load(string path, int size)
    {
        // системные папки хранятся как shell:::{CLSID}; оболочке для значка нужен ::{CLSID}
        if (path.StartsWith("shell:::", StringComparison.OrdinalIgnoreCase)) path = path["shell:".Length..];
        bool thumb = size < 0;
        size = Math.Abs(size);
        SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out IShellItemImageFactory factory);
        try
        {
            int hr = factory.GetImage(new SIZE { cx = size, cy = size }, (thumb ? 0 : SIIGBF_ICONONLY) | SIIGBF_BIGGERSIZEOK, out IntPtr hbm);
            if (hr != 0 || hbm == IntPtr.Zero) return null;
            try { return FromHBitmap(hbm); }
            finally { DeleteObject(hbm); }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>HBITMAP с альфа-каналом → BitmapSource (Imaging.CreateBitmapSourceFromHBitmap теряет прозрачность).</summary>
    private static BitmapSource? FromHBitmap(IntPtr hbm)
    {
        var bmp = new BITMAP();
        if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), ref bmp) == 0) return null;
        int w = bmp.bmWidth, h = Math.Abs(bmp.bmHeight);
        var bi = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h, // сверху вниз
            biPlanes = 1,
            biBitCount = 32,
        };
        byte[] px = new byte[w * h * 4];
        IntPtr dc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(dc, hbm, 0, (uint)h, px, ref bi, 0) == 0) return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }

        // старые значки без альфа-канала: прозрачность 0 у всех точек — делаем непрозрачными
        bool anyAlpha = false;
        for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha) for (int i = 3; i < px.Length; i += 4) px[i] = 255;

        BitmapSource src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        src.Freeze();
        return src;
    }
}

/// <summary>Чтение ярлыков .lnk: куда они указывают.</summary>
internal static class ShellLink
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class CShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr fd, uint flags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file, bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PROPERTYKEY key);
        void GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        void SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        private ushort r1, r2, r3;
        public IntPtr p;
        private IntPtr p2;
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pv);

    private const ushort VT_LPWSTR = 31;
    // PKEY_AppUserModel_ID
    private static PROPERTYKEY AppIdKey = new() { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };

    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string?> AppIds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>AUMID приложения, на которое указывает ярлык (ярлыки приложений из Store), или null.</summary>
    public static string? AppId(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        return AppIds.GetOrAdd(path, p =>
        {
            try
            {
                var link = (IShellLinkW)new CShellLink();
                try
                {
                    ((IPersistFile)link).Load(p, 0);
                    var store = (IPropertyStore)link;
                    store.GetValue(ref AppIdKey, out PROPVARIANT v);
                    try { return v.vt == VT_LPWSTR ? Marshal.PtrToStringUni(v.p) : null; }
                    finally { PropVariantClear(ref v); }
                }
                finally
                {
                    Marshal.ReleaseComObject(link);
                }
            }
            catch
            {
                return null;
            }
        });
    }

    /// <summary>Путь, на который указывает ярлык; для обычного файла — сам путь.</summary>
    public static string Target(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
        return Cache.GetOrAdd(path, p =>
        {
            try
            {
                var link = (IShellLinkW)new CShellLink();
                ((IPersistFile)link).Load(p, 0);
                var sb = new StringBuilder(1024);
                link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                Marshal.ReleaseComObject(link);
                return sb.Length > 0 ? Environment.ExpandEnvironmentVariables(sb.ToString()) : p;
            }
            catch
            {
                return p;
            }
        });
    }
}

/// <summary>
/// Программы из Microsoft Store (упакованные, MSIX): их exe лежит в C:\Program Files\WindowsApps,
/// и Windows не даёт запускать его напрямую («Отказано в доступе»). Запускать нужно через
/// shell:AppsFolder\&lt;AUMID&gt;, где AUMID = семейство пакета + "!" + Id приложения из AppxManifest.xml.
/// </summary>
internal static class PackagedApps
{
    private const string Marker = @"\WindowsApps\";
    private static readonly ConcurrentDictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsPackaged(string? path) =>
        path != null && path.Contains(Marker, StringComparison.OrdinalIgnoreCase);

    /// <summary>AUMID для exe из папки WindowsApps, иначе null.</summary>
    public static string? AumidFromExe(string? exePath)
    {
        if (!IsPackaged(exePath)) return null;
        return Cache.GetOrAdd(exePath!, Resolve);
    }

    private static string? Resolve(string exe)
    {
        try
        {
            int start = exe.IndexOf(Marker, StringComparison.OrdinalIgnoreCase) + Marker.Length;
            int end = exe.IndexOf('\\', start);
            if (end < 0) return null;
            // папка пакета: Имя_Версия_Архитектура_Ресурс_ИздательId (в имени пакета подчёркиваний не бывает)
            string folder = exe[start..end];
            string[] parts = folder.Split('_');
            if (parts.Length < 5) return null;
            string family = parts[0] + "_" + parts[^1];

            string manifest = Path.Combine(exe[..end], "AppxManifest.xml");
            string relative = exe[(end + 1)..];
            // программа обновилась через Store: папки старой версии больше нет —
            // берём манифест из папки текущей установленной версии того же пакета
            if (!File.Exists(manifest) && InstalledFolder(family) is { } current)
                manifest = Path.Combine(current, "AppxManifest.xml");
            List<XElement> apps = XDocument.Load(manifest).Descendants()
                .Where(e => e.Name.LocalName == "Application").ToList();
            XElement? app = apps.FirstOrDefault(a =>
                    string.Equals(((string?)a.Attribute("Executable"))?.Replace('/', '\\'), relative, StringComparison.OrdinalIgnoreCase))
                ?? (apps.Count == 1 ? apps[0] : null);
            string? id = (string?)app?.Attribute("Id");
            return id == null ? null : family + "!" + id;
        }
        catch (Exception ex)
        {
            Log.Write($"packaged app {exe}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Папка установленной сейчас версии пакета по его семейству (Имя_ИздательId).</summary>
    private static string? InstalledFolder(string family)
    {
        try
        {
            var manager = new Windows.Management.Deployment.PackageManager();
            return manager.FindPackagesForUser(string.Empty, family)
                .Select(p => p.InstalledLocation?.Path)
                .FirstOrDefault(d => d != null && File.Exists(Path.Combine(d, "AppxManifest.xml")));
        }
        catch (Exception ex)
        {
            Log.Write($"package {family}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// exe из WindowsApps → shell:AppsFolder\&lt;AUMID&gt;. Путь к exe содержит версию программы
    /// и ломается после каждого обновления из Store, а AUMID от версии не зависит.
    /// </summary>
    public static string StablePath(string path) =>
        AumidFromExe(path) is { } aumid ? @"shell:AppsFolder\" + aumid : path;

    private static readonly ConcurrentDictionary<string, string?> ExeCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Для значка: exe текущей версии программы из Store (по shell:AppsFolder\AUMID или по старому пути к exe).
    /// Значок плитки из shell:AppsFolder рисуется на цветном фоне, а у exe — обычный, как у остальных программ.
    /// </summary>
    public static string IconSource(string path)
    {
        const string apps = @"shell:AppsFolder\";
        string? aumid = path.StartsWith(apps, StringComparison.OrdinalIgnoreCase) ? path[apps.Length..] : AumidFromExe(path);
        if (aumid == null) return path;
        return ExeCache.GetOrAdd(aumid, ExeForAumid) ?? path;
    }

    private static string? ExeForAumid(string aumid)
    {
        try
        {
            int bang = aumid.IndexOf('!');
            if (bang < 0) return null;
            if (InstalledFolder(aumid[..bang]) is not { } folder) return null;
            string id = aumid[(bang + 1)..];
            string? exe = XDocument.Load(Path.Combine(folder, "AppxManifest.xml")).Descendants()
                .Where(e => e.Name.LocalName == "Application")
                .FirstOrDefault(a => string.Equals((string?)a.Attribute("Id"), id, StringComparison.OrdinalIgnoreCase))
                ?.Attribute("Executable")?.Value;
            if (string.IsNullOrEmpty(exe)) return null;
            string full = Path.Combine(folder, exe.Replace('/', '\\'));
            return File.Exists(full) ? full : null;
        }
        catch (Exception ex)
        {
            Log.Write($"package exe {aumid}: {ex.Message}");
            return null;
        }
    }
}

/// <summary>Системные значки, которые можно закрепить в панели: «Этот компьютер», «Корзина» и т. п.</summary>
internal static class SystemItems
{
    public const string RecycleBin = "shell:::{645FF040-5081-101B-9F08-00AA002F954E}";

    public static readonly (string Name, string Path)[] All =
    {
        ("Этот компьютер", "shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}"),
        ("Корзина", RecycleBin),
        ("Загрузки", "shell:Downloads"),
        ("Документы", "shell:Personal"),
        ("Сеть", "shell:::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}"),
        ("Панель управления", "shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}"),
    };

    public static bool IsSystem(string path) => path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);

    public static bool RecycleBinEmpty()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 && info.i64NumItems == 0;
    }

    /// <summary>Очистить корзину (Windows сама спросит подтверждение).</summary>
    public static void EmptyRecycleBin()
    {
        SHEmptyRecycleBin(IntPtr.Zero, null, 0);
        IconLoader.Forget(RecycleBin);
    }
}

/// <summary>Картинка ярлыка: обложка игры (jpg/png) или значок программы.</summary>
internal static class ItemImages
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<ImageSource?>> Covers = new(StringComparer.OrdinalIgnoreCase);

    public static bool HasCover(AppItem item) =>
        item.Image != null && (item.Image.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                               || item.Image.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                               || item.Image.EndsWith(".png", StringComparison.OrdinalIgnoreCase));

    /// <summary>Значок: из файла картинки-значка (exe игры) или из самого ярлыка.</summary>
    public static Task<ImageSource?> IconAsync(AppItem item, int size = 256)
    {
        string source = item.Image != null && !HasCover(item) ? item.Image
            : Launcher.IsUri(item.Path) && GameScanner.SteamPath() is { } steam ? Path.Combine(steam, "steam.exe")
            : PackagedApps.IconSource(item.Path);
        return IconLoader.GetAsync(source, size);
    }

    /// <summary>Подставить значок ярлыка в картинку, когда загрузится (ошибка — в журнал, картинка остаётся пустой).</summary>
    public static async void LoadIconInto(System.Windows.Controls.Image img, AppItem item, int size = 256)
    {
        try
        {
            img.Source = await IconAsync(item, size);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Обложка игры фоном рамки, когда загрузится.</summary>
    public static async void LoadCoverInto(System.Windows.Controls.Border b, AppItem item)
    {
        try
        {
            ImageSource? cover = await CoverAsync(item);
            if (cover != null) b.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Файл: сразу значок (size), затем превью (thumb), если Windows его умеет.</summary>
    public static async void LoadThumbInto(System.Windows.Controls.Image img, string path, int size, int thumb)
    {
        try
        {
            img.Source = await IconLoader.GetAsync(path, size);
            ImageSource? big = await IconLoader.ThumbAsync(path, thumb);
            if (big != null) img.Source = big;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    public static Task<ImageSource?> CoverAsync(AppItem item)
    {
        if (!HasCover(item) || !File.Exists(item.Image)) return Task.FromResult<ImageSource?>(null);
        return Covers.GetOrAdd(item.Image!, path => Task.Run<ImageSource?>(() =>
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.UriSource = new Uri(path);
                img.DecodePixelWidth = 300;
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch
            {
                return null;
            }
        }));
    }
}

/// <summary>Запуск программ и переключение на уже открытые окна.</summary>
internal static class Launcher
{
    /// <summary>Имя процесса (без .exe) программы, на которую указывает ярлык, или null.</summary>
    public static string? ProcessName(AppItem item)
    {
        string target = ShellLink.Target(item.Path);
        return target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(target) : null;
    }

    public static bool IsUri(string path) => path.Contains("://", StringComparison.Ordinal);

    private static bool IsExplorer(string? name) => string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase);

    /// <summary>Есть ли у программы открытые окна (точка под значком в доке).</summary>
    public static bool IsRunning(AppItem item)
    {
        if (IsUri(item.Path) || !string.IsNullOrWhiteSpace(item.Args)) return false;
        string? name = ProcessName(item);
        if (name == null) return false;
        // explorer.exe всегда работает как оболочка Windows — смотрим, открыто ли окно Проводника
        if (IsExplorer(name)) return Native.FindWindow("CabinetWClass", null) != IntPtr.Zero;
        Process[] ps = Process.GetProcessesByName(name);
        bool any = ps.Length > 0;
        foreach (Process p in ps) p.Dispose();
        return any;
    }

    /// <summary>
    /// Нажатие на значок: программа открыта — переключиться на её окно (а если оно уже впереди — свернуть),
    /// иначе — запустить. Возвращает true, если программа запускается (для анимации «прыжка»).
    /// </summary>
    public static bool Activate(AppItem item, IntPtr previousForeground = default, string source = "")
    {
        bool launched = ActivateCore(item, previousForeground);
        // журнал привычек: запуск из дока или Launchpad (только имя программы)
        if (launched && source.Length > 0)
            WikarIsland.Services.Habits.ActivityLog.Add(new WikarIsland.Services.Habits.ActivityEvent(DateTime.Now, source, HabitName(item)));
        return launched;
    }

    /// <summary>Имя программы для журнала привычек: имя процесса, как его видит слежение за окнами, иначе название ярлыка.</summary>
    public static string HabitName(AppItem item) =>
        (ProcessName(item) ?? (string.IsNullOrWhiteSpace(item.Name) ? DisplayName(item.Path) : item.Name)).ToLowerInvariant();

    private static bool ActivateCore(AppItem item, IntPtr previousForeground)
    {
        // ссылки (steam://…) и запуск с параметрами (игры Battle.net через клиент) — всегда запуск:
        // иначе нажатие на игру просто переключило бы на окно лаунчера
        string? name = string.IsNullOrWhiteSpace(item.Args) && !IsUri(item.Path) ? ProcessName(item) : null;
        if (name != null && !IsExplorer(name))
        {
            IntPtr window = MainWindowOf(name);
            if (window != IntPtr.Zero)
            {
                // нажатие на док делает активным сам док — смотрим, какое окно было активным до него
                IntPtr fg = Native.GetForegroundWindow();
                if (fg != window && previousForeground != IntPtr.Zero) fg = previousForeground;
                if (fg == window && !Native.IsIconic(window))
                {
                    Native.ShowWindow(window, Native.SW_MINIMIZE);
                }
                else
                {
                    Native.ShowWindow(window, Native.IsIconic(window) ? Native.SW_RESTORE : Native.SW_SHOW);
                    Native.SetForegroundWindow(window);
                }
                return false;
            }
        }
        Launch(item);
        return true;
    }

    public static void Launch(AppItem item)
    {
        try
        {
            string path = item.Path;
            // exe из WindowsApps (закреплён раньше из запущенных программ) — запускаем через пакет
            if (PackagedApps.AumidFromExe(ShellLink.Target(path)) is { } aumid) path = @"shell:AppsFolder\" + aumid;
            // приложения Microsoft Store: shell:AppsFolder\<AUMID> открывает Проводник
            var psi = path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                ? new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true }
                : new ProcessStartInfo(path) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(item.Args)) psi.Arguments = item.Args;
            if (!IsUri(path) && !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                string dir = Path.GetDirectoryName(ShellLink.Target(item.Path)) ?? "";
                if (Directory.Exists(dir)) psi.WorkingDirectory = dir;
            }
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            MessageBox.Show($"Не удалось открыть:\n{item.Path}\n\n{ex.Message}", "Capsul Dock",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static void ShowInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    /// <summary>Видимое главное окно процесса с таким именем.</summary>
    private static IntPtr MainWindowOf(string processName)
    {
        var pids = new HashSet<uint>();
        foreach (Process p in Process.GetProcessesByName(processName))
        {
            pids.Add((uint)p.Id);
            p.Dispose();
        }
        if (pids.Count == 0) return IntPtr.Zero;

        IntPtr found = IntPtr.Zero;
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) && !Native.IsIconic(h)) return true;
            if (Native.GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (!pids.Contains(pid)) return true;
            if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return true;
            if (!Native.GetWindowRect(h, out Native.RECT r) || r.Width < 50 || r.Height < 50)
            {
                if (!Native.IsIconic(h)) return true;
            }
            found = h;
            return false; // окна перечисляются сверху вниз — первое подходящее самое верхнее
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Имя для подписи: название ярлыка или описание программы.</summary>
    public static string DisplayName(string path)
    {
        try
        {
            if (Directory.Exists(path)) return new DirectoryInfo(path).Name;
            if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                string? desc = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc) && desc.Length <= 40) return desc.Trim();
            }
        }
        catch
        {
            // ниже — имя файла
        }
        return Path.GetFileNameWithoutExtension(path);
    }
}

/// <summary>Программы из меню «Пуск» — для быстрого добавления в Launchpad.</summary>
internal static class StartMenu
{
    public static List<AppItem> Scan()
    {
        var result = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };
        foreach (string root in roots)
        {
            string programs = Path.Combine(root, "Programs");
            if (!Directory.Exists(programs)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(programs, "*.lnk", SearchOption.AllDirectories).ToList(); }
            catch { continue; }
            foreach (string f in files)
            {
                string name = Path.GetFileNameWithoutExtension(f);
                // справка, удаление, readme — не программы
                string lower = name.ToLowerInvariant();
                if (lower.Contains("uninstall") || lower.Contains("удал") || lower.Contains("readme") || lower.Contains("help")
                    || lower.Contains("справк") || lower.Contains("documentation")) continue;
                result.TryAdd(name, new AppItem { Path = f, Name = name });
            }
        }
        return result.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
