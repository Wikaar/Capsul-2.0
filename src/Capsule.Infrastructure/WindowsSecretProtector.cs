using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Capsule.Infrastructure;

/// <summary>Protects user secrets with Windows DPAPI so they can be used only by the current Windows user.</summary>
public static class WindowsSecretProtector
{
    public static string Protect(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI is required.");
        if (secret.Length == 0) return string.Empty;
        var bytes = System.Text.Encoding.UTF8.GetBytes(secret);
        try { return Convert.ToBase64String(Transform(bytes, protect: true)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static string Unprotect(string protectedSecret)
    {
        ArgumentNullException.ThrowIfNull(protectedSecret);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows DPAPI is required.");
        if (protectedSecret.Length == 0) return string.Empty;
        var encrypted = Convert.FromBase64String(protectedSecret);
        var bytes = Transform(encrypted, protect: false);
        try { return System.Text.Encoding.UTF8.GetString(bytes); }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static byte[] Transform(byte[] input, bool protect)
    {
        var inputPtr = Marshal.AllocHGlobal(input.Length);
        try
        {
            Marshal.Copy(input, 0, inputPtr, input.Length);
            var inputBlob = new DataBlob(input.Length, inputPtr);
            DataBlob outputBlob;
            var success = protect
                ? CryptProtectData(ref inputBlob, "Capsule Fish Audio credential", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x1, out outputBlob)
                : CryptUnprotectData(ref inputBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x1, out outputBlob);
            if (!success) throw new CryptographicException(Marshal.GetLastWin32Error());
            try
            {
                var output = new byte[outputBlob.Length];
                Marshal.Copy(outputBlob.Data, output, 0, output.Length);
                return output;
            }
            finally { LocalFree(outputBlob.Data); }
        }
        finally { Marshal.FreeHGlobal(inputPtr); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob(int length, IntPtr data)
    {
        public int Length = length;
        public IntPtr Data = data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input, string description, IntPtr entropy, IntPtr reserved,
        IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved,
        IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
