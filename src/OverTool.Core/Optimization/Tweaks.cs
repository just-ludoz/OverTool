using System.Text.Json;
using Microsoft.Win32;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Optimization;

public enum TweakRisk { Safe, Variable }

/// <summary>Una impostazione di Windows ottimizzabile e reversibile.</summary>
public abstract class Tweak
{
    public string Id { get; protected init; } = "";
    public string Group { get; protected init; } = "";
    public bool NeedsAdmin { get; protected init; }
    public bool NeedsReboot { get; protected init; }
    public bool NeedsLogout { get; protected init; }
    /// <summary>Inclusa nel pulsante "Ottimizza ora".</summary>
    public bool Auto { get; protected init; }
    public TweakRisk Risk { get; protected init; } = TweakRisk.Safe;

    /// <summary>true = ottimizzata, false = no, null = non leggibile.</summary>
    public abstract bool? State();
    /// <summary>Valori originali (serializzabili in JSON).</summary>
    public abstract object? Snapshot();
    /// <summary>"" se riuscita, altrimenti il testo dell'errore.</summary>
    public abstract string Apply();
    /// <summary>snapshot = null: valori predefiniti di Windows.</summary>
    public abstract string Restore(JsonElement? snapshot);
}

public sealed record RegEntry(string Hive, string Path, string Name, RegistryValueKind Kind, object On, object? Off);

/// <summary>Valore di registro salvato in JSON.</summary>
public sealed class RegSnap
{
    public bool Exists { get; set; }
    public string Kind { get; set; } = "";
    public string? Text { get; set; }
    public long? Number { get; set; }
}

public sealed class RegTweak : Tweak
{
    private readonly RegEntry[] _entries;

    public RegTweak(string id, string group, RegEntry[] entries, bool admin = false, bool reboot = false,
                    bool logout = false, bool auto = false, TweakRisk risk = TweakRisk.Safe)
    {
        Id = id; Group = group; _entries = entries;
        NeedsAdmin = admin; NeedsReboot = reboot; NeedsLogout = logout; Auto = auto; Risk = risk;
    }

    private static string Str(object? v) => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";

    public override bool? State()
    {
        if (!AppInfo.IsWindows) return null;
        foreach (var e in _entries)
        {
            var v = Reg.Read(e.Hive, e.Path, e.Name);
            if (!v.Exists || Str(v.Data) != Str(e.On)) return false;
        }
        return true;
    }

    public override object? Snapshot() => _entries.Select(e =>
    {
        var v = Reg.Read(e.Hive, e.Path, e.Name);
        var s = new RegSnap { Exists = v.Exists, Kind = v.Kind.ToString() };
        if (v.Data is int i) s.Number = i;
        else if (v.Data is long l) s.Number = l;
        else if (v.Data is not null) s.Text = Str(v.Data);
        return s;
    }).ToList();

    public override string Apply()
    {
        var errs = new List<string>();
        foreach (var e in _entries)
        {
            try { Reg.Write(e.Hive, e.Path, e.Name, e.On, e.Kind); }
            catch (Exception ex) { errs.Add(Reg.ErrorText(ex)); }
        }
        return string.Join("; ", errs.Distinct());
    }

    public override string Restore(JsonElement? snapshot)
    {
        var snaps = snapshot is { ValueKind: JsonValueKind.Array } el ? el.Deserialize<List<RegSnap>>() : null;
        var errs = new List<string>();
        for (int i = 0; i < _entries.Length; i++)
        {
            var e = _entries[i];
            try
            {
                if (snaps is not null && i < snaps.Count)
                {
                    var s = snaps[i];
                    if (!s.Exists) Reg.Delete(e.Hive, e.Path, e.Name);
                    else
                    {
                        var kind = Enum.TryParse<RegistryValueKind>(s.Kind, out var k) ? k : e.Kind;
                        object data = s.Number is { } n ? (kind == RegistryValueKind.QWord ? n : (object)(int)n) : s.Text ?? "";
                        Reg.Write(e.Hive, e.Path, e.Name, data, kind);
                    }
                }
                else if (e.Off is null) Reg.Delete(e.Hive, e.Path, e.Name);
                else Reg.Write(e.Hive, e.Path, e.Name, e.Off, e.Kind);
            }
            catch (Exception ex) { errs.Add(Reg.ErrorText(ex)); }
        }
        return string.Join("; ", errs.Distinct());
    }
}

public sealed class PowerPlanTweak : Tweak
{
    private readonly List<string> _fast;   // piani ad alte prestazioni creati da OverTool (GUID, salvati in settings)

    public PowerPlanTweak(List<string> fastPlans)
    {
        Id = "power_plan"; Group = "power"; Auto = true;
        _fast = fastPlans;
    }

    private bool IsFast(string guid) => guid is PowerCfg.HighPerformance or PowerCfg.Ultimate || _fast.Contains(guid);

