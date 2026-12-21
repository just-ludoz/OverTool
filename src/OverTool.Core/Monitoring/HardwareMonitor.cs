using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Monitoring;

/// <summary>
/// Raccoglie le misure del PC in un thread in background e pubblica un <see cref="MonitorState"/>
/// (ultima fotografia + storico per i grafici) letto dall'interfaccia.
/// </summary>
public sealed class HardwareMonitor : IDisposable
{
    public const int HistoryLength = 120;

    private static readonly Regex VirtualGpu = new(@"basic display|remote|virtual|indirect|parsec", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly Dictionary<string, Queue<double>> _hist = new();
    private readonly ISensorProvider? _sensorProvider;
    private readonly NvmlTuner _nvml = new();
    private volatile bool _running = true;
    private volatile MonitorState _state = MonitorState.Empty;
    private volatile SensorSummary? _sensors;
    private volatile Dictionary<string, AdapterUsage> _adapters = new();
    private GpuCounters? _gpuCounters;
    private PdhQuery? _ioQuery;
    private IntPtr _diskRead, _diskWrite;
    private double _lastSent = -1, _lastRecv = -1;
    private DateTime _lastNet;
    private List<DiskData> _disks = new();
    private ProcessUsage _procs = new();
    private int _procCount;
    private string _cpuName = "CPU";
    private int _physical = 1;
    private double? _baseMhz;
    private List<string> _gpuNames = new();
    private Dictionary<string, long> _vram = new();
    private Thread? _main;

    public HardwareMonitor(ISensorProvider? sensorProvider = null)
    {
        _sensorProvider = sensorProvider;
        Fps = new FpsMonitor();
    }

    public FpsMonitor Fps { get; }
    public StatsTracker Stats { get; } = new();

    /// <summary>Secondi tra due letture (0.5 - 5).</summary>
    public double Interval { get; set; } = 1.0;

    public MonitorState State => _state;

    public NvmlTuner NvidiaReader => _nvml;

    public void Start()
    {
        _main = new Thread(Run) { IsBackground = true, Name = "OverTool.Monitor" };
        _main.Start();
    }

    private void Run()
    {
        try
        {
            _cpuName = SystemInfo.CpuName();
            _gpuNames = SystemInfo.GpuNames();
            _vram = SystemInfo.VramRegistry();
            _physical = NativeSystem.PhysicalCores();
            _baseMhz = SystemInfo.CpuBaseMhz();
            if (AppInfo.IsWindows) _nvml.Load();
            InitCounters();
        }
        catch (Exception e)
        {
            Logger.Error(e, "monitor init");
        }

        new Thread(SensorLoop) { IsBackground = true, Name = "OverTool.Sensors" }.Start();
        new Thread(GpuCounterLoop) { IsBackground = true, Name = "OverTool.GpuCounters" }.Start();

        NativeSystem.CpuPerCore();   // primo campione di riferimento
        int n = 0;
        while (_running)
        {
            var t0 = DateTime.UtcNow;
            try { Collect(n); }
            catch (Exception e) { Logger.Error(e, "monitor collect"); }
            n++;
            double wait = Math.Max(0.1, Interval - (DateTime.UtcNow - t0).TotalSeconds);
            Thread.Sleep(TimeSpan.FromSeconds(wait));
        }
    }

    private void InitCounters()
    {
        if (!AppInfo.IsWindows) return;
        try
        {
            _ioQuery = new PdhQuery();
            _diskRead = _ioQuery.Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
            _diskWrite = _ioQuery.Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
            _ioQuery.Collect();
        }
        catch (Exception e)
        {
            Logger.Error(e, "disk counters");
            _ioQuery?.Dispose();
            _ioQuery = null;
        }
    }

    // ---------------------------------------------------------------- thread secondari
    private void SensorLoop()
    {
        while (_running)
        {
            SensorSummary? s = null;
            try { s = _sensorProvider?.Read(); }
            catch (Exception e) { Logger.Error(e, "sensors"); }
            if (s is not null && s.All.Count > 0)
            {
                s.Source = "lhm";
                foreach (var row in s.All)
                    if (row.Type != "temperature" || row.Value > 0)
                        Stats.Add("s:" + row.Id, row.Value);
            }
            else s = null;
            _sensors = s;
            Thread.Sleep(3000);
        }
    }

    private void GpuCounterLoop()
    {
        if (!AppInfo.IsWindows) return;
        try { _gpuCounters = new GpuCounters(); }
        catch (Exception e) { Logger.Error(e, "gpu counters"); return; }
        while (_running)
        {
            try
            {
                var a = _gpuCounters.Read();
                if (a is not null) _adapters = a;
            }
            catch (Exception e) { Logger.Error(e, "gpu counters read"); }
            Thread.Sleep(1500);
        }
    }

    // ---------------------------------------------------------------- GPU
    private GpuData Generic(string name, string vendor, string? luid)
    {
        _adapters.TryGetValue(luid ?? "", out var a);
        GpuSensors s = _sensors is { } sn && sn.Gpu.TryGetValue(vendor, out var gs) ? gs : new GpuSensors();
        _vram.TryGetValue(name, out long vt);
        return new GpuData
        {
            Name = name, Vendor = vendor, Temp = s.Temp,
            Util = a is not null ? a.Util : s.Load,
            Core = s.Core, Mem = s.Mem, Power = s.Power,
            VramUsed = a is not null ? a.Vram / 1048576.0 : s.VramUsed,
            VramTotal = vt > 0 ? vt / 1048576.0 : null,
            Fan = s.Fan, FanRpm = s.FanRpm, Hotspot = s.Hotspot, MemJunction = s.MemJunction,
            Engines = a?.Engines,
        };
    }

    private List<GpuData> BuildGpus()
    {
        var adapters = _adapters;
        var gpus = new List<GpuData>();
        var used = new HashSet<string>();
        var nv = _nvml.ReadMetrics();
        var names = _gpuNames.Where(n => !VirtualGpu.IsMatch(n)).ToList();
        if (nv is not null)
        {
            if (_sensors is { } sn && sn.Gpu.TryGetValue("nvidia", out var s))
            {
                nv.Hotspot = s.Hotspot;
                nv.MemJunction = s.MemJunction;
                nv.FanRpm ??= s.FanRpm;
            }
            var luid = GpuCounters.MatchNvidia(adapters, nv.VramUsed);
            if (luid is not null)
            {
                used.Add(luid);
                nv.Engines = adapters[luid].Engines;
            }
            gpus.Add(nv);
        }
        var others = names.Where(n => nv is null || SystemInfo.VendorOf(n) != "nvidia")
                          .OrderByDescending(n => _vram.GetValueOrDefault(n))
                          .Select(n => (Name: n, Vendor: SystemInfo.VendorOf(n)));
        foreach (var (name, vendor) in others)
        {
            var luid = GpuCounters.PickUnused(adapters, used);
            if (luid is not null) used.Add(luid);
            gpus.Add(Generic(name, vendor, luid));
        }
        return gpus.Take(2).ToList();
    }

    // ---------------------------------------------------------------- ciclo principale
    private void Collect(int n)
    {
        var now = DateTime.Now;
        var cores = NativeSystem.CpuPerCore();
        double pct = cores.Length > 0 ? cores.Average() : 0;
        var sn = _sensors;
        var ram = NativeSystem.Memory();

        double? freq = sn?.CpuClock ?? _baseMhz;
        var cpu = new CpuData
        {
            Name = _cpuName, Pct = pct, Cores = cores, Freq = freq,
            FreqMax = sn?.CpuClockMax ?? _baseMhz,
            Physical = _physical, Logical = Environment.ProcessorCount,
            Temp = sn?.CpuTemp, Power = sn?.CpuPower, CoreTemps = sn?.CoreTemps,
            Uptime = Environment.TickCount64 / 1000.0, Procs = _procCount,
        };

        // I/O disco (contatori PDH) e rete (differenza tra due letture)
        double dr = 0, dw = 0, dn = 0, up = 0;
        if (_ioQuery is not null && _ioQuery.Collect())
        {
            dr = _ioQuery.Value(_diskRead) ?? 0;
            dw = _ioQuery.Value(_diskWrite) ?? 0;
        }
        var (sent, recv) = NativeSystem.NetworkBytes();
        if (_lastSent >= 0)
        {
            double dt = Math.Max((DateTime.UtcNow - _lastNet).TotalSeconds, 0.001);
            dn = Math.Max(0, (recv - _lastRecv) / dt);
            up = Math.Max(0, (sent - _lastSent) / dt);
        }
        _lastSent = sent; _lastRecv = recv; _lastNet = DateTime.UtcNow;
        var io = new IoData { Read = dr, Write = dw, Down = dn, Up = up, Sent = sent, Received = recv };

        if (n % 5 == 0) _disks = NativeSystem.Disks();
        if (n % 3 == 0)
        {
            (_procCount, _procs) = NativeSystem.Processes();
        }

        var gpus = BuildGpus();
        string? fg = NativeSystem.ForegroundProcess();
        var fps = Fps.Stats(fg);

        // min / max / media
        Stats.Add("cpu_load", pct);
        Stats.Add("ram", ram.Pct);
        if (cpu.Temp is > 0) Stats.Add("cpu_temp", cpu.Temp);
        if (cpu.Power is > 0) Stats.Add("cpu_power", cpu.Power);
        for (int i = 0; i < gpus.Count; i++)
        {
            var g = gpus[i];
            Stats.Add($"g{i}_util", g.Util);
            if (g.Temp is > 0) Stats.Add($"g{i}_temp", g.Temp);
            if (g.Hotspot is > 0) Stats.Add($"g{i}_hotspot", g.Hotspot);
            if (g.MemJunction is > 0) Stats.Add($"g{i}_memjunc", g.MemJunction);
            if (g.Power is > 0) Stats.Add($"g{i}_power", g.Power);
        }

        // storico per i grafici
        Push("cpu", pct); Push("ram", ram.Pct);
        Push("cpu_temp", cpu.Temp ?? 0); Push("freq", cpu.Freq ?? 0);
        for (int i = 0; i < 2; i++)
        {
            var g = i < gpus.Count ? gpus[i] : null;
            Push($"g{i}_util", g?.Util ?? 0);
            Push($"g{i}_temp", g?.Temp ?? 0);
            Push($"g{i}_hot", g?.Hotspot ?? 0);
            Push($"g{i}_vram", g is { VramTotal: > 0, VramUsed: not null } ? 100 * g.VramUsed.Value / g.VramTotal.Value : 0);
        }
        Push("fps", fps.Fps ?? 0); Push("ft", fps.FrameTime ?? 0);
        Push("disk_r", dr / 1e6); Push("disk_w", dw / 1e6);
        Push("net_dn", dn / 1e6); Push("net_up", up / 1e6);

        var snap = new Snapshot
        {
            Time = now, Cpu = cpu, Ram = ram, Io = io, Disks = _disks, Procs = _procs,
            Battery = NativeSystem.Battery(), Gpus = gpus, Fps = fps, Foreground = fg,
            Sensors = new SensorData
            {
                All = sn?.All ?? new List<SensorRow>(),
                Fans = sn?.Fans ?? new List<(string, double)>(),
                MotherboardTemp = sn?.MotherboardTemp, DiskTemp = sn?.DiskTemp, Source = sn?.Source,
            },
            Stats = Stats.Export(),
        };
        Record(snap);
        _state = new MonitorState(snap, _hist.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()));
    }

