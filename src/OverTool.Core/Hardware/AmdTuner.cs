using System.Runtime.InteropServices;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Hardware;

using A = AdlNative;

/// <summary>
/// Overclock AMD Radeon (Vega / RDNA) tramite ADL Overdrive8. La curva ventola viene scritta nel
/// firmware della scheda (resta attiva anche chiudendo OverTool, finche' non si preme Ripristina).
/// </summary>
public sealed class AmdTuner : IGpuTuner
{
    // indici di ADLOD8SettingId (adl_defines.h)
    private const int GfxMax = 0, UclkMax = 8, Power = 9;
    private static readonly int[] FanT = { 19, 21, 23, 25, 27 };   // OD8_FAN_CURVE_TEMPERATURE_1..5
    private static readonly int[] FanS = { 20, 22, 24, 26, 28 };   // OD8_FAN_CURVE_SPEED_1..5

    private static readonly Dictionary<int, string> Errors = new()
    {
        [-1] = "generic error", [-2] = "ADL not initialised", [-3] = "invalid parameter",
        [-4] = "invalid parameter size", [-8] = "not supported", [-9] = "null pointer",
        [-10] = "adapter disabled", [-20] = "set incomplete (some values refused)",
        [-23] = "administrator rights required", [-27] = "GPU in use",
    };

    private readonly A.MemAlloc _alloc = size => Marshal.AllocHGlobal(size);   // tenuto vivo dal campo
    private IntPtr _ctx;
    private int _idx;
    private int _caps;
    private (int Feature, int Min, int Max, int Default)[] _init = Array.Empty<(int, int, int, int)>();

    public string Vendor => "amd";
    public string Label => "AMD ADL Overdrive8";
    public bool Ready { get; private set; }
    public string Error { get; private set; } = "";
    public string GpuName { get; private set; } = "";
    public bool SoftwareFan => false;
    public bool NeedsAdmin => false;
    public string PowerUnit => "%";
    public (int Lo, int Hi) CoreLimits { get; private set; } = (-200, 200);
    public (int Lo, int Hi) MemLimits { get; private set; } = (-200, 200);
    public bool OverdriveEnabled { get; private set; } = true;
    public int FanCount { get; private set; }

    private static string Msg(int rc) => Errors.TryGetValue(rc, out var s) ? s : $"ADL error {rc}";

