using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverTool.App.Controls;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;
using OverTool.Core.Optimization;

namespace OverTool.App.Pages;

// =====================================================================================================
public sealed class FpsPage : PageBase
{
    private readonly AppServices _s;
    private readonly ActionButton _btn;
    private readonly TextBlock _status = UI.T("", 12.5, Theme.Orange, wrap: true);
    private readonly Gauge _gauge = new() { Diameter = 170, Caption = "FPS", Max = 240, Warn = 9999, Crit = 99999 };
    private readonly KvList _kv = new();
    private readonly Graph _fps = new() { GraphHeight = 120, Format = "0" };
    private readonly Graph _ft = new() { GraphHeight = 120, Unit = " ms", Format = "0.0", Accent = Theme.Orange };

    public FpsPage(AppServices s)
    {
        _s = s;
        _gauge.Unit = "";
        _btn = new ActionButton(Loc.T("fps_start"), solid: true);
        _btn.Click += Toggle;
        _kv.Row("game", Loc.T("game")).Row("avg", Loc.T("fps_avg")).Row("low", Loc.T("fps_low"))
           .Row("ft", Loc.T("frametime")).Row("fg", Loc.T("fg"));

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _gauge.Margin = new Thickness(0, 0, 26, 0);
        row.Children.Add(_gauge);
        var right = UI.V(_btn.M(0, 0, 0, 14), _kv, _status);
        right.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        Body.Children.Add(UI.Card(row, "fps_title", Theme.BrandGradient()));
        Body.Children.Add(UI.Cols(2, UI.Card(_fps, "fps_graph"), UI.Card(_ft, "ft_graph")));
        _btn.HorizontalAlignment = HorizontalAlignment.Left;
    }

    private void Toggle()
    {
        var f = _s.Monitor.Fps;
        if (f.Active) f.Stop();
        else if (!f.Start()) _status.Text = Loc.T("fps_missing");
    }

    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        var f = d.Fps;
        _btn.SetText(Loc.T(f.Active ? "fps_stop" : "fps_start"));
        _btn.SetAccent(f.Active ? Theme.Red : Theme.Yellow);
        _btn.Solid = !f.Active;
        if (!f.Active)
            _status.Text = f.Error.Length > 0 ? (f.Error == "missing" ? Loc.T("fps_missing") : Loc.T("fps_error") + f.Error)
                          : _s.Monitor.Fps.Available ? "" : Loc.T("fps_missing");
        else
            _status.Text = f.Fps is null ? Loc.T("fps_wait") : "";
        _gauge.Value = f.Fps;
        _gauge.Override = f.Fps is null ? "--" : null;
        _kv.Set("game", f.Process);
        _kv.Set("avg", Fmt.V(f.Average, "0"));
        _kv.Set("low", Fmt.V(f.Low1, "0"));
        _kv.Set("ft", Fmt.V(f.FrameTime, "0.0", " ms"));
        _kv.Set("fg", d.Foreground);
        _fps.Set(st.Series("fps"));
        _ft.Set(st.Series("ft"));
    }
}

// =====================================================================================================
public sealed class SensorsPage : PageBase
{
    private readonly AppServices _s;
    private readonly TextBox _search = new();
    private readonly TextBlock _source = UI.Dim("", 12);
    private readonly StackPanel _list = new();
    private readonly Dictionary<string, TextBlock[]> _cells = new();
    private string _signature = "";

    public SensorsPage(AppServices s)
    {
        _s = s;
        _search.Background = Theme.Card2;
        _search.Foreground = Theme.Text;
        _search.CaretBrush = Theme.Yellow;
        _search.BorderBrush = Theme.Line2;
        _search.FontSize = 13;
        _search.Padding = new Thickness(10, 7, 10, 7);
        _search.Width = 300;
        _search.HorizontalAlignment = HorizontalAlignment.Left;
        _search.ToolTip = Loc.T("sens_search");
        _search.TextChanged += (_, _) => _signature = "";

        var reset = new ActionButton(Loc.T("sens_reset")) { Accent = Theme.Orange };
        reset.Click += () => _s.Monitor.Stats.Reset();

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false };
        DockPanel.SetDock(_search, Dock.Left);
        bar.Children.Add(_search);
        DockPanel.SetDock(reset, Dock.Right);
        bar.Children.Add(reset);

