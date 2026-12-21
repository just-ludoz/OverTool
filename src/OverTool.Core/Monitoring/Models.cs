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

/// <summary>Minimo / massimo / media di ogni grandezza dall'avvio (o dall'ultimo azzeramento).</summary>
public sealed class StatsTracker
{
    private readonly Dictionary<string, (double Min, double Max, double Sum, long N)> _d = new();
    private readonly object _gate = new();

    public void Add(string key, double? v)
    {
        if (v is null) return;
        lock (_gate)
        {
            _d[key] = _d.TryGetValue(key, out var e)
                ? (Math.Min(e.Min, v.Value), Math.Max(e.Max, v.Value), e.Sum + v.Value, e.N + 1)
                : (v.Value, v.Value, v.Value, 1);
        }
    }

    public Dictionary<string, StatRange> Export()
    {
        lock (_gate)
            return _d.ToDictionary(kv => kv.Key, kv => new StatRange(kv.Value.Min, kv.Value.Max, kv.Value.Sum / kv.Value.N));
    }

    public void Reset()
    {
        lock (_gate) _d.Clear();
    }
}
