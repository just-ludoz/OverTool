using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OverTool.App.Controls;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;
using OverTool.Core.Optimization;

namespace OverTool.App.Pages;

/// <summary>Overclock GPU (NVIDIA NVML / AMD ADL), ventole con curva grafica, limite CPU e profili.</summary>
public sealed class OverclockPage : PageBase
{
    private readonly AppServices _s;
    private readonly IGpuTuner _be;
    private readonly OverclockController _oc;
    private readonly PowerRange? _range;
    private readonly Border _stripe = new() { Width = 4, CornerRadius = new CornerRadius(14, 0, 0, 14), Background = Theme.Orange };
    private readonly TextBlock _statusText = UI.T("", 13, Theme.Orange, bold: true, wrap: true);
    private readonly SliderEx _power, _core, _mem, _fan, _cpu;
    private readonly Segmented _mode;
    private readonly CurveEditor _curve;
    private readonly ToggleSwitch _resetExit;
    private readonly TextBlock _live = UI.T("", 12, Theme.Mint, mono: true);
    private readonly TextBlock _fans = UI.T("", 12, Theme.Text, mono: true);
    private Dictionary<string, object> _applied = new();
    private string _appliedFan = "";

    public OverclockPage(AppServices s)
    {
        _s = s;
        _be = s.Tuner;
        _oc = s.Overclock;
        var last = s.Settings.Oc.Last;
        _range = _be.Ready ? _be.GetPowerRange() : null;

        // ---- banner
        var banner = new Grid();
        banner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        banner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        banner.Children.Add(_stripe);
        var bt = UI.V(_statusText, UI.Dim(Loc.T("oc_warn"), 12).M(0, 6, 0, 0));
        bt.Margin = new Thickness(18, 14, 18, 14);
        Grid.SetColumn(bt, 1);
        banner.Children.Add(bt);
        Body.Children.Add(new Border
        {
            Background = Theme.Card, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Margin = new Thickness(6), Child = banner, ClipToBounds = true,
        });

        // ---- GPU
        int pmin = _range?.Min ?? 50, pmax = _range?.Max ?? 450;
        double pdef = last.Power ?? _range?.Current ?? 100;
        var (clo, chi) = _be.CoreLimits;
        var (mlo, mhi) = _be.MemLimits;
        string unit = _be.PowerUnit == "%" ? " %" : " W";
        _power = new SliderEx { Min = pmin, Max = pmax, Step = 1, Value = Math.Clamp(pdef, pmin, pmax), Format = "{0:0}" + unit, Accent = Theme.Gold };
        _core = new SliderEx { Min = clo, Max = chi, Step = 5, Value = Math.Clamp(last.Core, clo, chi), Format = "{0:+0;-0;0} MHz", Accent = Theme.Yellow };
        _mem = new SliderEx { Min = mlo, Max = mhi, Step = _be.Vendor == "amd" ? 5 : 10, Value = Math.Clamp(last.Mem, mlo, mhi), Format = "{0:+0;-0;0} MHz", Accent = Theme.Orange };
        foreach (var sl in new[] { _power, _core, _mem }) sl.IsEnabled = _be.Ready;
        if (_be.Ready && _range is null) _power.IsEnabled = false;

        var apply = new ActionButton(Loc.T("oc_apply"), solid: true) { ButtonHeight = 38 };
        apply.Click += ApplyGpu;
        var reset = new ActionButton(Loc.T("oc_reset")) { ButtonHeight = 38, Accent = Theme.Red };
        reset.Click += () => ResetAll(false);
        _resetExit = new ToggleSwitch { IsOn = last.ResetExit, Accent = Theme.Mint };

        var left = UI.V(
            UI.Dim(Loc.T(_be.PowerUnit == "%" ? "oc_power_pct" : "oc_power_w")), _power,
            UI.Dim(Loc.T("oc_core")).M(0, 8, 0, 0), _core,
            UI.Dim(Loc.T("oc_mem")).M(0, 8, 0, 0), _mem,
            UI.H(apply.M(0, 0, 8, 0), reset).M(0, 16, 0, 8),
            UI.ToggleRow(_resetExit, Loc.T("oc_reset_exit")));
        foreach (var (key, load) in new[] { ("oc_profile_load", true), ("oc_profile_save", false) })
        {
            var row = UI.H(UI.T(Loc.T(key), 12.5, Theme.Dim).M(0, 0, 12, 0));
            for (int n = 1; n <= 3; n++)
            {
                int slot = n;
                var b = new ActionButton(n.ToString()) { ButtonHeight = 30, PadX = 14, Accent = Theme.Silver };
                b.Click += () => { if (load) LoadProfile(slot); else SaveProfile(slot); };
                row.Children.Add(b.M(0, 0, 4, 0));
            }
            left.Children.Add(row.M(0, 8, 0, 0));
        }

        // ---- ventole
        _mode = new Segmented(new[] { ("auto", Loc.T("oc_fan_auto")), ("manual", Loc.T("oc_fan_manual")), ("curve", Loc.T("oc_fan_curve")) }, last.FanMode) { Accent = Theme.Yellow };
        _mode.Changed += _ => ModeChanged();
        _fan = new SliderEx { Min = 30, Max = 100, Step = 1, Value = Math.Clamp(last.FanManual, 30, 100), Format = "{0:0} %", Accent = Theme.Mint };
        var pts = last.Curve.Count >= 2 ? FanCurve.FromSettings(last.Curve).Points : FanCurve.Default;
        _curve = new CurveEditor(pts);
        var right = UI.V(_mode.M(0, 0, 0, 4), UI.Dim(Loc.T("oc_fan_pct")).M(0, 10, 0, 0), _fan, UI.Dim(Loc.T("oc_curve")).M(0, 8, 0, 4), _curve);
        _mode.HorizontalAlignment = HorizontalAlignment.Left;
        if (!_be.SoftwareFan) right.Children.Add(UI.Dim(Loc.T("oc_fan_note_hw"), 12).M(0, 6, 0, 0));
        right.Children.Add(_live.M(0, 8, 0, 0));
        ModeChanged();

        Body.Children.Add(UI.Cols(2, UI.Card(left, "oc_gpu", Theme.BrandGradient()), UI.Card(right, "oc_fan", Theme.BrandGradient())));

        // ---- CPU e ventole di sistema
        _cpu = new SliderEx { Min = 50, Max = 100, Step = 1, Value = Math.Clamp(last.CpuMax, 50, 100), Format = "{0:0} %", Accent = Theme.Gold };
        var applyCpu = new ActionButton(Loc.T("oc_cpu_apply")) { HorizontalAlignment = HorizontalAlignment.Left };
        applyCpu.Click += ApplyCpu;
        var cpuBox = UI.V(UI.Dim(Loc.T("oc_cpu_max")), _cpu, applyCpu.M(0, 10, 0, 10), UI.Dim(Loc.T("oc_cpu_note"), 12));
        var fanBox = UI.V(_fans.M(0, 0, 0, 8), UI.Dim(Loc.T("oc_sysfans_note"), 12));
        Body.Children.Add(UI.Cols(2, UI.Card(cpuBox, "oc_cpu"), UI.Card(fanBox, "oc_sysfans")));
    }

