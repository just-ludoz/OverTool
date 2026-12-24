using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OverTool.App.Controls;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;
using OverTool.Core.Optimization;

namespace OverTool.App.Pages;

/// <summary>Ottimizzazione di Windows: automatica con un clic oppure voce per voce, sempre reversibile.</summary>
public sealed class OptimizePage : PageBase
{
    private readonly AppServices _s;
    private readonly OptEngine _eng;
    private readonly Gauge _gauge = new() { Diameter = 170, Caption = "" };
    private readonly TextBlock _status = UI.T("", 12.5, Theme.Orange, wrap: true);
    private readonly TextBlock _score = UI.Dim("", 12.5, false);
    private readonly Dictionary<string, ToggleSwitch> _toggles = new();
    private readonly StackPanel _startup = new();
    private readonly ActionButton _auto;
    private bool _busy;

    public OptimizePage(AppServices s)
    {
        _s = s;
        _eng = s.Optimizer;

        // ---- ottimizzazione automatica
        _auto = new ActionButton(Loc.T("opt_auto_btn"), solid: true) { FontSize = 14, ButtonHeight = 46, PadX = 30, Accent = Theme.Yellow };
        _auto.Click += () => _ = AutoAsync();
        var restore = new ActionButton(Loc.T("opt_restore")) { ButtonHeight = 46, Accent = Theme.Orange };
        restore.Click += RestoreAll;
        var scan = new ActionButton(Loc.T("opt_scan")) { ButtonHeight = 46, Accent = Theme.Silver };
        scan.Click += () => _ = RescanAsync();

        var texts = UI.V(
            UI.T(Loc.T("opt_auto_title"), 20, Theme.Text, bold: true),
            UI.Dim(Loc.T("opt_auto_desc"), 13).M(0, 4, 0, 12),
            UI.H(_auto.M(0, 0, 10, 0), restore.M(0, 0, 10, 0), scan),
            _status.M(0, 10, 0, 0), _score);
        if (!AppInfo.IsWindows) texts.Children.Add(UI.T(Loc.T("opt_not_win"), 12.5, Theme.Red));
        else if (!Sys.IsAdmin()) texts.Children.Add(UI.Dim(Loc.T("opt_admin_note"), 12));

        var hero = new Grid();
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _gauge.Margin = new Thickness(0, 0, 26, 0);
        _gauge.VerticalAlignment = VerticalAlignment.Center;
        hero.Children.Add(_gauge);
        texts.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(texts, 1);
        hero.Children.Add(texts);
        Body.Children.Add(UI.Card(hero, null, Theme.BrandGradient()));

        // ---- impostazioni singole
        foreach (var (group, key) in new[] { ("power", "opt_g_power"), ("gaming", "opt_g_gaming"), ("visual", "opt_g_visual") })
        {
            var host = new StackPanel();
            foreach (var tw in _eng.Tweaks.Where(t => t.Group == group)) host.Children.Add(TweakRow(tw));
            Body.Children.Add(UI.Card(host, key));
        }

        // ---- app all'avvio
        Body.Children.Add(UI.Card(UI.V(UI.Dim(Loc.T("opt_startup_note"), 12).M(0, 0, 0, 8), _startup), "opt_g_startup"));

        // ---- pulizia e memoria
        var cells = new List<UIElement>();
        foreach (var kind in new[] { "temp", "recycle", "dns", "ram" })
        {
            var b = new ActionButton(Loc.T("opt_clean_" + kind)) { Accent = Theme.Ice, HorizontalAlignment = HorizontalAlignment.Left };
            string k = kind;
            b.Click += () => _ = CleanAsync(k);
            cells.Add(new Border
            {
                Background = Theme.Card2, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Margin = new Thickness(4), Padding = new Thickness(14, 12, 14, 12),
                Child = UI.V(b, UI.Dim(Loc.T($"opt_clean_{kind}_d"), 12).M(0, 8, 0, 0)),
            });
        }
        Body.Children.Add(UI.Card(UI.Cols(2, cells.ToArray()), "opt_g_clean"));
    }

