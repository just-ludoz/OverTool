using System.Text.Json;
using System.Text.Json.Serialization;

namespace OverTool.Core.Infrastructure;

public sealed class CurvePoint
{
    public int Temp { get; set; }
    public int Pct { get; set; }
    public CurvePoint() { }
    public CurvePoint(int temp, int pct) { Temp = temp; Pct = pct; }
}

/// <summary>Impostazioni di overclock / ventole (anche usate come profilo).</summary>
public sealed class OcProfile
{
    public int? Power { get; set; }
    public int Core { get; set; }
    public int Mem { get; set; }
    public string FanMode { get; set; } = "auto";   // auto | manual | curve
    public int FanManual { get; set; } = 50;
    public List<CurvePoint> Curve { get; set; } = new();
    public int CpuMax { get; set; } = 100;
    public bool ResetExit { get; set; } = true;
}

public sealed class OcSettings
{
    public OcProfile Last { get; set; } = new();
    public Dictionary<string, OcProfile> Profiles { get; set; } = new();
}

public sealed class OverlaySettings
{
    public int Alpha { get; set; } = 85;
    public bool Fps { get; set; } = true;
    public bool Cpu { get; set; } = true;
    public bool Gpu { get; set; } = true;
    public bool Ram { get; set; } = true;
    public double? X { get; set; }
    public double? Y { get; set; }
}

public sealed class UiSettings
{
    public double Interval { get; set; } = 1.0;
    public int CpuWarn { get; set; } = 90;
    public int GpuWarn { get; set; } = 85;
    public int GpuCrit { get; set; } = 92;
    public bool Beep { get; set; }
    /// <summary>Usa i sensori hardware integrati (LibreHardwareMonitor). Richiede l'avvio come amministratore.</summary>
    public bool UseSensors { get; set; } = true;
    /// <summary>Con la finestra ridotta a icona OverTool rallenta le misure e libera memoria.</summary>
    public bool EcoBackground { get; set; } = true;
    /// <summary>Misure meno frequenti anche con la finestra aperta (per PC datati).</summary>
    public bool LightMode { get; set; }
    public bool StartMinimized { get; set; }
    public OverlaySettings Overlay { get; set; } = new();
}

public sealed class OptSettings
{
    /// <summary>Valori originali salvati prima di ogni modifica, per "Ripristina originali".</summary>
    public Dictionary<string, JsonElement> Backup { get; set; } = new();
    public List<string> FastPlans { get; set; } = new();
}

/// <summary>Assistente AI: l'analisi locale e' sempre attiva; la chat con Claude e' facoltativa e usa la tua chiave API.</summary>
public sealed class AiSettings
{
    /// <summary>Consenso all'invio del riepilogo hardware a Anthropic (chiesto al primo utilizzo).</summary>
    public bool Consent { get; set; }
    /// <summary>Chiave API cifrata con DPAPI (solo questo utente Windows puo' leggerla).</summary>
    public string? KeyProtected { get; set; }
    public string Model { get; set; } = "claude-haiku-5-5";
    public bool SendProcessNames { get; set; } = true;
}

public sealed class WindowBounds
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

public sealed class AppSettings
{
    public string? Lang { get; set; }
    public string? LastPage { get; set; }
    public WindowBounds? Window { get; set; }
    public UiSettings Ui { get; set; } = new();
    public OcSettings Oc { get; set; } = new();
    public OptSettings Opt { get; set; } = new();
    public AiSettings Ai { get; set; } = new();
}

/// <summary>Lettura / scrittura atomica di settings.json.</summary>
public static class SettingsStore
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppInfo.SettingsFile))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppInfo.SettingsFile), Json);
                if (s is not null) return Normalize(s);
            }
        }
        catch (Exception e)
        {
            Logger.Error(e, "settings load");
        }
        return new AppSettings();
    }

    public static void Save(AppSettings s)
    {
        lock (Gate)
        {
            string tmp = AppInfo.SettingsFile + ".tmp";
            try
            {
                Directory.CreateDirectory(AppInfo.DataDir);
                File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
                File.Move(tmp, AppInfo.SettingsFile, overwrite: true);   // scrittura atomica
            }
            catch (Exception e)
            {
                Logger.Error(e, "settings save");
            }
        }
    }

    private static AppSettings Normalize(AppSettings s)
    {
        s.Ui ??= new UiSettings();
        s.Ui.Overlay ??= new OverlaySettings();
        s.Oc ??= new OcSettings();
        s.Oc.Last ??= new OcProfile();
        s.Oc.Profiles ??= new();
        s.Opt ??= new OptSettings();
        s.Opt.Backup ??= new();
        s.Opt.FastPlans ??= new();
        s.Ai ??= new AiSettings();
        if (string.IsNullOrWhiteSpace(s.Ai.Model)) s.Ai.Model = "claude-haiku-5-5";
        s.Ui.Interval = Num.Clamp(s.Ui.Interval, 0.5, 5.0);
        return s;
    }
}
