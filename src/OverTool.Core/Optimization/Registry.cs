using System.Security;
using Microsoft.Win32;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;

namespace OverTool.Core.Optimization;

/// <summary>Accesso al registro a 64 bit (HKCU / HKLM) con gestione dei permessi.</summary>
public static class Reg
{
    public sealed record Value(bool Exists, object? Data, RegistryValueKind Kind);

    private static RegistryKey Base(string hive) =>
        RegistryKey.OpenBaseKey(hive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);

    public static Value Read(string hive, string path, string name)
    {
        try
        {
            using var b = Base(hive);
            using var k = b.OpenSubKey(path);
            if (k is null || Array.IndexOf(k.GetValueNames(), name) < 0) return new Value(false, null, RegistryValueKind.None);
            return new Value(true, k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), k.GetValueKind(name));
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return new Value(false, null, RegistryValueKind.None);
        }
    }

    public static void Write(string hive, string path, string name, object value, RegistryValueKind kind)
    {
        using var b = Base(hive);
        using var k = b.CreateSubKey(path, writable: true) ?? throw new IOException("cannot open " + path);
        k.SetValue(name, value, kind);
    }

    public static void Delete(string hive, string path, string name)
    {
        try
        {
            using var b = Base(hive);
            using var k = b.OpenSubKey(path, writable: true);
            k?.DeleteValue(name, throwOnMissingValue: false);
        }
        catch (Exception e) when (e is IOException && e is not UnauthorizedAccessException) { /* chiave assente */ }
    }

    /// <summary>Testo dell'errore, con il messaggio dedicato quando mancano i permessi.</summary>
    public static string ErrorText(Exception e) =>
        e is UnauthorizedAccessException or SecurityException ? Loc.T("opt_need_admin") : e.Message;

    public static string RunKey => @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static string ApprovedKey => @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
}

/// <summary>powercfg: piani energetici e impostazioni del piano attivo.</summary>
public static class PowerCfg
{
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    public const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    private static readonly System.Text.RegularExpressions.Regex GuidRe =
        new(@"[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex HexRe =
        new(@"0x[0-9a-fA-F]{1,8}", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static string? ExtractGuid(string text)
    {
        var m = GuidRe.Match(text);
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    public static string? Active()
    {
        var (rc, o) = Sys.Run("powercfg", new[] { "/getactivescheme" }, 8000);
        return rc == 0 ? ExtractGuid(o) : null;
    }

    public static string SetActive(string guid)
    {
        var (rc, o) = Sys.Run("powercfg", new[] { "/setactive", guid }, 8000);
        return rc == 0 ? "" : (o.Length > 0 ? o : "powercfg error");
    }

    /// <summary>Valore corrente (alimentazione di rete) di un'impostazione del piano attivo.</summary>
    public static int? GetAc(string sub, string setting)
    {
        var (rc, o) = Sys.Run("powercfg", new[] { "/query", "SCHEME_CURRENT", sub, setting }, 8000);
        if (rc != 0) return null;
        var vals = HexRe.Matches(o).Select(m => m.Value).ToList();
        if (vals.Count < 2) return null;
        // ultimi due valori: indice CA, indice CC
        return int.TryParse(vals[^2].AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : null;
    }

    public static string SetAc(string sub, string setting, int value)
    {
        var (rc, o) = Sys.Run("powercfg", new[] { "/setacvalueindex", "SCHEME_CURRENT", sub, setting, value.ToString() }, 8000);
        if (rc != 0) return o.Length > 0 ? o : "powercfg error";
        return SetActive("SCHEME_CURRENT");
    }

    public static string Duplicate(string sourceGuid)
    {
        var (rc, o) = Sys.Run("powercfg", new[] { "/duplicatescheme", sourceGuid }, 8000);
        return rc == 0 ? ExtractGuid(o) ?? "" : "";
    }

    /// <summary>Limita lo stato massimo del processore nel piano energetico attivo.</summary>
    public static string SetCpuMaxState(int pct)
    {
        var errs = new List<string>();
        foreach (var flag in new[] { "/setacvalueindex", "/setdcvalueindex" })
        {
            var (rc, o) = Sys.Run("powercfg", new[] { flag, "SCHEME_CURRENT", "SUB_PROCESSOR", "PROCTHROTTLEMAX", pct.ToString() }, 8000);
            if (rc != 0) errs.Add(o);
        }
        var (rc2, o2) = Sys.Run("powercfg", new[] { "/setactive", "SCHEME_CURRENT" }, 8000);
        if (rc2 != 0) errs.Add(o2);
        return string.Join(" ", errs);
    }
}