    private void ModeChanged()
    {
        string m = _mode.Selected;
        _fan.IsEnabled = m == "manual" && _be.Ready;
        _curve.IsEnabled = m == "curve" && _be.Ready;
    }

    private OcProfile Gather() => new()
    {
        Power = _range is not null ? (int)_power.Value : null,
        Core = (int)_core.Value,
        Mem = (int)_mem.Value,
        FanMode = _mode.Selected,
        FanManual = (int)_fan.Value,
        Curve = new FanCurve(_curve.Points).ToSettings(),
        CpuMax = (int)_cpu.Value,
        ResetExit = _resetExit.IsOn,
    };

    /// <summary>Salva i valori correnti (anche all'uscita, per il ripristino automatico).</summary>
    public bool ResetOnExit => _resetExit.IsOn;

    public void PersistCurrent()
    {
        _s.Settings.Oc.Last = Gather();
    }

    private void SetFrom(OcProfile p)
    {
        if (p.Power is int pw && _range is not null) _power.Value = pw;
        _core.Value = p.Core;
        _mem.Value = p.Mem;
        _mode.Selected = p.FanMode;
        _fan.Value = p.FanManual;
        _curve.SetPoints(p.Curve.Count >= 2 ? FanCurve.FromSettings(p.Curve).Points : FanCurve.Default);
        _cpu.Value = p.CpuMax;
        ModeChanged();
    }

