using Microsoft.Win32;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Optimization;

/// <summary>
/// Avvio con Windows. Con i permessi di amministratore usa un'attivita' pianificata "con i privilegi piu' elevati"
/// (cosi' OverTool parte gia' elevato senza finestra UAC); altrimenti la chiave Run dell'utente.
/// </summary>
public static class Autostart
{
    private const string TaskName = "OverTool";

    public static bool Enabled() =>
        AppInfo.IsWindows && (Reg.Read("HKCU", Reg.RunKey, AppInfo.Name).Exists || TaskExists());

    private static bool TaskExists() => Sys.Run("schtasks", new[] { "/query", "/tn", TaskName }, 8000).Code == 0;

    public static string Set(bool on, bool minimized = false)
    {
        if (!AppInfo.IsWindows) return "";
        string exe = Environment.ProcessPath ?? "";
        string cmd = $"\"{exe}\"" + (minimized ? " --minimized" : "");
        try
        {
            if (!on)
            {
                Reg.Delete("HKCU", Reg.RunKey, AppInfo.Name);
                if (TaskExists())
                {
                    var (rc, o) = Sys.Run("schtasks", new[] { "/delete", "/tn", TaskName, "/f" }, 10000);
                    if (rc != 0) return o;
                }
                return "";
            }
            if (exe.Length == 0) return "exe path unknown";
            if (Sys.IsAdmin())
            {
                var (rc, o) = Sys.Run("schtasks", new[]
                {
                    "/create", "/tn", TaskName, "/tr", cmd, "/sc", "onlogon", "/rl", "highest", "/f",
                }, 10000);
                if (rc == 0)
                {
                    Reg.Delete("HKCU", Reg.RunKey, AppInfo.Name);
                    return "";
                }
                Logger.Write("schtasks: " + o);
            }
            Reg.Write("HKCU", Reg.RunKey, AppInfo.Name, cmd, RegistryValueKind.String);
            return "";
        }
        catch (Exception e) { return Reg.ErrorText(e); }
    }
}
