using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Hardware;

/// <summary>Wrapper minimo di pdh.dll (contatori prestazioni Windows con nomi inglesi, in qualsiasi lingua).</summary>
public sealed class PdhQuery : IDisposable
{
    private const uint MoreData = 0x800007D2;
    private const uint FmtDouble = 0x200;

    [StructLayout(LayoutKind.Sequential)] private struct Fmt { public uint Status; public double Value; }
    [StructLayout(LayoutKind.Sequential)] private struct Item { public IntPtr Name; public Fmt Value; }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out Fmt value);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);

    private IntPtr _q;

    public PdhQuery()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _q) != 0) throw new InvalidOperationException("PdhOpenQuery");
    }

    public IntPtr Add(string path)
    {
        if (PdhAddEnglishCounterW(_q, path, IntPtr.Zero, out var h) != 0)
            throw new InvalidOperationException("counter not available: " + path);
        return h;
    }

    public bool Collect() => PdhCollectQueryData(_q) == 0;

    public double? Value(IntPtr counter)
    {
        if (PdhGetFormattedCounterValue(counter, FmtDouble, out _, out var v) != 0) return null;
        return v.Status <= 1 ? v.Value : null;
    }

    public List<(string Name, double Value)> Array(IntPtr counter)
    {
        var res = new List<(string, double)>();
        uint size = 0, count = 0;
        if (PdhGetFormattedCounterArrayW(counter, FmtDouble, ref size, out count, IntPtr.Zero) != MoreData || size == 0)
            return res;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, FmtDouble, ref size, out count, buf) != 0) return res;
            int stride = Marshal.SizeOf<Item>();
            for (int i = 0; i < count; i++)
            {
                var it = Marshal.PtrToStructure<Item>(buf + i * stride);
                if (it.Value.Status <= 1)
                    res.Add((Marshal.PtrToStringUni(it.Name) ?? "", it.Value.Value));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
        return res;
    }

    public void Dispose()
    {
        if (_q == IntPtr.Zero) return;
        PdhCloseQuery(_q);
        _q = IntPtr.Zero;
    }
}

/// <summary>Utilizzo e VRAM di un adattatore grafico (da contatori "GPU Engine" / "GPU Adapter Memory").</summary>
public sealed class AdapterUsage
{
    public double Util { get; set; }
    public double Vram { get; set; }   // byte
    public Dictionary<string, double> Engines { get; set; } = new();
}

/// <summary>Contatori GPU di Windows (valgono per NVIDIA, AMD e Intel).</summary>
public sealed class GpuCounters : IDisposable
{
    private static readonly Regex LuidRe = new(@"luid_(0x[0-9a-fA-F]+_0x[0-9a-fA-F]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex EngRe = new(@"engtype_([A-Za-z0-9]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly PdhQuery _q = new();
    private readonly IntPtr _engine, _memory;
    private int _empty;

    public GpuCounters()
    {
        try
        {
            _engine = _q.Add(@"\GPU Engine(*)\Utilization Percentage");
            _memory = _q.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
            _q.Collect();
        }
        catch (Exception)
        {
            _q.Dispose();
            throw;
        }
    }

    /// <summary>Null finche' i contatori "a tasso" non hanno campioni validi.</summary>
    public Dictionary<string, AdapterUsage>? Read()
    {
        if (!_q.Collect()) return null;
        var r = Build(_q.Array(_engine), _q.Array(_memory));
        _empty = r.Count > 0 ? 0 : _empty + 1;
        return r.Count > 0 || _empty >= 6 ? r : null;
    }

    public static Dictionary<string, AdapterUsage> Build(IEnumerable<(string Name, double Value)> engines, IEnumerable<(string Name, double Value)> memory)
    {
        var eng = new Dictionary<string, Dictionary<string, double>>();
        foreach (var (name, util) in engines)
        {
            var a = LuidRe.Match(name);
            var b = EngRe.Match(name);
            if (!a.Success || !b.Success) continue;
            string luid = a.Groups[1].Value.ToLowerInvariant();
            string k = b.Groups[1].Value.ToLowerInvariant();
            if (!eng.TryGetValue(luid, out var slot)) eng[luid] = slot = new();
            slot[k] = slot.GetValueOrDefault(k) + util;
        }
        var ad = new Dictionary<string, AdapterUsage>();
        foreach (var (luid, v) in eng)
            ad[luid] = new AdapterUsage
            {
                Util = Math.Min(100, v.Values.DefaultIfEmpty(0).Max()),
                Engines = v.ToDictionary(x => x.Key, x => Math.Min(100, x.Value)),
            };
        foreach (var (name, used) in memory)
        {
            var a = LuidRe.Match(name);
            if (!a.Success) continue;
            string luid = a.Groups[1].Value.ToLowerInvariant();
            if (!ad.TryGetValue(luid, out var u)) ad[luid] = u = new AdapterUsage();
            u.Vram = used;
        }
        return ad;
    }

    /// <summary>Adattatore piu' simile alla GPU NVIDIA (VRAM usata piu' vicina).</summary>
    public static string? MatchNvidia(Dictionary<string, AdapterUsage> adapters, double? usedMb)
    {
        if (adapters.Count == 0) return null;
        if (usedMb is null)
            return adapters.OrderByDescending(kv => kv.Value.Vram).ThenByDescending(kv => kv.Value.Util).First().Key;
        return adapters.OrderBy(kv => Math.Abs(kv.Value.Vram / 1048576 - usedMb.Value)).First().Key;
    }

    public static string? PickUnused(Dictionary<string, AdapterUsage> adapters, ISet<string> used) =>
        adapters.Where(kv => !used.Contains(kv.Key))
                .OrderByDescending(kv => kv.Value.Vram).ThenByDescending(kv => kv.Value.Util)
                .Select(kv => kv.Key).FirstOrDefault();

    public void Dispose() => _q.Dispose();
}
