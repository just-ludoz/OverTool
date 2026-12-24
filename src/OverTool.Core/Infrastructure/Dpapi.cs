using System.Runtime.InteropServices;

namespace OverTool.Core.Infrastructure;

/// <summary>Cifratura DPAPI dell'utente corrente (per la chiave API): il file delle impostazioni non contiene mai la chiave in chiaro.</summary>
public static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    private static byte[]? Run(bool protect, byte[] data)
    {
        IntPtr buf = Marshal.AllocHGlobal(data.Length);
        try
        {
            Marshal.Copy(data, 0, buf, data.Length);
            var input = new Blob { Size = data.Length, Data = buf };
            Blob output;
            bool ok = protect
                ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) return null;
            var bytes = new byte[output.Size];
            Marshal.Copy(output.Data, bytes, 0, output.Size);
            LocalFree(output.Data);
            return bytes;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    /// <summary>Testo cifrato in base64, oppure null se non disponibile (non Windows).</summary>
    public static string? Protect(string plain)
    {
        if (!AppInfo.IsWindows || plain.Length == 0) return null;
        var r = Run(true, System.Text.Encoding.UTF8.GetBytes(plain));
        return r is null ? null : Convert.ToBase64String(r);
    }

    public static string? Unprotect(string? base64)
    {
        if (!AppInfo.IsWindows || string.IsNullOrEmpty(base64)) return null;
        try
        {
            var r = Run(false, Convert.FromBase64String(base64));
            return r is null ? null : System.Text.Encoding.UTF8.GetString(r);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