    private void Push(string key, double v)
    {
        if (!_hist.TryGetValue(key, out var q)) _hist[key] = q = new Queue<double>(HistoryLength + 1);
        q.Enqueue(double.IsFinite(v) ? v : 0);
        while (q.Count > HistoryLength) q.Dequeue();
    }

    // ---------------------------------------------------------------- registrazione CSV
    private readonly object _recLock = new();
    private StreamWriter? _rec;

    public bool Recording => _rec is not null;
    public string RecordPath { get; private set; } = "";

    public void StartRecording()
    {
        Directory.CreateDirectory(AppInfo.LogDir);
        RecordPath = Path.Combine(AppInfo.LogDir, $"OverTool_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        lock (_recLock)
        {
            _rec = new StreamWriter(RecordPath, false, new UTF8Encoding(false));
            _rec.WriteLine("time,cpu_pct,cpu_temp_c,cpu_freq_mhz,cpu_power_w,ram_pct,ram_used_gb,gpu_name," +
                           "gpu_util_pct,gpu_temp_c,gpu_hotspot_c,gpu_power_w,gpu_fan_pct,vram_used_mb,fps");
        }
    }

    public string StopRecording()
    {
        lock (_recLock)
        {
            _rec?.Dispose();
            _rec = null;
        }
        return RecordPath;
    }

    private static string Cell(object? v) => v switch
    {
        null => "",
        double d => d.ToString("0.##", CultureInfo.InvariantCulture),
        string s => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s,
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    private void Record(Snapshot d)
    {
        lock (_recLock)
        {
            if (_rec is null) return;
            var g = d.Gpus.FirstOrDefault();
            object?[] row =
            {
                d.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), Math.Round(d.Cpu.Pct, 1), d.Cpu.Temp,
                d.Cpu.Freq, d.Cpu.Power, Math.Round(d.Ram.Pct, 1), Math.Round(d.Ram.Used / Math.Pow(2, 30), 2), g?.Name,
                g?.Util, g?.Temp, g?.Hotspot, g?.Power, g?.Fan, g?.VramUsed, d.Fps.Fps,
            };
            _rec.WriteLine(string.Join(",", row.Select(Cell)));
            _rec.Flush();
        }
    }

    public void Dispose()
    {
        _running = false;
        Fps.Stop();
        StopRecording();
        _gpuCounters?.Dispose();
        _ioQuery?.Dispose();
        _sensorProvider?.Dispose();
    }
}
