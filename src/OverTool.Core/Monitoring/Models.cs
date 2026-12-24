namespace OverTool.Core.Monitoring;

public readonly record struct StatRange(double Min, double Max, double Avg);

public sealed record SensorRow(string Group, string Name, string Type, double Value, string Id);

public sealed class CpuData
{
    public string Name { get; init; } = "CPU";
    public double Pct { get; init; }
    public double[] Cores { get; init; } = Array.Empty<double>();
    public double? Freq { get; init; }
    public double? FreqMax { get; init; }
    public int Physical { get; init; }
    public int Logical { get; init; }
    public double? Temp { get; init; }
    public double? Power { get; init; }
    public double[]? CoreTemps { get; init; }
    public double Uptime { get; init; }
    public int Procs { get; init; }
}

public sealed class RamData
{
    public double Pct { get; init; }
    public double Used { get; init; }
    public double Total { get; init; }
    public double Avail { get; init; }
    public double SwapPct { get; init; }
    public double SwapUsed { get; init; }
    public double SwapTotal { get; init; }
}

public sealed class DiskData
{
    public string Mount { get; init; } = "";
    public double Used { get; init; }
    public double Total { get; init; }
    public double Pct { get; init; }
}

public sealed class IoData
{
    public double Read { get; init; }
    public double Write { get; init; }
    public double Down { get; init; }
    public double Up { get; init; }
    public double Sent { get; init; }
    public double Received { get; init; }
}

public sealed class GpuData
{
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "other";
    public double? Temp { get; set; }
    public double? Util { get; set; }
    public double? Core { get; set; }
    public double? Mem { get; set; }
    public double? Power { get; set; }
    public double? Limit { get; set; }
    public double? VramUsed { get; set; }
    public double? VramTotal { get; set; }
    public double? Fan { get; set; }
    public double? FanRpm { get; set; }
    public double? Hotspot { get; set; }
    public double? MemJunction { get; set; }
    public string? Driver { get; set; }
    public Dictionary<string, double>? Engines { get; set; }
}

public sealed class FpsData
{
    public bool Active { get; init; }
    public string Error { get; init; } = "";
    public string? Process { get; init; }
    public double? Fps { get; init; }
    public double? Average { get; init; }
    public double? Low1 { get; init; }
    public double? FrameTime { get; init; }
}

public sealed class BatteryData
{
    public double Pct { get; init; }
    public bool Plugged { get; init; }
}

public sealed class ProcessUsage
{
    public IReadOnlyList<(string Name, double Value)> Cpu { get; init; } = Array.Empty<(string, double)>();
    public IReadOnlyList<(string Name, double Value)> Memory { get; init; } = Array.Empty<(string, double)>();
}

public sealed class SensorData
{
    public IReadOnlyList<SensorRow> All { get; init; } = Array.Empty<SensorRow>();
    public IReadOnlyList<(string Name, double Value)> Fans { get; init; } = Array.Empty<(string, double)>();
    public double? MotherboardTemp { get; init; }
    public double? DiskTemp { get; init; }
    public string? Source { get; init; }
}

/// <summary>Fotografia completa dello stato del PC a un dato istante.</summary>
public sealed class Snapshot
{
    public DateTime Time { get; init; } = DateTime.Now;
    public CpuData Cpu { get; init; } = new();
    public RamData Ram { get; init; } = new();
    public IoData Io { get; init; } = new();
    public IReadOnlyList<DiskData> Disks { get; init; } = Array.Empty<DiskData>();
    public ProcessUsage Procs { get; init; } = new();
    public BatteryData? Battery { get; init; }
    public IReadOnlyList<GpuData> Gpus { get; init; } = Array.Empty<GpuData>();
    public FpsData Fps { get; init; } = new();
    public string? Foreground { get; init; }
    public SensorData Sensors { get; init; } = new();
    public IReadOnlyDictionary<string, StatRange> Stats { get; init; } = new Dictionary<string, StatRange>();
}

/// <summary>Snapshot piu' storico per i grafici (ultimi N campioni).</summary>
public sealed class MonitorState
{
    public static readonly MonitorState Empty = new(null, new Dictionary<string, double[]>());
    public Snapshot? Snapshot { get; }
    public IReadOnlyDictionary<string, double[]> History { get; }
    public MonitorState(Snapshot? snapshot, IReadOnlyDictionary<string, double[]> history)
    {
        Snapshot = snapshot;
        History = history;
    }

    public double[] Series(string key) => History.TryGetValue(key, out var v) ? v : Array.Empty<double>();
}

/// <summary>
/// Minimo / massimo / media di ogni grandezza dall'avvio (o dall'ultimo azzeramento).
/// I sensori (chiavi "s:") sono in una tabella a parte: si esportano solo quando la pagina Sensori e' aperta.
/// </summary>
public sealed class StatsTracker
{
    private readonly Dictionary<string, (double Min, double Max, double Sum, long N)> _core = new();
    private readonly Dictionary<string, (double Min, double Max, double Sum, long N)> _sens = new();
    private readonly object _gate = new();

    private static void Upd(Dictionary<string, (double Min, double Max, double Sum, long N)> d, string key, double v)
    {
        d[key] = d.TryGetValue(key, out var e)
            ? (Math.Min(e.Min, v), Math.Max(e.Max, v), e.Sum + v, e.N + 1)
            : (v, v, v, 1);
    }

    public void Add(string key, double? v)
    {
        if (v is null) return;
        lock (_gate) Upd(key.StartsWith("s:", StringComparison.Ordinal) ? _sens : _core, key, v.Value);
    }

    /// <summary>Aggiunge molti valori con un solo blocco di lock.</summary>
    public void AddMany(IEnumerable<(string Key, double Value)> items)
    {
        lock (_gate)
            foreach (var (k, v) in items)
                Upd(k.StartsWith("s:", StringComparison.Ordinal) ? _sens : _core, k, v);
    }

    public Dictionary<string, StatRange> Export(bool includeSensors = true)
    {
        lock (_gate)
        {
            var res = new Dictionary<string, StatRange>(_core.Count + (includeSensors ? _sens.Count : 0));
            foreach (var kv in _core) res[kv.Key] = new StatRange(kv.Value.Min, kv.Value.Max, kv.Value.Sum / kv.Value.N);
            if (includeSensors)
                foreach (var kv in _sens) res[kv.Key] = new StatRange(kv.Value.Min, kv.Value.Max, kv.Value.Sum / kv.Value.N);
            return res;
        }
    }

    public void Reset()
    {
        lock (_gate) { _core.Clear(); _sens.Clear(); }
    }
}