    public bool Load()
    {
        if (!AppInfo.IsWindows) { Error = "Windows only"; return false; }
        try
        {
            A.EnsureResolver();
            int rc = A.ADL2_Main_Control_Create(_alloc, 1, out _ctx);
            if (rc != 0) throw new InvalidOperationException("ADL init failed: " + Msg(rc));
            A.ADL2_Adapter_NumberOfAdapters_Get(_ctx, out int n);
            if (n <= 0) throw new InvalidOperationException("no AMD adapters");

            int size = Marshal.SizeOf<A.AdapterInfo>();
            IntPtr buf = Marshal.AllocHGlobal(size * n);
            var cands = new List<(bool Igpu, int Index, string Name, bool Enabled)>();
            try
            {
                A.ADL2_Adapter_AdapterInfo_Get(_ctx, buf, size * n);
                var seen = new HashSet<int>();
                for (int i = 0; i < n; i++)
                {
                    var a = Marshal.PtrToStructure<A.AdapterInfo>(buf + i * size);
                    if (a.VendorId != 0x1002 || a.BusNumber < 0 || !seen.Add(a.BusNumber)) continue;
                    if (A.ADL2_Overdrive_Caps(_ctx, a.AdapterIndex, out int sup, out int en, out int ver) != 0) continue;
                    if (ver == 8 && sup != 0)
                    {
                        string name = A.Text(a.AdapterName);
                        cands.Add((name.Contains("graphics", StringComparison.OrdinalIgnoreCase), a.AdapterIndex, name, en != 0));
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
            if (cands.Count == 0) throw new InvalidOperationException("no Radeon with Overdrive8 (Vega/RDNA) found");
            var best = cands.OrderBy(c => c.Igpu).First();   // le schede dedicate prima delle iGPU
            _idx = best.Index; GpuName = best.Name; OverdriveEnabled = best.Enabled;

            (_init, _, _caps) = Read();
            if (Get(GfxMax) is { } g) CoreLimits = (Math.Max(g.Min - g.Default, -300), Math.Min(g.Max - g.Default, 300));
            if (Get(UclkMax) is { } m) MemLimits = (Math.Max(m.Min - m.Default, -300), Math.Min(m.Max - m.Default, 500));
            FanCount = Get(FanT[0]) is null ? 0 : 1;
        }
        catch (DllNotFoundException)
        {
            Error = "atiadlxx.dll not found (no AMD driver)";
            Close();
            return false;
        }
        catch (Exception e)
        {
            Error = e.Message;
            Close();
            return false;
        }
        Ready = true;
        return true;
    }

    public void Close()
    {
        try { if (_ctx != IntPtr.Zero) A.ADL2_Main_Control_Destroy(_ctx); }
        catch (Exception) { /* chiusura best-effort */ }
        _ctx = IntPtr.Zero;
    }

    /// <summary>(tabella init, valori correnti, capabilities).</summary>
    private ((int Feature, int Min, int Max, int Default)[] Init, int[] Current, int Caps) Read()
    {
        int count = 128;
        int rc = A.ADL2_Overdrive8_Init_SettingX2_Get(_ctx, _idx, out int caps, ref count, out IntPtr ptr);
        if (rc != 0 || ptr == IntPtr.Zero) throw new InvalidOperationException(Msg(rc));
        (int, int, int, int)[] init;
        try
        {
            if (count is <= 0 or > 512) throw new InvalidOperationException("unexpected Overdrive8 table size");
            var raw = new int[count * 4];
            Marshal.Copy(ptr, raw, 0, raw.Length);
            init = new (int, int, int, int)[count];
            for (int i = 0; i < count; i++) init[i] = (raw[4 * i], raw[4 * i + 1], raw[4 * i + 2], raw[4 * i + 3]);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        int n2 = 128;
        rc = A.ADL2_Overdrive8_Current_SettingX2_Get(_ctx, _idx, ref n2, out IntPtr p2);
        if (rc != 0 || p2 == IntPtr.Zero) throw new InvalidOperationException(Msg(rc));
        int[] cur;
        try
        {
            if (n2 is <= 0 or > 512) throw new InvalidOperationException("unexpected Overdrive8 table size");
            cur = new int[n2];
            Marshal.Copy(p2, cur, 0, n2);
        }
        finally
        {
            Marshal.FreeHGlobal(p2);
        }
        return (init, cur, caps);
    }

    /// <summary>(featureID, min, max, default) se la funzione e' supportata dalla scheda, altrimenti null.</summary>
    private (int Feature, int Min, int Max, int Default)? Get(int i)
    {
        if (i >= _init.Length) return null;
        var f = _init[i];
        return f.Feature != 0 && (_caps & f.Feature) != 0 && f.Max > f.Min ? f : null;
    }

    /// <summary>
    /// Invia l'intera tabella con i valori correnti, come fa l'esempio ufficiale AMD, modificando solo le
    /// voci richieste: changes[indice] = (valore, reset). Restituisce "" oppure l'errore.
    /// </summary>
    private string Write(Dictionary<int, (int Value, bool Reset)> changes)
    {
        int[] cur;
        try { cur = Read().Current; }
        catch (Exception e) { return e.Message; }
        int n = cur.Length;
        var buf = new int[1 + 3 * n];
        buf[0] = n;
        for (int i = 0; i < n; i++) { buf[1 + 3 * i] = 1; buf[2 + 3 * i] = 0; buf[3 + 3 * i] = cur[i]; }
        int done = 0;
        foreach (var (i, (v, reset)) in changes)
        {
            if (i < n && Get(i) is not null)
            {
                buf[2 + 3 * i] = reset ? 1 : 0;
                buf[3 + 3 * i] = v;
                done++;
            }
        }
        if (done == 0) return "not supported by this GPU/driver";
        var output = new int[1 + n];
        output[0] = n;
        int rc = A.ADL2_Overdrive8_Setting_Set(_ctx, _idx, buf, output);
        return rc >= 0 ? "" : Msg(rc);
    }

    private int? Current(int i)
    {
        try { var cur = Read().Current; return i < cur.Length ? cur[i] : null; }
        catch (Exception) { return null; }
    }

    // ---------------------------------------------------------------- interfaccia comune
    public PowerRange? GetPowerRange()
    {
        if (Get(Power) is not { } f) return null;
        int cur = Current(Power) ?? f.Default;
        return new PowerRange(f.Min, f.Max, f.Default, cur);
    }

    public string SetPower(int pct)
    {
        if (Get(Power) is not { } f) return "not supported by this GPU/driver";
        int v = Num.Clamp(pct, f.Min, f.Max);
        return Write(new() { [Power] = (v, v == f.Default) });
    }

    private string Offset(int idx, int off)
    {
        if (Get(idx) is not { } f) return "not supported by this GPU/driver";
        return Write(new() { [idx] = (Num.Clamp(f.Default + off, f.Min, f.Max), off == 0) });
    }

    public string SetCoreOffset(int mhz) => Offset(GfxMax, mhz);
    public string SetMemOffset(int mhz) => Offset(UclkMax, mhz);

    // la ventola AMD e' gestita dal firmware: SetFan applica una curva piatta
    public string SetFan(int pct) => ApplyFan("manual", pct, Array.Empty<(int, int)>());

    private Dictionary<int, (int, bool)>? FanChanges(IReadOnlyList<(int Temp, int Pct)> pts)
    {
        var ch = new Dictionary<int, (int, bool)>();
        int prev = -1;
        for (int k = 0; k < Math.Min(5, pts.Count); k++)
        {
            if (Get(FanT[k]) is not { } ft || Get(FanS[k]) is not { } fs) return null;
            int tv = Num.Clamp(Math.Max(pts[k].Temp, prev + 1), ft.Min, ft.Max);
            prev = tv;
            ch[FanT[k]] = (tv, false);
            ch[FanS[k]] = (Num.Clamp(pts[k].Pct, fs.Min, fs.Max), false);
        }
        return ch;
    }

    /// <summary>
    /// Scrive nella scheda una curva a 5 punti (manuale = curva piatta). Minimi di sicurezza come per NVIDIA e
    /// ultimo punto sempre al 100%: oltre l'ultima temperatura la scheda mantiene la velocita' dell'ultimo punto.
    /// </summary>
    public string ApplyFan(string mode, int manual, IReadOnlyList<(int Temp, int Pct)> points)
    {
        var baseCurve = mode == "manual"
            ? new List<(int, int)> { (40, manual), (55, manual), (65, manual), (75, manual), (85, manual) }
            : points.OrderBy(p => p.Temp).ToList();
        if (baseCurve.Count < 5) return "fan curve needs 5 points";
        var pts = baseCurve.Take(5).Select(p => (Temp: p.Item1, Pct: FanCurve.Safe(p.Item1, p.Item2))).ToList();
        pts[4] = (pts[4].Temp, 100);
        var ch = FanChanges(pts);
        return ch is null ? "fan curve not supported by this GPU/driver" : Write(ch);
    }

    private Dictionary<int, (int, bool)> ResetChanges(bool withFan = true)
    {
        var idxs = new List<int> { GfxMax, UclkMax, Power };
        if (withFan) { idxs.AddRange(FanT); idxs.AddRange(FanS); }
        var d = new Dictionary<int, (int, bool)>();
        foreach (int i in idxs)
            if (Get(i) is { } f) d[i] = (f.Default, true);
        return d;
    }

    public string FanAuto()
    {
        var ch = ResetChanges().Where(kv => FanT.Contains(kv.Key) || FanS.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        return ch.Count > 0 ? Write(ch) : "";
    }

    public List<string> ResetAll()
    {
        var ch = ResetChanges();
        var err = ch.Count > 0 ? Write(ch) : "";
        return err.Length > 0 ? new List<string> { err } : new List<string>();
    }

    public void Emergency()
    {
        var ch = ResetChanges(withFan: false);
        var fan = FanChanges(new[] { (40, 100), (55, 100), (65, 100), (75, 100), (85, 100) });
        if (fan is not null) foreach (var kv in fan) ch[kv.Key] = kv.Value;
        if (ch.Count > 0) Write(ch);
    }
}
