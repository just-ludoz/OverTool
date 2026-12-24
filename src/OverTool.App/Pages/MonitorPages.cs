using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OverTool.App.Controls;
using OverTool.Core.Ai;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;

namespace OverTool.App.Pages;

internal static class PageUtil
{
    public static string Gb(double bytes) => (bytes / 1073741824.0).ToString("0.0") + " GB";

    public static string Ranged(IReadOnlyDictionary<string, StatRange> st, string key, string suffix) =>
        st.TryGetValue(key, out var r) ? Fmt.Range(r, suffix) : Loc.T("none");

    /// <summary>Elenco dei processi piu' pesanti (nome a sinistra, valore a destra).</summary>
    public static void FillProcs(StackPanel host, IReadOnlyList<(string Name, double Value)> items, Func<double, string> fmt, Brush accent)
    {
        host.Children.Clear();
        double max = items.Count > 0 ? Math.Max(1e-9, items.Max(i => i.Value)) : 1;
        foreach (var (name, v) in items)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            var n = UI.T(name, 12.5, Theme.Text);
            n.TextTrimming = TextTrimming.CharacterEllipsis;
            g.Children.Add(n);
            var val = UI.T(fmt(v), 12, Theme.Dim, mono: true);
            Grid.SetColumn(val, 1);
            g.Children.Add(val);
            var bar = new MeterBar { Value = v / max * 100, Fixed = accent, BarHeight = 4 };
            Grid.SetRow(bar, 1);
            Grid.SetColumnSpan(bar, 2);
            g.Children.Add(bar);
            host.Children.Add(g);
        }
    }

    public static StackPanel Centered(UIElement a, UIElement b)
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        s.Children.Add(a);
        s.Children.Add(b);
        return s;
    }
}

// =====================================================================================================
public sealed class DashboardPage : PageBase
{
    private readonly AppServices _s;
    private readonly Border _stripe = new() { Width = 4, CornerRadius = new CornerRadius(14, 0, 0, 14) };
    private readonly TextBlock _hTitle = UI.T("", 20, Theme.Text, bold: true);
    private readonly TextBlock _hMsg = UI.Dim("", 13);
    private readonly Gauge _gCpu = new() { Diameter = 150, Caption = "CPU" };
    private readonly Gauge _gGpu = new() { Diameter = 150, Caption = "GPU" };
    private readonly Gauge _gRam = new() { Diameter = 150, Caption = "RAM" };
    private readonly Gauge _gVram = new() { Diameter = 150, Caption = "VRAM" };
    private readonly TextBlock _sCpu = UI.Dim("", 12, false), _sGpu = UI.Dim("", 12, false), _sRam = UI.Dim("", 12, false), _sVram = UI.Dim("", 12, false);
    private readonly Graph _load = new() { Label1 = "CPU", Label2 = "GPU", FixedMax = 100, GraphHeight = 120 };
    private readonly Graph _temp = new() { Label1 = "CPU", Label2 = "GPU", Unit = "°", GraphHeight = 120, Accent = Theme.Orange };
    private readonly KvList _kv = new();
    private readonly StackPanel _procs = new();
    private readonly StackPanel _ai = new();
    private string _aiSig = "";
    private DateTime _aiAt = DateTime.MinValue;

    public DashboardPage(AppServices s)
    {
        _s = s;
        // ---- stato di salute
        var textCol = UI.V(_hTitle, _hMsg);
        textCol.Margin = new Thickness(20, 16, 20, 16);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(_stripe);
        Grid.SetColumn(textCol, 1);
        g.Children.Add(textCol);
        Body.Children.Add(new Border
        {
            Background = Theme.Card, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Margin = new Thickness(6), Child = g, ClipToBounds = true,
        });

        // ---- consigli dell'analisi locale
        Body.Children.Add(UI.Card(_ai, "ai_dash", Theme.Ice));

        // ---- indicatori
        Body.Children.Add(UI.Cols(4,
            UI.Card(PageUtil.Centered(_gCpu, _sCpu), "cpu_load"),
            UI.Card(PageUtil.Centered(_gGpu, _sGpu), "gpu_load"),
            UI.Card(PageUtil.Centered(_gRam, _sRam), "ram_usage"),
            UI.Card(PageUtil.Centered(_gVram, _sVram), "vram")));

        // ---- grafici
        Body.Children.Add(UI.Cols(2, UI.Card(_load, "loads"), UI.Card(_temp, "temps")));

        // ---- dettagli e processi
        _kv.Row("up", Loc.T("uptime")).Row("proc", Loc.T("processes")).Row("batt", Loc.T("battery"))
           .Row("fg", Loc.T("fg")).Row("fan", Loc.T("fan_rpm")).Row("mobo", Loc.T("mobo_temp")).Row("disk", Loc.T("disk_temp"));
        Body.Children.Add(UI.Cols(2, UI.Card(_kv, "details"), UI.Card(_procs, "top_cpu")));
    }

