using System.Text.RegularExpressions;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;

namespace OverTool.Core.Hardware;

/// <summary>Un sensore grezzo (Identifier nel formato di LibreHardwareMonitor, es. "/intelcpu/0/temperature/0").</summary>
public sealed record SensorItem(string Identifier, string SensorType, string Name, double? Value);

public sealed class GpuSensors
{
    public double? Temp, Hotspot, MemJunction, Load, Core, Mem, Power, Fan, FanRpm, VramUsed;
}

/// <summary>Sensori raggruppati e riassunti (temperatura CPU, clock, sensori GPU...).</summary>
public sealed class SensorSummary
{
    public List<SensorRow> All { get; } = new();
    public List<(string Name, double Value)> Fans { get; } = new();
    public Dictionary<string, GpuSensors> Gpu { get; } = new();   // "nvidia" | "amd" | "intel"
    public double? CpuTemp, CpuPower, CpuClock, CpuClockMax, MotherboardTemp, DiskTemp;
    public double[]? CoreTemps;
    public string Source { get; set; } = "";
}

/// <summary>Sorgente di sensori hardware (implementata nell'app con LibreHardwareMonitorLib).</summary>
public interface ISensorProvider : IDisposable
{
    string Name { get; }
    /// <summary>Legge tutti i sensori. Null se non disponibile.</summary>
    SensorSummary? Read();
}

public static class SensorParser
{
    private static readonly (string Group, string[] Prefixes)[] Groups =
    {
        ("CPU", new[] { "/intelcpu", "/amdcpu" }),
        ("GPU", new[] { "/gpu-nvidia", "/gpu-amd", "/gpu-intel", "/nvidiagpu", "/atigpu" }),
        ("Memory", new[] { "/ram", "/memory", "/vram" }),
        ("Mainboard", new[] { "/lpc", "/motherboard", "/mainboard", "/ec" }),
        ("Storage", new[] { "/nvme", "/hdd", "/ssd", "/storage" }),
        ("Network", new[] { "/nic" }),
        ("Battery", new[] { "/battery" }),
    };

    public static readonly string[] GroupOrder = Groups.Select(g => g.Group).Append("Other").ToArray();

    private static readonly Dictionary<string, string> Units = new()
    {
        ["temperature"] = " C", ["load"] = " %", ["clock"] = " MHz", ["power"] = " W", ["fan"] = " RPM",
        ["voltage"] = " V", ["control"] = " %", ["level"] = " %", ["data"] = " GB", ["smalldata"] = " MB",
        ["throughput"] = " B/s", ["frequency"] = " Hz", ["current"] = " A", ["noise"] = " dBA",
    };

    private static readonly Regex CoreRe = new(@"core #(\d+)", RegexOptions.Compiled);

    public static string GroupOf(string ident)
    {
        foreach (var (g, prefixes) in Groups)
            if (prefixes.Any(p => ident.StartsWith(p, StringComparison.Ordinal))) return g;
        return "Other";
    }

    public static string Format(string type, double? v)
    {
        if (v is null) return Loc.T("none");
        int dec = type is "voltage" or "current" or "data" ? 2 : type is "temperature" or "power" ? 1 : 0;
        return v.Value.ToString("F" + dec, System.Globalization.CultureInfo.InvariantCulture) + (Units.TryGetValue(type, out var u) ? u : "");
    }

    public static SensorSummary Parse(IEnumerable<SensorItem> items)
    {
        var r = new SensorSummary();
        var cpuT = new List<(string Name, double V)>();
        var coreT = new SortedDictionary<int, double>();
        var clocks = new List<double>();
        var mobo = new List<double>();
        var disk = new List<double>();

        foreach (var s in items)
        {
            string ident = (s.Identifier ?? "").ToLowerInvariant();
            string typ = (s.SensorType ?? "").ToLowerInvariant();
            string name = s.Name ?? "";
            string ln = name.ToLowerInvariant();
            if (s.Value is not double val || double.IsNaN(val)) continue;
            string group = GroupOf(ident);
            r.All.Add(new SensorRow(group, name, typ, val, ident));
            if (typ == "fan") r.Fans.Add((name, val));

            if (group == "CPU")
            {
                if (typ == "temperature" && !ln.Contains("distance"))
                {
                    var m = CoreRe.Match(ln);
                    if (m.Success && !ln.Contains("max") && !ln.Contains("average"))
                        coreT[int.Parse(m.Groups[1].Value) - 1] = val;
                    cpuT.Add((ln, val));
                }
                else if (typ == "power" && ln.Contains("package")) r.CpuPower = val;
                else if (typ == "clock" && ln.Contains("core #")) clocks.Add(val);
                continue;
            }
            if (group == "Mainboard" && typ == "temperature" && val is > 0 and < 150) mobo.Add(val);
            if (group == "Storage" && typ == "temperature" && val is > 0 and < 150) disk.Add(val);

            string? vend = ident.Contains("gpu-amd") || ident.Contains("atigpu") ? "amd"
                : ident.Contains("gpu-nvidia") || ident.Contains("nvidiagpu") ? "nvidia"
                : ident.Contains("gpu-intel") ? "intel" : null;
            if (vend is null) continue;
            if (!r.Gpu.TryGetValue(vend, out var g)) r.Gpu[vend] = g = new GpuSensors();

            switch (typ)
            {
                case "temperature":
                    if (ln.Contains("hot") && ln.Contains("spot")) g.Hotspot = val;
                    else if (ln.Contains("junction") || ln.Contains("memory")) g.MemJunction = val;
                    else if (ln.Contains("core") || g.Temp is null) g.Temp = val;
                    break;
                case "load" when ln.Contains("core"): g.Load = val; break;
                case "clock" when ln.Contains("core"): g.Core = val; break;
                case "clock" when ln.Contains("memory"): g.Mem = val; break;
                case "power" when ln.Contains("package") || ln.Contains("total") || g.Power is null: g.Power = val; break;
                case "fan": g.FanRpm = val; break;
                case "control" when ln.Contains("fan"): g.Fan = val; break;
                case "smalldata" when ln.Contains("memory used"): g.VramUsed = val; break;
                case "data" when ln.Contains("memory used"): g.VramUsed = val * 1024; break;
            }
        }

        if (cpuT.Count > 0)
        {
            var pref = cpuT.Where(x => new[] { "package", "tdie", "tctl", "cpu" }.Any(k => x.Name.Contains(k))).Select(x => x.V).ToList();
            r.CpuTemp = pref.Count > 0 ? pref.Max() : cpuT.Max(x => x.V);
        }
        if (coreT.Count > 0) r.CoreTemps = coreT.Values.ToArray();
        if (clocks.Count > 0) { r.CpuClock = clocks.Average(); r.CpuClockMax = clocks.Max(); }
        if (mobo.Count > 0) r.MotherboardTemp = mobo.Max();
        if (disk.Count > 0) r.DiskTemp = disk.Max();

        r.All.Sort((a, b) =>
        {
            int c = Array.IndexOf(GroupOrder, a.Group).CompareTo(Array.IndexOf(GroupOrder, b.Group));
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Type, b.Type);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        });
        return r;
    }
}
