using System;
using System.Security.Cryptography;
using System.Text;

namespace WikarIsland.Services;

/// <summary>
/// Ключи и токены в настройках: шифруются DPAPI под текущего пользователя Windows (base64 в settings.json).
/// Раньше одна и та же пара Protect/Unprotect была скопирована в пять классов.
/// </summary>
public static class Secrets
{
    /// <summary>Зашифровать (пробелы по краям отбрасываются; пусто — пустая строка).</summary>
    public static string Protect(string? value) => string.IsNullOrWhiteSpace(value) ? "" :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), null, DataProtectionScope.CurrentUser));

    /// <summary>Расшифровать; не вышло (другой пользователь или компьютер, испорченная строка) — пустая строка.</summary>
    public static string Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser));
        }
        catch
        {
            return "";
        }
    }
}