    /// <summary>I primi consigli (max 2); si ricostruiscono solo se cambiano, cosi' il pulsante resta cliccabile.</summary>
    private void RefreshAi()
    {
        if ((DateTime.UtcNow - _aiAt).TotalSeconds < 3 && _ai.Children.Count > 0) return;
        var input = _s.BuildAdvisorInput();
        if (input is null) return;
        _aiAt = DateTime.UtcNow;
        var list = Advisor.Analyze(input).Take(2).ToList();
        string sig = AiUi.Signature(list);
        if (sig == _aiSig) return;
        _aiSig = sig;
        _ai.Children.Clear();
        foreach (var i in list) _ai.Children.Add(AiUi.Row(i, _s.Navigate));
        var all = new ActionButton(Loc.T("ai_see_all")) { Accent = Theme.Ice, ButtonHeight = 30, HorizontalAlignment = HorizontalAlignment.Left };
        all.Click += () => _s.Navigate("ai");
        _ai.Children.Add(all);
    }

    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        var ui = _s.Ui;
        var (level, msgs) = Health.Evaluate(d, ui);
        var brush = level == HealthLevel.Ok ? Theme.Mint : level == HealthLevel.Warning ? Theme.Orange : Theme.Red;
        _stripe.Background = brush;
        _hTitle.Text = Loc.T(level == HealthLevel.Ok ? "hl_ok" : level == HealthLevel.Warning ? "hl_warn" : "hl_bad");
        _hTitle.Foreground = brush;
        _hMsg.Text = level == HealthLevel.Ok ? Loc.T("hl_ok_s") : string.Join("  ·  ", msgs.Select(Loc.T));

        RefreshAi();

        var c = d.Cpu;
        _gCpu.Value = c.Pct;
        _sCpu.Text = Fmt.V(c.Temp, "0", " °C") + "   " + (c.Freq is double f ? (f / 1000).ToString("0.0") + " GHz" : Loc.T("none"));
        var g0 = d.Gpus.FirstOrDefault();
        _gGpu.Value = g0?.Util;
        _gGpu.Override = g0 is null ? "n/d" : null;
        _sGpu.Text = g0 is null ? Loc.T("no_gpu") : Fmt.V(g0.Temp, "0", " °C") + "   " + Fmt.V(g0.Power, "0", " W");
        _gRam.Value = d.Ram.Pct;
        _sRam.Text = $"{PageUtil.Gb(d.Ram.Used)} / {PageUtil.Gb(d.Ram.Total)}";
        double? vp = g0 is { VramTotal: > 0, VramUsed: not null } ? 100 * g0.VramUsed / g0.VramTotal : null;
        _gVram.Value = vp;
        _gVram.Override = vp is null ? "n/d" : null;
        _sVram.Text = vp is null ? Loc.T("none") : $"{g0!.VramUsed:0} / {g0.VramTotal:0} MB";

        _load.Set(st.Series("cpu"), st.Series("g0_util"));
        _temp.Set(st.Series("cpu_temp"), st.Series("g0_temp"));

        _kv.Set("up", Fmt.Duration(c.Uptime));
        _kv.Set("proc", c.Procs.ToString());
        _kv.Set("batt", d.Battery is { } b ? $"{b.Pct:0}% ({Loc.T(b.Plugged ? "charging" : "on_batt")})" : Loc.T("none"));
        _kv.Set("fg", d.Foreground);
        _kv.Set("fan", d.Sensors.Fans.Count > 0 ? d.Sensors.Fans.Max(x => x.Value).ToString("0") + " RPM" : null);
        _kv.Set("mobo", Fmt.V(d.Sensors.MotherboardTemp, "0", " °C"));
        _kv.Set("disk", Fmt.V(d.Sensors.DiskTemp, "0", " °C"));
        PageUtil.FillProcs(_procs, d.Procs.Cpu, v => v.ToString("0.0") + " %", Theme.Yellow);
    }
}

// =====================================================================================================
public sealed class CpuPage : PageBase
{
    private readonly AppServices _s;
    private readonly Gauge _gauge = new() { Diameter = 170, Caption = "CPU" };
    private readonly KvList _kv = new();
    private readonly Graph _load = new() { FixedMax = 100, GraphHeight = 110 };
    private readonly Graph _temp = new() { Unit = "°", GraphHeight = 110, Accent = Theme.Orange };
    private readonly Graph _freq = new() { Unit = " MHz", GraphHeight = 110, Accent = Theme.Ice };
    private readonly CoreGrid _cores = new();
    private readonly StackPanel _procs = new();
    private readonly KvList _stats = new();