    // ---------------------------------------------------------------- profili
    private void SaveProfile(int n)
    {
        _s.Settings.Oc.Profiles[n.ToString()] = Gather();
        _s.Save();
        UI.Info($"{Loc.T("oc_profile_saved")} ({n})");
    }

    private void LoadProfile(int n)
    {
        if (!_s.Settings.Oc.Profiles.TryGetValue(n.ToString(), out var p)) { UI.Info(Loc.T("oc_profile_empty")); return; }
        SetFrom(p);
        UI.Info($"{Loc.T("oc_profile_loaded")} ({n})");
    }

    // ---------------------------------------------------------------- applicazione
    private bool Precheck()
    {
        if (!_be.Ready) { UI.Error(Loc.T("oc_no_nvml") + _be.Error); return false; }
        if (AppInfo.IsWindows && _be.NeedsAdmin && !Sys.IsAdmin()) { UI.Warn(Loc.T("oc_need_admin")); return false; }
        if (!_be.OverdriveEnabled) { UI.Warn(Loc.T("oc_amd_tuning")); return false; }
        return true;
    }

    private void ApplyGpu()
    {
        if (!Precheck()) return;
        var p = Gather();
        string fan = p.FanMode switch
        {
            "manual" => $"{Loc.T("oc_fan_manual")} {p.FanManual}%",
            "curve" => Loc.T("oc_fan_curve") + " " + string.Join(" ", p.Curve.Select(c => $"{c.Temp}C:{c.Pct}%")),
            _ => Loc.T("oc_fan_auto"),
        };
        var lines = new List<string>();
        if (p.Power is int pw) lines.Add($"{Loc.T("oc_conf_power")}: {pw} {_be.PowerUnit}");
        lines.Add($"{Loc.T("oc_conf_core")}: {p.Core:+0;-0;0} MHz");
        lines.Add($"{Loc.T("oc_conf_mem")}: {p.Mem:+0;-0;0} MHz");
        lines.Add($"{Loc.T("oc_conf_fan")}: {fan}");
        if (UI.Ask(Loc.T("oc_warn") + "\n\n" + string.Join("\n", lines) + "\n\n" + Loc.T("oc_confirm"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;

        var errs = new List<string>();
        if (p.Power is int power) errs.Add(_be.SetPower(power));
        errs.Add(_be.SetCoreOffset(p.Core));
        errs.Add(_be.SetMemOffset(p.Mem));
        var g = _s.Monitor.State.Snapshot?.Gpus.FirstOrDefault(x => x.Vendor == "nvidia");
        _oc.SetFanMode(p.FanMode, p.FanManual, FanCurve.FromSettings(p.Curve).Points, errs, g?.Temp);
        errs = errs.Where(e => e.Length > 0).ToList();

        p.CpuMax = _s.Settings.Oc.Last.CpuMax;   // il limite CPU ha il suo pulsante
        _s.Settings.Oc.Last = p;
        _s.Save();
        _oc.Dirty = true;
        _applied = new() { ["power"] = p.Power ?? -1, ["core"] = p.Core, ["mem"] = p.Mem };
        _appliedFan = fan;
        if (errs.Count > 0) UI.Warn(Loc.T("oc_error") + "\n" + string.Join("\n", errs));
        else UI.Info(Loc.T("oc_applied"));
    }

    private void ApplyCpu()
    {
        if (AppInfo.IsWindows && !Sys.IsAdmin()) { UI.Warn(Loc.T("oc_need_admin")); return; }
        int v = (int)_cpu.Value;
        var err = PowerCfg.SetCpuMaxState(v);
        _s.Settings.Oc.Last.CpuMax = v;
        _s.Save();
        _oc.Dirty = _oc.Dirty || v < 100;
        if (err.Length > 0) UI.Warn(Loc.T("oc_error") + err);
        else UI.Info(Loc.T("oc_applied"));
    }

    public void ResetAll(bool silent)
    {
        var errs = _oc.ResetHardware();
        _core.Value = 0;
        _mem.Value = 0;
        _mode.Selected = "auto";
        _cpu.Value = 100;
        if (_range is not null) _power.Value = _range.Default;
        _applied.Clear();
        ModeChanged();
        if (silent) return;
        if (errs.Count > 0) UI.Warn(Loc.T("oc_error") + "\n" + string.Join("\n", errs));
        else UI.Info(Loc.T("oc_reset_done"));
    }

    // ---------------------------------------------------------------- aggiornamento live
    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        Brush col = Theme.Orange;
        string msg;
        if (!_be.Ready) msg = Loc.T("oc_no_nvml") + _be.Error;
        else if (AppInfo.IsWindows && _be.NeedsAdmin && !Sys.IsAdmin()) msg = Loc.T("oc_need_admin");
        else if (!_be.OverdriveEnabled) msg = Loc.T("oc_amd_tuning");
        else if (_oc.FanError.Length > 0) { msg = Loc.T("oc_fan_err") + _oc.FanError; col = Theme.Red; }
        else
        {
            string txt = _applied.Count > 0
                ? $"{(_applied["power"] is int p && p >= 0 ? p.ToString() : "-")} {_be.PowerUnit} | {_applied["core"]:+0;-0;0} / {_applied["mem"]:+0;-0;0} MHz | {_appliedFan}"
                : Loc.T("oc_none_applied");
            string gn = _be.GpuName.Length > 0 ? " - " + _be.GpuName : "";
            msg = $"{Loc.T("oc_ready")}[{_be.Label}{gn}] {Loc.T("oc_status")}: {txt}";
            col = Theme.Mint;
        }
        _statusText.Text = msg;
        _statusText.Foreground = col;
        _stripe.Background = col;

        var g = d.Gpus.FirstOrDefault();
        _live.Text =
            $"{Loc.T("oc_live")}: {Fmt.V(g?.Temp, "0", " C")}  {Fmt.V(g?.Power, "0", " W")}" + (g?.Limit is double l ? $" / {l:0} W" : "") + "\n" +
            $"{Loc.T("clock_core")}: {Fmt.V(g?.Core, "0", " MHz")}  {Loc.T("clock_mem")}: {Fmt.V(g?.Mem, "0", " MHz")}\n" +
            $"{Loc.T("fan")}: {Fmt.V(g?.Fan, "0", " %")}  {Loc.T("stat_temp")}: {Fmt.Range(d.Stats.TryGetValue("g0_temp", out var r) ? r : null, " C")}";
        if (g?.Temp is double temp)
            _curve.SetLive(temp, FanCurve.Safe(temp, new FanCurve(_curve.Points).Target(temp)));
        _fans.Text = d.Sensors.Fans.Count > 0
            ? string.Join("\n", d.Sensors.Fans.Take(10).Select(f => $"{(f.Name.Length > 30 ? f.Name[..30] : f.Name),-30} {f.Value,6:0} RPM"))
            : Loc.T("none");
    }
}
