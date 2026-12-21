using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Hardware;

/// <summary>Informazioni statiche su CPU e schede video (dal registro: nessun processo esterno).</summary>
public static class SystemInfo
{
    private const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11cd-be10-08002be10318}";

    private static RegistryKey? OpenLm(string path)
    {
        try
        {
            using var lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            return lm.OpenSubKey(path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string CpuName()
    {
        if (AppInfo.IsWindows)
        {
            using var k = OpenLm(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (k?.GetValue("ProcessorNameString") is string s && s.Trim().Length > 0)
                return Regex.Replace(s.Trim(), @"\s+", " ");
        }
        return "CPU";
    }

    /// <summary>Frequenza di base (MHz) riportata da Windows.</summary>
    public static double? CpuBaseMhz()
    {
        if (!AppInfo.IsWindows) return null;
        using var k = OpenLm(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return k?.GetValue("~MHz") is int mhz ? mhz : null;
    }

    public static List<string> GpuNames()
    {
        var names = new List<string>();
        if (!AppInfo.IsWindows) return names;
        using var k = OpenLm(DisplayClass);
        if (k is null) return names;
        foreach (var sub in k.GetSubKeyNames())
        {
            try
            {
                using var sk = k.OpenSubKey(sub);
                if (sk?.GetValue("DriverDesc") is string d && d.Trim() is { Length: > 0 } t && !names.Contains(t))
                    names.Add(t);
            }
            catch (Exception) { /* sottochiave non leggibile */ }
        }
        return names;
    }

    /// <summary>VRAM dedicata per scheda (il valore WMI e' limitato a 4 GB, il registro no).</summary>
    public static Dictionary<string, long> VramRegistry()
    {
        var res = new Dictionary<string, long>();
        if (!AppInfo.IsWindows) return res;
        using var k = OpenLm(DisplayClass);
        if (k is null) return res;
        foreach (var sub in k.GetSubKeyNames())
        {
            try
            {
                using var sk = k.OpenSubKey(sub);
                if (sk?.GetValue("DriverDesc") is not string desc) continue;
                long? mem = sk.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long l => l,
                    int i => i,
                    byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                    byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
                    _ => null,
                };
                if (mem is > 0) res[desc] = mem.Value;
            }
            catch (Exception) { /* sottochiave non leggibile */ }
        }
        return res;
    }

    public static string VendorOf(string name)
    {
        string n = name.ToLowerInvariant();
        if (new[] { "nvidia", "geforce", "quadro" }.Any(n.Contains)) return "nvidia";
        if (new[] { "amd", "radeon", "ati " }.Any(n.Contains)) return "amd";
        if (n.Contains("intel")) return "intel";
        return "other";
    }

    public static string OsDescription() => RuntimeInformation.OSDescription;
}