    public CpuPage(AppServices s)
    {
        _s = s;
        _kv.Row("name", Loc.T("name")).Row("cores", Loc.T("cores")).Row("freq", Loc.T("freq")).Row("load", Loc.T("load"))
           .Row("temp", Loc.T("temp")).Row("power", Loc.T("power")).Row("up", Loc.T("uptime")).Row("proc", Loc.T("processes"));
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _gauge.Margin = new Thickness(0, 0, 26, 0);
        _gauge.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(_gauge);
        Grid.SetColumn(_kv, 1);
        row.Children.Add(_kv);
        Body.Children.Add(UI.Card(row, "cpu_load", Theme.BrandGradient()));
        Body.Children.Add(UI.Cols(3, UI.Card(_load, "load"), UI.Card(_temp, "temp"), UI.Card(_freq, "freq")));
        Body.Children.Add(UI.Card(_cores, "per_core"));
        _stats.Row("t", Loc.T("stat_temp")).Row("l", Loc.T("stat_load")).Row("p", Loc.T("stat_power"));
        Body.Children.Add(UI.Cols(2, UI.Card(_procs, "top_cpu"), UI.Card(_stats, "details")));
    }

    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        var c = d.Cpu;
        _gauge.Value = c.Pct;
        _kv.Set("name", c.Name);
        _kv.Set("cores", $"{c.Physical} / {c.Logical}");
        _kv.Set("freq", c.Freq is double f ? $"{f:0} MHz" + (c.FreqMax is double fm && fm > f + 1 ? $"  (max {fm:0})" : "") : null);
        _kv.Set("load", c.Pct.ToString("0.0") + " %");
        _kv.Set("temp", Fmt.V(c.Temp, "0", " °C"), Theme.Level(c.Temp, _s.Ui.CpuWarn - 20, _s.Ui.CpuWarn));
        _kv.Set("power", Fmt.V(c.Power, "0.0", " W"));
        _kv.Set("up", Fmt.Duration(c.Uptime));
        _kv.Set("proc", c.Procs.ToString());
        _load.Set(st.Series("cpu"));
        _temp.Set(st.Series("cpu_temp"));
        _freq.Set(st.Series("freq"));
        _cores.CpuWarn = _s.Ui.CpuWarn;
        _cores.Set(c.Cores, c.CoreTemps);
        PageUtil.FillProcs(_procs, d.Procs.Cpu, v => v.ToString("0.0") + " %", Theme.Yellow);
        _stats.Set("t", PageUtil.Ranged(d.Stats, "cpu_temp", " °C"));
        _stats.Set("l", PageUtil.Ranged(d.Stats, "cpu_load", " %"));
        _stats.Set("p", PageUtil.Ranged(d.Stats, "cpu_power", " W"));
    }
}

// =====================================================================================================
internal sealed class GpuPanel : Border
{
    private readonly int _i;
    private readonly AppServices _s;
    private readonly TextBlock _title = UI.T("", 15, Theme.Text, bold: true);
    private readonly Gauge _gauge = new() { Diameter = 170, Caption = "GPU" };
    private readonly KvList _kv = new();
    private readonly Graph _util, _temp, _vram;
    private readonly KvList _stats = new();

    public GpuPanel(int index, AppServices s)
    {
        _i = index;
        _s = s;
        _util = new Graph { FixedMax = 100, GraphHeight = 100 };
        _temp = new Graph { Unit = "°", GraphHeight = 100, Accent = Theme.Orange, Label1 = "GPU", Label2 = "Hot" };
        _vram = new Graph { FixedMax = 100, GraphHeight = 100, Accent = Theme.Ice };
        _kv.Row("driver", Loc.T("driver")).Row("util", Loc.T("load")).Row("temp", Loc.T("temp")).Row("hot", Loc.T("hotspot"))
           .Row("mj", Loc.T("memjunc")).Row("core", Loc.T("clock_core")).Row("mem", Loc.T("clock_mem")).Row("power", Loc.T("power"))
           .Row("fan", Loc.T("fan")).Row("vram", Loc.T("vram_used")).Row("eng", Loc.T("engines"));
        _stats.Row("t", Loc.T("stat_temp")).Row("l", Loc.T("stat_load")).Row("p", Loc.T("stat_power"));

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _gauge.Margin = new Thickness(0, 0, 26, 0);
        _gauge.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(_gauge);
        var right = UI.V(_kv, _stats);
        Grid.SetColumn(right, 1);
        top.Children.Add(right);

        var graphs = UI.Cols(3, UI.Card(_util, "load", margin: 4), UI.Card(_temp, "temp", margin: 4), UI.Card(_vram, "vram", margin: 4));
        graphs.Margin = new Thickness(-4, 14, -4, -4);
        var content = UI.V(_title.M(0, 0, 0, 14), top, graphs);
        var card = UI.Card(content, null, i0(index));
        Background = null;
        Child = card;
        Margin = new Thickness(0);
    }