        Body.Children.Add(UI.Card(UI.V(bar, _source, _list.M(0, 10, 0, 0)), "sensors"));
    }

    private static Grid Row(string[] cols, bool header, Brush fg)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 3) };
        double[] w = { 0, 100, 110, 90, 90, 90 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 1; i < w.Length; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w[i]) });
        for (int i = 0; i < cols.Length; i++)
        {
            var t = UI.T(cols[i], 12, i == 0 && !header ? Theme.Text : fg, bold: header, mono: i > 1);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            if (i > 1) t.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t, i);
            g.Children.Add(t);
        }
        return g;
    }

    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        var sens = d.Sensors;
        _source.Text = sens.All.Count == 0 ? Loc.T("sens_none") : Loc.T("src_lhm");
        string filter = _search.Text.Trim();
        var rows = sens.All.Where(r => filter.Length == 0 || r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                       || r.Group.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                       || r.Type.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        string sig = rows.Count + "|" + filter + "|" + (rows.Count > 0 ? rows[0].Id + rows[^1].Id : "");
        if (sig != _signature)
        {
            _signature = sig;
            _list.Children.Clear();
            _cells.Clear();
            if (rows.Count > 0)
                _list.Children.Add(Row(new[] { Loc.T("sens_name"), Loc.T("sens_type"), Loc.T("sens_val"), Loc.T("sens_min"), Loc.T("sens_max"), Loc.T("sens_avg") }, true, Theme.Mute));
            string? group = null;
            foreach (var r in rows)
            {
                if (r.Group != group)
                {
                    group = r.Group;
                    _list.Children.Add(UI.T(group.ToUpperInvariant(), 11, Theme.Yellow, bold: true).M(0, 12, 0, 6));
                }
                var g = Row(new[] { r.Name, r.Type, "", "", "", "" }, false, Theme.Dim);
                _list.Children.Add(g);
                _cells[r.Id] = g.Children.Cast<TextBlock>().ToArray();
            }
        }
        foreach (var r in rows)
        {
            if (!_cells.TryGetValue(r.Id, out var c) || c.Length < 6) continue;
            c[2].Text = SensorParser.Format(r.Type, r.Value);
            c[2].Foreground = Theme.Text;
            if (d.Stats.TryGetValue("s:" + r.Id, out var s))
            {
                c[3].Text = SensorParser.Format(r.Type, s.Min);
                c[4].Text = SensorParser.Format(r.Type, s.Max);
                c[5].Text = SensorParser.Format(r.Type, s.Avg);
            }
        }
    }
}

// =====================================================================================================
public sealed class SettingsPage : PageBase
{
    private readonly AppServices _s;
    private readonly TextBlock _report = UI.T("", 12, Theme.Mint, wrap: true);
    private readonly TextBlock _sysinfo = UI.Dim("", 12);