    // ---------------------------------------------------------------- righe
    private UIElement TweakRow(Tweak tw)
    {
        var toggle = new ToggleSwitch { Accent = Theme.Yellow, IsEnabled = AppInfo.IsWindows };
        _toggles[tw.Id] = toggle;
        toggle.Changed += () => _ = OnToggleAsync(tw, toggle);

        var tags = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        void AddTag(string key, Brush c) => tags.Children.Add(new Tag(Loc.T(key), c).M(0, 0, 6, 0));
        if (tw.NeedsAdmin) AddTag("opt_tag_admin", Theme.Amber);
        if (tw.NeedsReboot) AddTag("opt_tag_reboot", Theme.Ice);
        if (tw.NeedsLogout) AddTag("opt_tag_logout", Theme.Ice);
        if (tw.Risk == TweakRisk.Variable) AddTag("opt_tag_med", Theme.Orange);

        var col = UI.V(UI.T(Loc.T("opt_t_" + tw.Id), 13.5, Theme.Text, bold: true, wrap: true), UI.Dim(Loc.T("opt_d_" + tw.Id), 12));
        if (tags.Children.Count > 0) col.Children.Add(tags);

        var g = new Grid { Margin = new Thickness(0, 6, 0, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toggle.VerticalAlignment = VerticalAlignment.Top;
        toggle.Margin = new Thickness(0, 0, 14, 0);
        g.Children.Add(toggle);
        Grid.SetColumn(col, 1);
        g.Children.Add(col);
        return g;
    }

    // ---------------------------------------------------------------- scansione
    public override void OnShown() => _ = RescanAsync();

    private async Task RescanAsync()
    {
        if (!AppInfo.IsWindows) return;
        var states = await Task.Run(() => _eng.Tweaks.ToDictionary(t => t.Id, t => _eng.State(t)));
        int on = 0;
        foreach (var (id, st) in states)
        {
            if (_toggles.TryGetValue(id, out var t)) { t.IsOn = st == true; t.IsEnabled = st is not null || _eng.HasBackup(_eng.Tweaks.First(x => x.Id == id)); }
            if (st == true) on++;
        }
        int total = _eng.Tweaks.Count;
        double pct = total > 0 ? on * 100.0 / total : 0;
        _gauge.Value = pct;
        _gauge.Warn = 1e9; _gauge.Crit = 1e9;   // piu' alto e' meglio: sempre giallo
        _score.Text = $"{Loc.T("opt_score")}: {on} / {total}";
        _s.OptScore = (on, total);

        var list = await Task.Run(Cleanup.StartupList);
        BuildStartup(list);
    }

    private void BuildStartup(List<StartupItem> list)
    {
        _startup.Children.Clear();
        if (list.Count == 0)
        {
            _startup.Children.Add(UI.Dim(Loc.T("opt_startup_empty"), 12.5));
            return;
        }
        foreach (var item in list.Take(14))
        {
            var t = new ToggleSwitch { IsOn = item.Enabled, Accent = Theme.Yellow };
            var it = item;
            t.Changed += async () =>
            {
                if (it.Hive == "HKLM" && AppInfo.IsWindows && !Sys.IsAdmin()) { UI.Warn(Loc.T("opt_need_admin")); t.IsOn = !t.IsOn; return; }
                var err = await Task.Run(() => Cleanup.StartupSet(it.Hive, it.Name, t.IsOn));
                if (err.Length > 0) { UI.Warn(Loc.T("opt_err") + err); t.IsOn = !t.IsOn; }
            };
            var cmd = UI.T(item.Command, 11, Theme.Mute, mono: true);
            cmd.TextTrimming = TextTrimming.CharacterEllipsis;
            var col = UI.V(UI.T(item.Name, 13, Theme.Text, bold: true), cmd);
            var g = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            t.Margin = new Thickness(0, 0, 14, 0);
            g.Children.Add(t);
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            _startup.Children.Add(g);
        }
        if (list.Count > 14) _startup.Children.Add(UI.Dim(Loc.T("opt_startup_more") + (list.Count - 14), 12));
    }

    // ---------------------------------------------------------------- singola impostazione
    private async Task OnToggleAsync(Tweak tw, ToggleSwitch toggle)
    {
        bool want = toggle.IsOn;
        if (_busy) { toggle.IsOn = !want; return; }
        if (want && tw.Risk == TweakRisk.Variable && UI.Ask(Loc.T("opt_confirm_med"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            toggle.IsOn = false;
            return;
        }
        if (tw.NeedsAdmin && AppInfo.IsWindows && !Sys.IsAdmin())
        {
            UI.Warn(Loc.T("opt_need_admin"));
            toggle.IsOn = !want;
            return;
        }
        _busy = true;
        _status.Foreground = Theme.Orange;
        _status.Text = Loc.T("opt_working");
        string err = await Task.Run(() => want ? _eng.Apply(tw) : _eng.Revert(tw));
        _busy = false;
        if (err.Length > 0)
        {
            toggle.IsOn = !want;
            _status.Foreground = Theme.Red;
            _status.Text = Loc.T("opt_err") + err;
        }
        else
        {
            _status.Foreground = Theme.Mint;
            _status.Text = Loc.T("opt_done") + (tw.NeedsReboot ? " " + Loc.T("opt_reboot") : tw.NeedsLogout ? " " + Loc.T("opt_logout") : "");
        }
        await RescanAsync();
    }

    // ---------------------------------------------------------------- "Ottimizza ora"
    private async Task AutoAsync()
    {
        if (_busy || !AppInfo.IsWindows) return;
        _busy = true;
        var plan = await Task.Run(_eng.PlanAuto);
        _busy = false;
        string Title(Tweak t) => Loc.T("opt_t_" + t.Id);
        if (plan.ToApply.Count == 0)
        {
            var none = Loc.T("opt_auto_none");
            if (plan.Skipped.Count > 0) none += "\n\n" + Loc.T("opt_auto_skipped") + "\n" + string.Join("\n", plan.Skipped.Select(x => $"  - {Title(x.Tweak)} ({Loc.T(x.ReasonKey)})"));
            UI.Info(none);
            return;
        }
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Loc.T("opt_auto_confirm"));
        foreach (var t in plan.ToApply) sb.AppendLine("  + " + Title(t));
        if (plan.AlreadyActive.Count > 0)
        {
            sb.AppendLine().AppendLine(Loc.T("opt_auto_already"));
            foreach (var t in plan.AlreadyActive) sb.AppendLine("  = " + Title(t));
        }
        if (plan.Skipped.Count > 0)
        {
            sb.AppendLine().AppendLine(Loc.T("opt_auto_skipped"));
            foreach (var (t, reason) in plan.Skipped) sb.AppendLine($"  - {Title(t)} ({Loc.T(reason)})");
        }
        sb.AppendLine().Append(Loc.T("opt_auto_ask"));
        if (UI.Ask(sb.ToString()) != MessageBoxResult.OK) return;

        _busy = true;
        _status.Foreground = Theme.Orange;
        _status.Text = Loc.T("opt_working");
        var res = await Task.Run(() => _eng.RunAuto(plan.ToApply));
        _busy = false;

        var rep = new System.Text.StringBuilder();
        rep.AppendLine($"{Loc.T("opt_r_ok")}: {res.Applied.Count}");
        foreach (var t in res.Applied) rep.AppendLine("  + " + Title(t));
        if (res.Failed.Count > 0)
        {
            rep.AppendLine().AppendLine($"{Loc.T("opt_r_fail")}: {res.Failed.Count}");
            foreach (var (t, err) in res.Failed) rep.AppendLine($"  ! {Title(t)}: {err}");
        }
        rep.AppendLine().Append($"{Loc.T("opt_r_temp")}: {Fmt.Bytes(res.FreedBytes)}");
        _status.Foreground = res.Failed.Count == 0 ? Theme.Mint : Theme.Orange;
        _status.Text = Loc.T("opt_report");
        UI.Info(rep.ToString());
        await RescanAsync();
    }

    private void RestoreAll()
    {
        if (!_eng.AnyBackup) { UI.Info(Loc.T("opt_restore_none")); return; }
        if (UI.Ask(Loc.T("opt_restore_confirm")) != MessageBoxResult.OK) return;
        var (done, errs) = _eng.RestoreAll();
        if (errs.Count > 0) UI.Warn(Loc.T("opt_err") + "\n" + string.Join("\n", errs));
        else UI.Info(Loc.T("opt_restore_done"));
        _ = RescanAsync();
    }

    // ---------------------------------------------------------------- pulizia
    private async Task CleanAsync(string kind)
    {
        if (_busy) return;
        if (kind == "recycle" && UI.Ask(Loc.T("opt_recycle_confirm"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        _busy = true;
        _status.Foreground = Theme.Orange;
        _status.Text = Loc.T("opt_working");
        string result = Loc.T("opt_done");
        bool ok = true;
        try
        {
            switch (kind)
            {
                case "temp":
                    result += $" {Fmt.Bytes(await Task.Run(Cleanup.CleanTemp))} {Loc.T("opt_freed")}";
                    break;
                case "recycle":
                    {
                        var err = await Task.Run(Cleanup.EmptyRecycleBin);
                        if (err.Length > 0) { ok = false; result = Loc.T("opt_err") + err; }
                        break;
                    }
                case "dns":
                    {
                        var err = await Task.Run(Cleanup.FlushDns);
                        if (err.Length > 0) { ok = false; result = Loc.T("opt_err") + err; }
                        break;
                    }
                case "ram":
                    {
                        var (freed, n) = await Task.Run(Cleanup.TrimRam);
                        result += $" {Fmt.Bytes(freed)} {Loc.T("opt_freed")}  ({Loc.T("opt_ram_result")} {n})";
                        break;
                    }
            }
        }
        catch (Exception e)
        {
            ok = false;
            result = Loc.T("opt_err") + e.Message;
            Logger.Error(e, "clean " + kind);
        }
        _busy = false;
        _status.Foreground = ok ? Theme.Mint : Theme.Red;
        _status.Text = result;
    }

    public override void Refresh(MonitorState state) { }
}
