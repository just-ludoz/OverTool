namespace OverTool.Core.Infrastructure;

/// <summary>Registra gli errori in overtool_error.log (l'app non ha una console).</summary>
public static class Logger
{
    private static readonly object Gate = new();

    public static void Error(Exception ex, string? context = null) =>
        Write((context is null ? "" : context + "\n") + ex);

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppInfo.DataDir);
                var info = new FileInfo(AppInfo.ErrorLog);
                if (info.Exists && info.Length > 512 * 1024)   // evita file giganti
                    info.Delete();
                File.AppendAllText(AppInfo.ErrorLog,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {AppInfo.Version}\n{text}\n\n");
            }
        }
        catch (Exception)
        {
            // il log non deve mai far cadere l'applicazione
        }
    }
}