    private static Brush i0(int i) => i == 0 ? Theme.BrandGradient() : Theme.Ice;

    public void Update(MonitorState st, GpuData? g)
    {
        Visibility = g is null ? Visibility.Collapsed : Visibility.Visible;
        if (g is null) return;
        var d = st.Snapshot!;
        var ui = _s.Ui;
        _title.Text = g.Name + "   ·   " + g.Vendor.ToUpperInvariant();
        _gauge.Value = g.Util;
        _gauge.Override = g.Util is null ? "n/d" : null;
        _kv.Set("driver", g.Driver);
        _kv.Set("util", Fmt.V(g.Util, "0", " %"));
        _kv.Set("temp", Fmt.V(g.Temp, "0", " °C"), Theme.Level(g.Temp, ui.GpuWarn - 20, ui.GpuWarn));
        _kv.Set("hot", Fmt.V(g.Hotspot, "0", " °C"));
        _kv.Set("mj", Fmt.V(g.MemJunction, "0", " °C"));
        _kv.Set("core", Fmt.V(g.Core, "0", " MHz"));
        _kv.Set("mem", Fmt.V(g.Mem, "0", " MHz"));
        _kv.Set("power", g.Power is null ? null : g.Power.Value.ToString("0") + " W" + (g.Limit is double l ? $" / {l:0} W" : ""));
        _kv.Set("fan", g.Fan is not null ? Fmt.V(g.Fan, "0", " %") + (g.FanRpm is double r ? $"  ({r:0} RPM)" : "") : g.FanRpm is double r2 ? $"{r2:0} RPM" : null);
        _kv.Set("vram", g.VramUsed is null ? null : $"{g.VramUsed:0}" + (g.VramTotal is double vt ? $" / {vt:0}" : "") + " MB");
        _kv.Set("eng", EnginesText(g.Engines));
        _util.Set(st.Series($"g{_i}_util"));
        _temp.Set(st.Series($"g{_i}_temp"), st.Series($"g{_i}_hot"));
        _vram.Set(st.Series($"g{_i}_vram"));
        _stats.Set("t", PageUtil.Ranged(d.Stats, $"g{_i}_temp", " °C"));
        _stats.Set("l", PageUtil.Ranged(d.Stats, $"g{_i}_util", " %"));
        _stats.Set("p", PageUtil.Ranged(d.Stats, $"g{_i}_power", " W"));
    }

    private static readonly Dictionary<string, string> EngLabel = new()
    {
        ["3d"] = "3D", ["compute"] = "Compute", ["copy"] = "Copy", ["videodecode"] = "Decode",
        ["videoencode"] = "Encode", ["videoprocessing"] = "VideoProc", ["vr"] = "VR", ["security"] = "Sec",
    };

    private static string? EnginesText(Dictionary<string, double>? e)
    {
        if (e is null || e.Count == 0) return null;
        var top = e.Where(x => x.Value >= 1).OrderByDescending(x => x.Value).Take(4)
                   .Select(x => $"{(EngLabel.TryGetValue(x.Key, out var n) ? n : x.Key)} {x.Value:0}%").ToList();
        return top.Count > 0 ? string.Join("  ", top) : "idle";
    }
}

public sealed class GpuPage : PageBase
{
    private readonly GpuPanel[] _panels;
    private readonly TextBlock _none = UI.T("", 14, Theme.Text, wrap: true);
    private readonly Border _noneCard;

    public GpuPage(AppServices s)
    {
        _panels = new[] { new GpuPanel(0, s), new GpuPanel(1, s) };
        _none.Text = Loc.T("no_gpu") + "\n\n" + Loc.T("gpu_hint");
        _noneCard = UI.Card(_none, null, Theme.Orange);
        Body.Children.Add(_noneCard);
        foreach (var p in _panels) Body.Children.Add(p);
        var hint = UI.Dim(Loc.T("gpu_hint"), 12);
        hint.Margin = new Thickness(10, 4, 10, 0);
        Body.Children.Add(hint);
    }

    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        _noneCard.Visibility = d.Gpus.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < _panels.Length; i++)
            _panels[i].Update(st, i < d.Gpus.Count ? d.Gpus[i] : null);
    }
}

