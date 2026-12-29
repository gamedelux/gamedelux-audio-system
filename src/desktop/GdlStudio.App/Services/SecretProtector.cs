using System.Runtime.InteropServices;
using System.Text;

namespace GdlStudio.App.Services;

/// <summary>Verschlüsselt Geheimnisse (OBS-Passwort) mit Windows-DPAPI für das aktuelle Benutzerkonto.</summary>
internal static class SecretProtector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public nint Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input, string? description, nint entropy, nint reserved, nint prompt, int flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input, nint description, nint entropy, nint reserved, nint prompt, int flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint mem);

    private const int UiForbidden = 0x1;

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var bytes = Encoding.UTF8.GetBytes(plain);
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var input = new DataBlob { Size = bytes.Length, Data = handle.AddrOfPinnedObject() };
            if (!CryptProtectData(ref input, "GAS OBS", 0, 0, 0, UiForbidden, out var output)) return "";
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return Convert.ToBase64String(result);
            }
            finally { LocalFree(output.Data); }
        }
        finally
        {
            Array.Clear(bytes);
            handle.Free();
        }
    }

    public static string Unprotect(string protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return "";
        byte[] bytes;
        try { bytes = Convert.FromBase64String(protectedBase64); }
        catch (FormatException) { return ""; }
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var input = new DataBlob { Size = bytes.Length, Data = handle.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref input, 0, 0, 0, 0, UiForbidden, out var output)) return "";
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                var text = Encoding.UTF8.GetString(result);
                Array.Clear(result);
                return text;
            }
            finally { LocalFree(output.Data); }
        }
        finally { handle.Free(); }
    }
}
