using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using ManagedShell.WindowsTasks;

namespace CapsulDock.Services;

/// <summary>Запущенная программа: все её окна из списка задач Windows (ManagedShell).</summary>
public sealed class RunningApp
{
    public string Key { get; }
    public string Name { get; }
    /// <summary>Путь к exe (у приложений Microsoft Store — null).</summary>
    public string? ExePath { get; }
    public string? Aumid { get; }
    public List<ApplicationWindow> Windows { get; } = new();
    public ImageSource? WindowIcon => Windows.Select(w => w.Icon).FirstOrDefault(i => i != null);

    public RunningApp(ApplicationWindow first)
    {
        if (first.IsUWP && !string.IsNullOrEmpty(first.AppUserModelID))
        {
            Aumid = first.AppUserModelID;
            Key = "uwp:" + Aumid;
            Name = string.IsNullOrWhiteSpace(first.Title) ? Aumid : first.Title;
        }
        else if (!string.IsNullOrEmpty(first.WinFileName))
        {
            ExePath = first.WinFileName;
            Key = "exe:" + ExePath.ToLowerInvariant();
            // программы из Microsoft Store (Claude, WhatsApp…) лежат в защищённой папке WindowsApps:
            // их exe нельзя запустить напрямую, только через пакет — запоминаем его AUMID
            Aumid = PackagedApps.AumidFromExe(ExePath);
            string file = Path.GetFileNameWithoutExtension(ExePath);
            Name = file.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? "Проводник"
                : !string.IsNullOrWhiteSpace(first.WinFileDescription) ? first.WinFileDescription
                : file;
        }
        else
        {
            // нет доступа к процессу (например, запущен от администратора) — отдельной кнопкой по окну
            Key = "hwnd:" + first.Handle;
            Name = first.Title ?? "Окно";
        }
    }

    /// <summary>Эта программа — тот же ярлык, что закреплён в доке.</summary>
    public bool Matches(AppItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.Args) || Launcher.IsUri(item.Path)) return false;
        if (Aumid != null)
        {
            if (item.Path.Equals(@"shell:AppsFolder\" + Aumid, StringComparison.OrdinalIgnoreCase)) return true;
            // ярлык на рабочем столе, указывающий на приложение из Store
            if (string.Equals(ShellLink.AppId(item.Path), Aumid, StringComparison.OrdinalIgnoreCase)) return true;
        }
        if (ExePath == null) return false;
        string target = ShellLink.Target(item.Path);
        return target.Equals(ExePath, StringComparison.OrdinalIgnoreCase)
               || (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                   && Path.GetFileName(target).Equals(Path.GetFileName(ExePath), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Нажатие на значок: одно окно — показать или свернуть, если оно уже впереди;
    /// несколько окон — по очереди переключаться между ними.
    /// </summary>
    public void Activate(IntPtr previousForeground)
    {
        if (Windows.Count == 0) return;
        int index = Windows.FindIndex(w => w.Handle == previousForeground);
        if (Windows.Count == 1)
        {
            ApplicationWindow w = Windows[0];
            if (index == 0 && !w.IsMinimized) w.Minimize();
            else w.BringToFront();
            return;
        }
        Windows[index < 0 ? 0 : (index + 1) % Windows.Count].BringToFront();
    }

    public AppItem ToAppItem() => Aumid != null
        ? new AppItem { Path = @"shell:AppsFolder\" + Aumid, Name = Name }
        : new AppItem { Path = ExePath ?? "", Name = Name };
}