    public override bool? State() => !AppInfo.IsWindows ? null : PowerCfg.Active() is { } g ? IsFast(g) : null;

    public override object? Snapshot() => new Dictionary<string, string?> { ["guid"] = PowerCfg.Active() };

    public override string Apply()
    {
        var err = PowerCfg.SetActive("SCHEME_MIN");
        if (err.Length == 0) return "";
        // su alcuni portatili il piano Prestazioni elevate non esiste: lo si crea copiandolo
        foreach (var src in new[] { PowerCfg.HighPerformance, PowerCfg.Ultimate })
        {
            var guid = PowerCfg.Duplicate(src);
            if (guid.Length == 0) continue;
            var err2 = PowerCfg.SetActive(guid);
            if (err2.Length == 0) { _fast.Add(guid); return ""; }
            err = err2;
        }
        return err;
    }

    public override string Restore(JsonElement? snapshot)
    {
        string guid = PowerCfg.Balanced;
        if (snapshot is { ValueKind: JsonValueKind.Object } el && el.TryGetProperty("guid", out var g) && g.ValueKind == JsonValueKind.String)
            guid = g.GetString() ?? PowerCfg.Balanced;
        var err = PowerCfg.SetActive(guid);
        return err.Length == 0 || guid == PowerCfg.Balanced ? err : PowerCfg.SetActive(PowerCfg.Balanced);
    }
}

/// <summary>Impostazione del piano attivo, solo con alimentazione di rete.</summary>
public sealed class PowercfgTweak : Tweak
{
    private readonly string _sub, _setting;
    private readonly int _on, _off;

    public PowercfgTweak(string id, string sub, string setting, int on, int off, bool auto = true)
    {
        Id = id; Group = "power"; Auto = auto;
        _sub = sub; _setting = setting; _on = on; _off = off;
    }

    public override bool? State() => !AppInfo.IsWindows ? null : PowerCfg.GetAc(_sub, _setting) is { } v ? v == _on : null;

    public override object? Snapshot() => new Dictionary<string, int?> { ["ac"] = PowerCfg.GetAc(_sub, _setting) };

    public override string Apply() => PowerCfg.SetAc(_sub, _setting, _on);

    public override string Restore(JsonElement? snapshot)
    {
        int v = _off;
        if (snapshot is { ValueKind: JsonValueKind.Object } el && el.TryGetProperty("ac", out var a) && a.ValueKind == JsonValueKind.Number)
            v = a.GetInt32();
        return PowerCfg.SetAc(_sub, _setting, v);
    }
}

public static class TweakCatalog
{
    private const RegistryValueKind D = RegistryValueKind.DWord;
    private const RegistryValueKind S = RegistryValueKind.String;

    public static List<Tweak> Build(List<string> fastPlans) => new()
    {
        new PowerPlanTweak(fastPlans),
        new PowercfgTweak("usb_suspend", "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0, 1),
        new PowercfgTweak("pcie_aspm", "501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, 1),
        new PowercfgTweak("disk_sleep", "0012ee47-9041-4b5d-9b77-535fba8b1442", "6738e2c4-e8a5-4a42-b16a-e040e769756e", 0, 1200),
        new RegTweak("power_throttle", "power",
            new[] { new RegEntry("HKLM", @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", D, 1, null) },
            admin: true, risk: TweakRisk.Variable),
        new RegTweak("game_mode", "gaming", new[]
        {
            new RegEntry("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", D, 1, null),
            new RegEntry("HKCU", @"Software\Microsoft\GameBar", "AllowAutoGameMode", D, 1, null),
        }, auto: true),
        new RegTweak("game_dvr", "gaming", new[]
        {
            new RegEntry("HKCU", @"System\GameConfigStore", "GameDVR_Enabled", D, 0, null),
            new RegEntry("HKCU", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", D, 0, null),
        }, auto: true),
        new RegTweak("hags", "gaming",
            new[] { new RegEntry("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", D, 2, null) },
            admin: true, reboot: true, risk: TweakRisk.Variable),
        new RegTweak("mouse_accel", "visual", new[]
        {
            new RegEntry("HKCU", @"Control Panel\Mouse", "MouseSpeed", S, "0", "1"),
            new RegEntry("HKCU", @"Control Panel\Mouse", "MouseThreshold1", S, "0", "6"),
            new RegEntry("HKCU", @"Control Panel\Mouse", "MouseThreshold2", S, "0", "10"),
        }, logout: true),
        new RegTweak("transparency", "visual",
            new[] { new RegEntry("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", D, 0, 1) }),
        new RegTweak("animations", "visual", new[]
        {
            new RegEntry("HKCU", @"Control Panel\Desktop\WindowMetrics", "MinAnimate", S, "0", "1"),
            new RegEntry("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", D, 0, 1),
        }, logout: true),
    };
}