// =====================================================================================================
public sealed class RamPage : PageBase
{
    private readonly Gauge _gauge = new() { Diameter = 170, Caption = "RAM" };
    private readonly KvList _kv = new();
    private readonly Graph _graph = new() { FixedMax = 100, GraphHeight = 130, Accent = Theme.Gold };
    private readonly StackPanel _procs = new();
    private readonly MeterBar _swapBar = new() { BarHeight = 8, Fixed = Theme.Ice };

    public RamPage(AppServices s)
    {
        _kv.Row("used", Loc.T("ram_used")).Row("free", Loc.T("ram_free")).Row("total", Loc.T("ram_total")).Row("swap", Loc.T("swap"));
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _gauge.Margin = new Thickness(0, 0, 26, 0);
        row.Children.Add(_gauge);
        var right = UI.V(_kv, _swapBar.M(0, 4));
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        Body.Children.Add(UI.Card(row, "ram_usage", Theme.BrandGradient()));
        Body.Children.Add(UI.Cols(2, UI.Card(_graph, "ram_usage"), UI.Card(_procs, "top_mem")));
    }

    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        var r = d.Ram;
        _gauge.Value = r.Pct;
        _kv.Set("used", PageUtil.Gb(r.Used));
        _kv.Set("free", PageUtil.Gb(r.Avail));
        _kv.Set("total", PageUtil.Gb(r.Total));
        _kv.Set("swap", $"{Fmt.Bytes(r.SwapUsed)} / {Fmt.Bytes(r.SwapTotal)}");
        _swapBar.Value = r.SwapPct;
        _graph.Set(st.Series("ram"));
        PageUtil.FillProcs(_procs, d.Procs.Memory, v => Fmt.Bytes(v), Theme.Gold);
    }
}

// =====================================================================================================
public sealed class IoPage : PageBase
{
    private readonly StackPanel _disks = new();
    private readonly Graph _disk = new() { Unit = " MB/s", Format = "0.0", GraphHeight = 120, Label1 = "R", Label2 = "W" };
    private readonly Graph _net = new() { Unit = " MB/s", Format = "0.00", GraphHeight = 120, Accent = Theme.Mint, Label1 = "↓", Label2 = "↑" };
    private readonly KvList _kv = new();
    private int _diskCount = -1;
    private readonly List<(TextBlock Text, MeterBar Bar)> _rows = new();

    public IoPage(AppServices s)
    {
        Body.Children.Add(UI.Card(_disks, "disks", Theme.BrandGradient()));
        Body.Children.Add(UI.Cols(2, UI.Card(_disk, "disk_rw"), UI.Card(_net, "net")));
        _kv.Row("r", Loc.T("read")).Row("w", Loc.T("write")).Row("dn", Loc.T("down")).Row("up", Loc.T("up")).Row("batt", Loc.T("battery"));
        Body.Children.Add(UI.Card(_kv, "details"));
    }

    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        if (d.Disks.Count != _diskCount)
        {
            _diskCount = d.Disks.Count;
            _disks.Children.Clear();
            _rows.Clear();
            foreach (var _ in d.Disks)
            {
                var t = UI.T("", 12.5, Theme.Text, mono: true);
                var bar = new MeterBar { BarHeight = 8, Warn = 80, Crit = 95 };
                _disks.Children.Add(t);
                _disks.Children.Add(bar.M(0, 5, 0, 12));
                _rows.Add((t, bar));
            }
        }
        for (int i = 0; i < d.Disks.Count && i < _rows.Count; i++)
        {
            var x = d.Disks[i];
            _rows[i].Text.Text = $"{x.Mount}   {Fmt.Bytes(x.Used)} / {Fmt.Bytes(x.Total)}   ({x.Pct:0}%)";
            _rows[i].Bar.Value = x.Pct;
        }
        _disk.Set(st.Series("disk_r"), st.Series("disk_w"));
        _net.Set(st.Series("net_dn"), st.Series("net_up"));
        var io = d.Io;
        _kv.Set("r", Fmt.Bytes(io.Read) + "/s");
        _kv.Set("w", Fmt.Bytes(io.Write) + "/s");
        _kv.Set("dn", Fmt.Bytes(io.Down) + "/s");
        _kv.Set("up", Fmt.Bytes(io.Up) + "/s");
        _kv.Set("batt", d.Battery is { } b ? $"{b.Pct:0}% ({Loc.T(b.Plugged ? "charging" : "on_batt")})" : Loc.T("none"));
    }
}
