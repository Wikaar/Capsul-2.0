using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace CapsulDock.Services;

/// <summary>Раскладка клавиатуры активного окна и её переключение.</summary>
internal static class KeyboardLayouts
{
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[]? list);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;

    private static IntPtr Current(IntPtr window)
    {
        uint thread = window == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(window, out _);
        return GetKeyboardLayout(thread);
    }

    /// <summary>«RU», «EN», «DE» — язык раскладки окна.</summary>
    public static string Name(IntPtr window)
    {
        try
        {
            int lang = (int)((long)Current(window) & 0xFFFF);
            return new CultureInfo(lang).TwoLetterISOLanguageName.ToUpperInvariant();
        }
        catch
        {
            return "—";
        }
    }

    /// <summary>Следующая раскладка из списка Windows — для окна, в котором печатают.</summary>
    public static void Next(IntPtr window)
    {
        try
        {
            int n = GetKeyboardLayoutList(0, null);
            if (n < 2) return;
            var list = new IntPtr[n];
            GetKeyboardLayoutList(n, list);
            IntPtr cur = Current(window);
            int i = Array.IndexOf(list, cur);
            IntPtr next = list[(i + 1) % n];
            if (window != IntPtr.Zero) PostMessage(window, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, next);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}

/// <summary>Есть ли сеть и какая: Wi-Fi, кабель или нет подключения.</summary>
internal static class NetworkState
{
    /// <returns>значок Segoe MDL2, подпись, есть ли подключение</returns>
    public static (string glyph, string text, bool online) Current()
    {
        try
        {
            NetworkInterface? best = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel
                            && n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)))
                .OrderBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 1 : 0)
                .FirstOrDefault();
            if (best == null) return ("", "Нет подключения к сети", false);
            return best.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                ? ("", $"Wi-Fi: {best.Name}", true)
                : ("", $"Сеть: {best.Name}", true);
        }
        catch
        {
            return ("", "Сеть", true);
        }
    }

    /// <summary>Список сетей Windows (то же окно, что по значку сети на панели задач).</summary>
    public static void OpenFlyout()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-availablenetworks:") { UseShellExecute = true });
        }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:network") { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error(ex); }
        }
    }
}
