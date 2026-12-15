using System;
using Microsoft.Win32;

namespace CapsulDock.Services;

/// <summary>Запуск вместе с Windows: запись в HKCU\...\Run (без прав администратора).</summary>
internal static class AutoStart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "CapsulDock";

    public static void Apply(bool enabled)
    {
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            if (run == null) return;
            if (enabled && Environment.ProcessPath is { } exe) run.SetValue(Name, $"\"{exe}\"");
            else run.DeleteValue(Name, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}
