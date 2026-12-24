using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Optimization;

public sealed record StartupItem(string Hive, string Name, string Command, bool Enabled);

/// <summary>Pulizia (file temporanei, cestino, DNS, RAM) e app all'avvio di Windows.</summary>
public static class Cleanup
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Elimina i file temporanei piu' vecchi di 24 ore. Restituisce i byte liberati.</summary>
    public static long CleanTemp()
    {
        if (!AppInfo.IsWindows) return 0;
        long freed = 0;
        var cutoff = DateTime.UtcNow.AddDays(-1);
        var dirs = new List<string> { Path.GetTempPath() };
        if (Sys.IsAdmin())
            dirs.Add(Path.Combine(Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows", "Temp"));
        foreach (var raw in dirs)
        {
            string baseDir = Path.GetFullPath(raw).TrimEnd('\\', '/');
            string leaf = Path.GetFileName(baseDir).ToLowerInvariant();
            if (leaf is not ("temp" or "tmp")) continue;   // sicurezza: pulisce solo cartelle chiamate Temp
            freed += CleanDir(baseDir, cutoff, isRoot: true);
        }
        return freed;
    }

    private static long CleanDir(string dir, DateTime cutoff, bool isRoot)
    {
        long freed = 0;
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                if (new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;   // mai seguire i link
                freed += CleanDir(sub, cutoff, isRoot: false);
            }
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                try
                {
                    var fi = new FileInfo(f);
                    if (fi.LinkTarget is not null || fi.LastWriteTimeUtc >= cutoff) continue;
                    long len = fi.Length;
                    fi.Delete();
                    freed += len;
                }
                catch (Exception) { /* file in uso */ }
            }
            if (!isRoot && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);   // solo se vuota
        }
        catch (Exception) { /* cartella non accessibile */ }
        return freed;
    }

    public static string EmptyRecycleBin()
    {
        if (!AppInfo.IsWindows) return "";
        try
        {
            uint rc = SHEmptyRecycleBin(IntPtr.Zero, null, 0x7);   // senza conferme, avanzamento e suoni
            return rc is 0 or 1 or 0x8000FFFF ? "" : $"0x{rc:X8}";   // 0x8000FFFF: cestino gia' vuoto
        }
        catch (Exception e) { return e.Message; }
    }

    public static string FlushDns()
    {
        var (rc, o) = Sys.Run("ipconfig", new[] { "/flushdns" }, 15000);
        return rc == 0 ? "" : o;
    }

    /// <summary>
    /// Chiede a Windows di spostare su disco la memoria inutilizzata dei processi (EmptyWorkingSet).
    /// L'effetto e' temporaneo. Restituisce (byte di RAM resi disponibili, processi elaborati).
    /// </summary>
    public static (long Freed, int Processes) TrimRam()
    {
        if (!AppInfo.IsWindows) return (0, 0);
        double before = NativeSystem.Memory().Avail;
        int count = 0;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id <= 4) continue;
                IntPtr h = OpenProcess(0x0100 | 0x0400, false, p.Id);   // SET_QUOTA | QUERY_INFORMATION
                if (h == IntPtr.Zero) continue;
                try { if (EmptyWorkingSet(h)) count++; }
                finally { CloseHandle(h); }
            }
            catch (Exception) { /* processo protetto */ }
            finally { p.Dispose(); }
        }
        GC.Collect();
        Thread.Sleep(600);
        return ((long)Math.Max(0, NativeSystem.Memory().Avail - before), count);
    }

    /// <summary>Compatta la memoria di OverTool stesso (GC completo + working set): usata dopo l'avvio e quando la finestra viene ridotta a icona.</summary>
    public static void TrimSelf()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            if (AppInfo.IsWindows)
                using (var me = Process.GetCurrentProcess())
                    EmptyWorkingSet(me.Handle);
        }
        catch (Exception) { /* best-effort */ }
    }

    // ---------------------------------------------------------------- app all'avvio (come Gestione attivita')
    public static List<StartupItem> StartupList()
    {
        var res = new List<StartupItem>();
        if (!AppInfo.IsWindows) return res;
        foreach (var hive in new[] { "HKCU", "HKLM" })
        {
            try
            {
                using var b = RegistryKey.OpenBaseKey(hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);
                using var k = b.OpenSubKey(Reg.RunKey);
                if (k is null) continue;
                foreach (var name in k.GetValueNames())
                {
                    var approved = Reg.Read(hive, Reg.ApprovedKey, name);
                    bool off = approved.Data is byte[] { Length: > 0 } bytes && (bytes[0] & 1) != 0;
                    res.Add(new StartupItem(hive, name, Convert.ToString(k.GetValue(name)) ?? "", !off));
                }
            }
            catch (Exception) { /* chiave non leggibile */ }
        }
        return res;
    }

    public static string StartupSet(string hive, string name, bool enabled)
    {
        try
        {
            var data = new byte[12];
            data[0] = (byte)(enabled ? 2 : 3);
            Reg.Write(hive, Reg.ApprovedKey, name, data, RegistryValueKind.Binary);
            return "";
        }
        catch (Exception e) { return Reg.ErrorText(e); }
    }
}
