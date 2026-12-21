using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;
using System.Text;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;

namespace OverTool.Core.Infrastructure;

public static class Num
{
    public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
}

/// <summary>Formattazione dei valori mostrati nell'interfaccia.</summary>
public static class Fmt
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Valore con unita', oppure "n/d" se mancante.</summary>
    public static string V(double? v, string format = "0", string suffix = "") =>
        v is null ? Loc.T("none") : v.Value.ToString(format, Inv) + suffix;

    public static string Bytes(double n)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (n >= 1024 && i < units.Length - 1) { n /= 1024; i++; }
        return i == 0 ? $"{n:0} B" : $"{n.ToString("0.0", Inv)} {units[i]}";
    }

    public static string Duration(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return (ts.Days > 0 ? $"{ts.Days}d " : "") + $"{ts.Hours:00}:{ts.Minutes:00}:{ts.Seconds:00}";
    }

    /// <summary>"min/max/media" oppure n/d.</summary>
    public static string Range(StatRange? st, string suffix = "") =>
        st is null ? Loc.T("none") : $"{st.Value.Min:0}/{st.Value.Max:0}/{st.Value.Avg:0}{suffix}";
}

/// <summary>Esecuzione di comandi e controlli di sistema.</summary>
public static class Sys
{
    /// <summary>Esegue un programma senza finestra. Restituisce (codice di uscita, output).</summary>
    public static (int Code, string Output) Run(string file, IEnumerable<string> args, int timeoutMs = 10000)
    {
        try
        {
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return (1, "cannot start " + file);
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch (Exception) { /* gia' terminato */ }
                return (1, "timeout");
            }
            Task.WaitAll(new Task[] { stdout, stderr }, 2000);
            return (p.ExitCode, (stdout.Result + stderr.Result).Trim());
        }
        catch (Exception e)
        {
            return (1, e.Message);
        }
    }

    public static bool IsAdmin()
    {
        if (!AppInfo.IsWindows) return false;
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
