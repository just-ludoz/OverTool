using OverTool.Core.Infrastructure;
using OverTool.Core.Monitoring;

namespace OverTool.Core.Hardware;

using N = NvmlNative;

/// <summary>Overclock e ventole della prima GPU NVIDIA tramite NVML.</summary>
public sealed class NvmlTuner : IGpuTuner
{
    private IntPtr _h;
    private int _fans;

    public string Vendor => "nvidia";
    public string Label => "NVIDIA NVML";
    public bool Ready { get; private set; }
    public string Error { get; private set; } = "";
    public string GpuName { get; private set; } = "";
    public bool SoftwareFan => true;
    public bool NeedsAdmin => true;
    public string PowerUnit => "W";
    public (int Lo, int Hi) CoreLimits => (-200, 300);
    public (int Lo, int Hi) MemLimits => (-500, 1000);
    public bool OverdriveEnabled => true;

    public bool Load()
    {
        if (!AppInfo.IsWindows) { Error = "Windows only"; return false; }
        try
        {
            N.EnsureResolver();
            if (N.nvmlInit_v2() != 0) throw new InvalidOperationException("nvmlInit failed");
            if (N.nvmlDeviceGetHandleByIndex_v2(0, out _h) != 0) throw new InvalidOperationException("no NVIDIA device");
            try { if (N.nvmlDeviceGetNumFans(_h, out var n) == 0) _fans = (int)n; }
            catch (EntryPointNotFoundException) { /* driver vecchio */ }
            var buf = new byte[96];
            if (N.nvmlDeviceGetName(_h, buf, (uint)buf.Length) == 0) GpuName = N.Ascii(buf);
        }
        catch (DllNotFoundException)
        {
            Error = "nvml.dll not found";
            return false;
        }
        catch (Exception e)
        {
            Error = e.Message;
            return false;
        }
        Ready = true;
        return true;
    }

    public PowerRange? GetPowerRange()
    {
        if (!Ready) return null;
        try
        {
            if (N.nvmlDeviceGetPowerManagementLimitConstraints(_h, out var lo, out var hi) != 0) return null;
            N.nvmlDeviceGetPowerManagementDefaultLimit(_h, out var df);
            N.nvmlDeviceGetPowerManagementLimit(_h, out var cur);
            return new PowerRange((int)(lo / 1000), (int)(hi / 1000), (int)((df != 0 ? df : cur) / 1000), (int)(cur / 1000));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public string SetPower(int watt) =>
        N.Call("nvmlDeviceSetPowerManagementLimit", () => N.nvmlDeviceSetPowerManagementLimit(_h, (uint)(watt * 1000)));

    public string SetCoreOffset(int mhz) =>
        N.Call("nvmlDeviceSetGpcClkVfOffset", () => N.nvmlDeviceSetGpcClkVfOffset(_h, mhz));

    public string SetMemOffset(int mhz) =>
        N.Call("nvmlDeviceSetMemClkVfOffset", () => N.nvmlDeviceSetMemClkVfOffset(_h, mhz));

    public string SetFan(int pct)
    {
        pct = Num.Clamp(pct, 30, 100);
        for (int i = 0; i < Math.Max(1, _fans); i++)
        {
            uint idx = (uint)i;
            var err = N.Call("nvmlDeviceSetFanSpeed_v2", () => N.nvmlDeviceSetFanSpeed_v2(_h, idx, (uint)pct));
            if (err.Length > 0) return err;
        }
        return "";
    }

    public string FanAuto()
    {
        for (int i = 0; i < Math.Max(1, _fans); i++)
        {
            uint idx = (uint)i;
            var err = N.Call("nvmlDeviceSetDefaultFanSpeed_v2", () => N.nvmlDeviceSetDefaultFanSpeed_v2(_h, idx));
            if (err.Length > 0) return err;
        }
        return "";
    }

    /// <summary>Su NVIDIA la curva e' eseguita da OverTool: non si scrive nulla nella scheda.</summary>
    public string ApplyFan(string mode, int manual, IReadOnlyList<(int Temp, int Pct)> points) => "";

    /// <summary>Valori di fabbrica: offset a 0, potenza di default, ventole al driver.</summary>
    public List<string> ResetAll()
    {
        var rng = GetPowerRange();
        var errs = new List<string> { SetCoreOffset(0), SetMemOffset(0), FanAuto() };
        if (rng is not null) errs.Add(SetPower(rng.Default));
        return errs.Where(e => e.Length > 0).ToList();
    }

    public void Emergency()
    {
        SetFan(100);
        SetCoreOffset(0);
        SetMemOffset(0);
    }

    // ---------------------------------------------------------------- lettura metriche

    /// <summary>Lettura delle metriche direttamente da nvml.dll (nessun processo esterno).</summary>
    public GpuData? ReadMetrics()
    {
        if (!Ready) return null;
        double? U(Func<(int rc, uint v)> f)
        {
            try { var (rc, v) = f(); return rc == 0 ? v : null; }
            catch (Exception) { return null; }
        }
        var temp = U(() => (N.nvmlDeviceGetTemperature(_h, 0, out var v), v));
        bool okUtil = false, okMem = false;
        N.Utilization util = default;
        N.MemoryInfo mem = default;
        try { okUtil = N.nvmlDeviceGetUtilizationRates(_h, out util) == 0; } catch (Exception) { }
        try { okMem = N.nvmlDeviceGetMemoryInfo(_h, out mem) == 0; } catch (Exception) { }
        if (temp is null && !okUtil) return null;

        var pw = U(() => (N.nvmlDeviceGetPowerUsage(_h, out var v), v));
        var lim = U(() => (N.nvmlDeviceGetEnforcedPowerLimit(_h, out var v), v));
        var core = U(() => (N.nvmlDeviceGetClockInfo(_h, 0, out var v), v));
        var mclk = U(() => (N.nvmlDeviceGetClockInfo(_h, 2, out var v), v));
        var fan = U(() => (N.nvmlDeviceGetFanSpeed(_h, out var v), v));
        return new GpuData
        {
            Name = GpuName.Length > 0 ? GpuName : "NVIDIA GPU",
            Vendor = "nvidia",
            Temp = temp,
            Util = okUtil ? util.Gpu : null,
            Core = core,
            Mem = mclk,
            Power = pw / 1000.0,
            Limit = lim / 1000.0,
            VramUsed = okMem ? mem.Used / 1048576.0 : null,
            VramTotal = okMem ? mem.Total / 1048576.0 : null,
            Fan = fan,
            Driver = DriverVersion(),
        };
    }

    private string? _driver;
    private string? DriverVersion()
    {
        if (_driver is not null) return _driver;
        try
        {
            var buf = new byte[80];
            if (N.nvmlSystemGetDriverVersion(buf, (uint)buf.Length) == 0) _driver = N.Ascii(buf);
        }
        catch (Exception) { /* opzionale */ }
        return _driver;
    }
}
