namespace OverTool.Core.Infrastructure;

/// <summary>Nome, versione e percorsi dei dati dell'applicazione.</summary>
public static class AppInfo
{
    public const string Name = "OverTool";
    public const string Version = "4.0.0";
    public const string RepoUrl = "https://github.com/your-name/OverTool";

    public static readonly bool IsWindows = OperatingSystem.IsWindows();

    /// <summary>Cartella dell'eseguibile.</summary>
    public static string BaseDir { get; } = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>
    /// Dati accanto al programma se esiste "portable.txt" (o un settings.json) e la cartella e' scrivibile,
    /// altrimenti in %APPDATA%\OverTool.
    /// </summary>
    public static string DataDir { get; } = ResolveDataDir();

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string LogDir => Path.Combine(DataDir, "logs");
    public static string ReportDir => Path.Combine(DataDir, "reports");
    public static string ErrorLog => Path.Combine(DataDir, "overtool_error.log");

    private static string ResolveDataDir()
    {
        bool portable = File.Exists(Path.Combine(BaseDir, "portable.txt")) || File.Exists(Path.Combine(BaseDir, "settings.json"));
        if (portable && Writable(BaseDir))
            return BaseDir;
        string root = Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } a
            ? a
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(root, Name);
    }

    private static bool Writable(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            string probe = Path.Combine(path, ".ot_write_test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
