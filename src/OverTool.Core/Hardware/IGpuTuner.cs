namespace OverTool.Core.Hardware;

public sealed record PowerRange(int Min, int Max, int Default, int Current);

/// <summary>
/// Interfaccia comune per l'overclock GPU (NVIDIA NVML / AMD ADL).
/// Tutti i metodi "Set*" restituiscono "" se riusciti, altrimenti il testo dell'errore.
/// </summary>
public interface IGpuTuner
{
    string Vendor { get; }
    string Label { get; }
    bool Ready { get; }
    string Error { get; }
    string GpuName { get; }
    /// <summary>true = la curva ventola e' eseguita da OverTool (NVIDIA); false = dal firmware della scheda (AMD).</summary>
    bool SoftwareFan { get; }
    bool NeedsAdmin { get; }
    /// <summary>"W" oppure "%".</summary>
    string PowerUnit { get; }
    (int Lo, int Hi) CoreLimits { get; }
    (int Lo, int Hi) MemLimits { get; }
    /// <summary>Solo AMD: false se il Tuning non e' abilitato nel driver.</summary>
    bool OverdriveEnabled { get; }

    PowerRange? GetPowerRange();
    string SetPower(int value);
    string SetCoreOffset(int mhz);
    string SetMemOffset(int mhz);
    string SetFan(int pct);
    string FanAuto();
    string ApplyFan(string mode, int manual, IReadOnlyList<(int Temp, int Pct)> points);
    List<string> ResetAll();
    void Emergency();
}

/// <summary>Nessuna GPU regolabile: i controlli restano disattivati e viene mostrato il motivo.</summary>
public sealed class NullTuner : IGpuTuner
{
    public NullTuner(string error) => Error = error;
    public string Vendor => "none";
    public string Label => "n/a";
    public bool Ready => false;
    public string Error { get; }
    public string GpuName => "";
    public bool SoftwareFan => true;
    public bool NeedsAdmin => false;
    public string PowerUnit => "W";
    public (int Lo, int Hi) CoreLimits => (-200, 300);
    public (int Lo, int Hi) MemLimits => (-500, 1000);
    public bool OverdriveEnabled => true;
    public PowerRange? GetPowerRange() => null;
    public string SetPower(int value) => Error;
    public string SetCoreOffset(int mhz) => Error;
    public string SetMemOffset(int mhz) => Error;
    public string SetFan(int pct) => Error;
    public string FanAuto() => "";
    public string ApplyFan(string mode, int manual, IReadOnlyList<(int Temp, int Pct)> points) => Error;
    public List<string> ResetAll() => new();
    public void Emergency() { }
}

public static class GpuTunerFactory
{
    /// <summary>Prima NVIDIA (NVML), poi AMD (ADL Overdrive8); altrimenti un tuner "nullo" con il motivo.</summary>
    public static IGpuTuner Create()
    {
        if (!Infrastructure.AppInfo.IsWindows)
            return new NullTuner("Windows only");
        var nv = new NvmlTuner();
        if (nv.Load()) return nv;
        var amd = new AmdTuner();
        if (amd.Load()) return amd;
        return new NullTuner($"NVIDIA: {nv.Error} | AMD: {amd.Error}");
    }
}