    public SettingsPage(AppServices s)
    {
        _s = s;
        var ui = s.Ui;

        // ---- generale
        var lang = new Segmented(new[] { ("it", "Italiano"), ("en", "English") }, Loc.Lang);
        lang.Changed += k => _s.SetLanguage(k);
        var interval = new Segmented(new[] { ("0.5", "0.5 s"), ("1", "1 s"), ("2", "2 s"), ("5", "5 s") }, ui.Interval.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
        interval.Changed += k =>
        {
            ui.Interval = double.Parse(k, System.Globalization.CultureInfo.InvariantCulture);
            _s.Monitor.Interval = ui.Interval;
            _s.Save();
        };
        var eco = new ToggleSwitch { IsOn = ui.EcoBackground, Accent = Theme.Mint };
        eco.Changed += () => { ui.EcoBackground = eco.IsOn; _s.Save(); _s.PowerChanged(); };
        var light = new ToggleSwitch { IsOn = ui.LightMode, Accent = Theme.Mint };
        light.Changed += () => { ui.LightMode = light.IsOn; _s.Monitor.LightMode = light.IsOn; _s.Save(); _s.PowerChanged(); };
        var general = UI.V(UI.Dim(Loc.T("st_lang")), lang.M(0, 6, 0, 14), UI.Dim(Loc.T("st_refresh")), interval.M(0, 6, 0, 12),
            UI.ToggleRow(eco, Loc.T("st_eco"), Loc.T("st_eco_d")), UI.ToggleRow(light, Loc.T("st_light"), Loc.T("st_light_d")));
        lang.HorizontalAlignment = HorizontalAlignment.Left;
        interval.HorizontalAlignment = HorizontalAlignment.Left;

        // ---- allarmi
        var cw = new SliderEx { Min = 60, Max = 105, Step = 1, Value = ui.CpuWarn, Format = "{0:0}°C", Accent = Theme.Orange };
        var gw = new SliderEx { Min = 60, Max = 105, Step = 1, Value = ui.GpuWarn, Format = "{0:0}°C", Accent = Theme.Red };
        var beep = new ToggleSwitch { IsOn = ui.Beep };
        cw.ValueChanged += v => { ui.CpuWarn = (int)v; _s.Save(); };
        gw.ValueChanged += v => { ui.GpuWarn = (int)v; _s.Save(); };
        beep.Changed += () => { ui.Beep = beep.IsOn; _s.Save(); };
        var alerts = UI.V(UI.Dim(Loc.T("st_cpu_warn")), cw, UI.Dim(Loc.T("st_gpu_warn")).M(0, 8, 0, 0), gw, UI.ToggleRow(beep, Loc.T("st_beep")).M(0, 10, 0, 0));

        // ---- overlay
        var ov = ui.Overlay;
        var alpha = new SliderEx { Min = 30, Max = 100, Step = 5, Value = ov.Alpha, Format = "{0:0} %", Accent = Theme.Gold };
        alpha.ValueChanged += v => { ov.Alpha = (int)v; _s.Save(); _s.OverlayConfigChanged(); };
        var overlay = UI.V(UI.Dim(Loc.T("st_alpha")), alpha);
        foreach (var (key, get, set) in new (string, Func<bool>, Action<bool>)[]
        {
            ("fps", () => ov.Fps, v => ov.Fps = v), ("cpu", () => ov.Cpu, v => ov.Cpu = v),
            ("gpu", () => ov.Gpu, v => ov.Gpu = v), ("ram", () => ov.Ram, v => ov.Ram = v),
        })
        {
            var t = new ToggleSwitch { IsOn = get(), Accent = Theme.Gold };
            t.Changed += () => { set(t.IsOn); _s.Save(); _s.OverlayConfigChanged(); };
            overlay.Children.Add(UI.ToggleRow(t, Loc.T("st_ov_" + key)));
        }

        // ---- sistema
        var auto = new ToggleSwitch { IsOn = Autostart.Enabled(), Accent = Theme.Mint };
        auto.Changed += () =>
        {
            bool want = auto.IsOn;
            if (want && UI.Ask(Loc.T("st_autostart_confirm")) != MessageBoxResult.OK) { auto.IsOn = false; return; }
            var err = Autostart.Set(want, ui.StartMinimized);
            if (err.Length > 0) { auto.IsOn = !want; UI.Warn(Loc.T("opt_err") + err); }
        };
        var minimized = new ToggleSwitch { IsOn = ui.StartMinimized, Accent = Theme.Mint };
        minimized.Changed += () =>
        {
            ui.StartMinimized = minimized.IsOn;
            _s.Save();
            if (Autostart.Enabled()) Autostart.Set(true, ui.StartMinimized);   // aggiorna il comando registrato
        };
        var sensors = new ToggleSwitch { IsOn = ui.UseSensors, Accent = Theme.Mint };
        sensors.Changed += () => { ui.UseSensors = sensors.IsOn; _s.Save(); };

        var bReport = new ActionButton(Loc.T("st_report")) { Accent = Theme.Ice };
        bReport.Click += ExportReport;
        var bData = new ActionButton(Loc.T("st_open_data"));
        bData.Click += () => OpenPath(AppInfo.DataDir);
        var bLog = new ActionButton(Loc.T("st_open_log"));
        bLog.Click += () =>
        {
            if (File.Exists(AppInfo.ErrorLog)) OpenPath(AppInfo.ErrorLog);
            else _report.Text = Loc.T("st_no_log");
        };
        var buttons = UI.H(bReport.M(0, 0, 8, 0), bData.M(0, 0, 8, 0), bLog);
        var system = UI.V(
            UI.ToggleRow(auto, Loc.T("st_autostart"), Loc.T("st_autostart_d")),
            UI.ToggleRow(minimized, Loc.T("st_minimized"), Loc.T("st_minimized_d")),
            UI.ToggleRow(sensors, Loc.T("st_sensors"), Loc.T("st_sensors_d")),
            buttons.M(0, 10, 0, 0), UI.Dim(Loc.T("st_report_d")).M(0, 10, 0, 0), _report);
        if (AppInfo.IsWindows && !Sys.IsAdmin())
        {
            var adm = new ActionButton(Loc.T("admin"), solid: true) { HorizontalAlignment = HorizontalAlignment.Left };
            adm.Click += () => _s.RestartAsAdmin();
            system.Children.Add(adm.M(0, 14, 0, 0));
        }

        // ---- informazioni
        var about = new Grid();
        about.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        about.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var logo = new Image { Width = 190, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 20, 0) };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        try { logo.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")); } catch (Exception) { /* risorsa mancante */ }
        about.Children.Add(logo);
        var info = UI.V(UI.T("v" + AppInfo.Version, 13, Theme.Yellow, bold: true), UI.Dim(Loc.T("st_tag")).M(0, 2, 0, 8), _sysinfo);
        var repo = new ActionButton(Loc.T("st_github")) { HorizontalAlignment = HorizontalAlignment.Left };
        repo.Click += () => OpenPath(AppInfo.RepoUrl);
        info.Children.Add(repo.M(0, 12, 0, 0));
        Grid.SetColumn(info, 1);
        about.Children.Add(info);
        var aboutCard = UI.V(about, UI.T(Loc.T("st_license"), 11, Theme.Mute, wrap: true).M(0, 12, 0, 0));

        Body.Children.Add(UI.Cols(2,
            UI.V(UI.Card(general, "st_general"), UI.Card(alerts, "st_alerts"), UI.Card(overlay, "st_overlay")),
            UI.V(UI.Card(system, "st_system"), UI.Card(aboutCard, null, Theme.BrandGradient()))));
    }

    private static void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) { Logger.Error(e, "open path"); }
    }

    private void ExportReport()
    {
        try
        {
            var text = ReportBuilder.Build(_s.Monitor.State.Snapshot, _s.Overclock, _s.Optimizer);
            var path = ReportBuilder.Save(text);
            _report.Text = Loc.T("st_saved_report") + path;
            OpenPath(AppInfo.ReportDir);
        }
        catch (Exception e)
        {
            UI.Warn(Loc.T("opt_err") + e.Message);
        }
    }

    public override void Refresh(MonitorState st)
    {
        if (st.Snapshot is not { } d) return;
        string gpu = d.Gpus.Count > 0 ? d.Gpus[0].Name : Loc.T("no_gpu");
        _sysinfo.Text = $"{SystemInfo.OsDescription()}\n{d.Cpu.Name}\n{gpu}\nRAM {d.Ram.Total / 1073741824.0:0} GB   .NET {Environment.Version}";
    }
}
