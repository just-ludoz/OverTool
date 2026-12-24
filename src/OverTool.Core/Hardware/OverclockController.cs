using OverTool.Core.Infrastructure;
using OverTool.Core.Monitoring;
using OverTool.Core.Optimization;

namespace OverTool.Core.Hardware;

/// <summary>
/// Stato e regole di sicurezza di overclock e ventole: curva ventola eseguita da OverTool (NVIDIA),
/// minimi di sicurezza, ripristino automatico in caso di temperatura critica o all'uscita.
/// </summary>
public sealed class OverclockController
{
    private readonly AppSettings _settings;
    private DateTime _lastBeep = DateTime.MinValue;

    public OverclockController(IGpuTuner tuner, AppSettings settings)
    {
        Tuner = tuner;
        _settings = settings;
    }

    public IGpuTuner Tuner { get; }
    public string FanMode { get; private set; } = "auto";   // auto | manual | curve
    public int FanManual { get; private set; } = 50;
    public FanCurve Curve { get; private set; } = new();
    public int? LastFan { get; private set; }
    public string FanError { get; private set; } = "";
    /// <summary>true se sono stati applicati valori diversi da quelli di fabbrica.</summary>
    public bool Dirty { get; set; }
    public bool CriticalActive { get; private set; }

    /// <summary>Imposta la modalita' ventola. Gli eventuali errori vengono aggiunti a errs.</summary>
    public void SetFanMode(string mode, int manual, IReadOnlyList<(int Temp, int Pct)> points, List<string> errs, double? gpuTemp)
    {
        FanError = "";
        FanManual = manual;
        Curve = new FanCurve(points);
        LastFan = null;
        if (mode == "auto" || !Tuner.Ready)
        {
            FanMode = "auto";
            errs.Add(Tuner.Ready ? Tuner.FanAuto() : "");
        }
        else if (!Tuner.SoftwareFan)   // AMD: la curva e' eseguita dal firmware della scheda
        {
            errs.Add(Tuner.ApplyFan(mode, manual, points));
            FanMode = "auto";
        }
        else
        {
            FanMode = mode;
            if (mode == "manual")   // applicazione immediata (con i minimi di sicurezza)
            {
                int want = FanCurve.Safe(gpuTemp ?? 0, manual);
                var err = Tuner.SetFan(want);
                errs.Add(err);
                if (err.Length > 0) FanMode = "auto"; else LastFan = want;
            }
        }
    }

    /// <summary>Da chiamare a ogni aggiornamento: regola la ventola in modalita' manuale / curva.</summary>
    public void FanStep(Snapshot d)
    {
        if (FanMode == "auto" || !Tuner.Ready || !Tuner.SoftwareFan) return;
        var g = d.Gpus.FirstOrDefault();
        double? temp = g is { Vendor: "nvidia" } ? g.Temp : null;
        if (temp is null)   // senza temperatura non si pilota la ventola: torna al driver
        {
            FanError = "no GPU temperature";
            FanMode = "auto"; LastFan = null;
            Tuner.FanAuto();
            return;
        }
        double target = FanMode == "curve" ? Curve.Target(temp.Value) : FanManual;
        int want = FanCurve.Safe(temp.Value, target);
        if (FanMode == "curve" && LastFan is int last && want < last)
            want = Math.Max(want, last - 3);   // discesa graduale
        if (LastFan is null || Math.Abs(want - LastFan.Value) >= 2 || (want == 100 && LastFan != 100))
        {
            var err = Tuner.SetFan(want);
            if (err.Length > 0)
            {
                FanError = err;
                FanMode = "auto"; LastFan = null;
                Tuner.FanAuto();
            }
            else LastFan = want;
        }
    }

    /// <summary>Riporta tutto ai valori di fabbrica. Restituisce l'elenco degli errori.</summary>
    public List<string> ResetHardware()
    {
        var errs = new List<string>();
        FanMode = "auto"; LastFan = null; FanError = "";
        if (Tuner.Ready) errs.AddRange(Tuner.ResetAll());
        if (Dirty && AppInfo.IsWindows && _settings.Oc.Last.CpuMax < 100)
        {
            errs.Add(PowerCfg.SetCpuMaxState(100));
            _settings.Oc.Last.CpuMax = 100;
        }
        Dirty = false;
        return errs.Where(e => e.Length > 0).ToList();
    }

    /// <summary>
    /// Controlla le temperature: restituisce le chiavi dei messaggi di allarme da mostrare e, se la GPU e' troppo
    /// calda con l'overclock attivo, ripristina i valori di fabbrica e porta le ventole al massimo.
    /// </summary>
    public List<string> Evaluate(Snapshot d, UiSettings ui, out bool beep)
    {
        var warn = new List<string>();
        if (d.Cpu.Temp >= ui.CpuWarn) warn.Add("alert_cpu");
        if (d.Gpus.Any(g => g.Temp >= ui.GpuWarn)) warn.Add("alert_gpu");

        double? temp0 = d.Gpus.FirstOrDefault()?.Temp;
        if (Dirty && temp0 >= ui.GpuCrit && !CriticalActive && Tuner.Ready)
        {
            CriticalActive = true;
            Tuner.Emergency();
            if (Tuner.SoftwareFan) { FanMode = "curve"; LastFan = 100; }
            warn.Add("alert_crit");
        }
        else if (CriticalActive && temp0 < 80)
            CriticalActive = false;
        if (CriticalActive) warn.Add("alert_crit");

        beep = false;
        if (warn.Count > 0 && ui.Beep && (DateTime.UtcNow - _lastBeep).TotalSeconds >= 30)
        {
            _lastBeep = DateTime.UtcNow;
            beep = true;
        }
        return warn.Distinct().ToList();
    }
}
