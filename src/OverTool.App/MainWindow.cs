using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OverTool.App.Controls;
using OverTool.App.Pages;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;
using OverTool.Core.Optimization;

namespace OverTool.App;

public sealed class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint type);

    private static readonly (string Key, string? Group)[] Nav =
    {
        ("dash", "nav_g_monitor"), ("ai", null), ("cpu", null), ("gpu", null), ("ram", null), ("io", null), ("fps", null), ("sens", null),
        ("opt", "nav_g_tools"), ("oc", null), ("settings", "nav_g_app"),
    };

    private readonly AppServices _s;
    private readonly DispatcherTimer _timer = new();
    private readonly Dictionary<string, PageBase> _pages = new();
    private readonly Dictionary<string, NavButton> _nav = new();
    private readonly ContentControl _host = new();
    private readonly TextBlock _title = UI.T("", 24, Theme.Text, bold: true);
    private readonly TextBlock _sub = UI.T("", 13, Theme.Dim);
    private readonly TextBlock _alert = UI.T("", 13, Theme.Red, bold: true);
    private ActionButton _btnOverlay = null!, _btnRec = null!;
    private OverlayWindow? _overlay;
    private string _cur = "dash";
    private bool _eco;
    private readonly bool _startMinimized;

    public MainWindow(AppServices s, bool startMinimized = false)
    {
        _s = s;
        _startMinimized = startMinimized;
        Title = $"{AppInfo.Name} {AppInfo.Version}";
        Background = Theme.Bg;
        MinWidth = 1120;
        MinHeight = 720;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/overtool.ico")); } catch (Exception) { /* risorsa mancante */ }

        var w = s.Settings.Window;
        if (w is { Width: > 600, Height: > 400 })
        {
            var area = SystemParameters.VirtualScreenWidth;
            Width = w.Width; Height = w.Height;
            Left = Math.Clamp(w.Left, SystemParameters.VirtualScreenLeft, Math.Max(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + area - 200));
            Top = Math.Clamp(w.Top, SystemParameters.VirtualScreenTop, Math.Max(SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 120));
            WindowStartupLocation = WindowStartupLocation.Manual;
            if (w.Maximized) WindowState = WindowState.Maximized;
        }
        else
        {
            Width = 1380; Height = 900;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        s.Navigate = ShowPage;
        s.SetLanguage = SetLanguage;
        s.ToggleOverlay = ToggleOverlay;
        s.RestartAsAdmin = RestartAsAdmin;
        s.OverlayConfigChanged = () => { _overlay?.ApplyConfig(); };
        s.PowerChanged = () => ApplyPower(ComputeEco());

        SourceInitialized += (_, _) => DarkTitleBar();
        StateChanged += (_, _) => OnStateChanged();
        Loaded += (_, _) => TrimLater(6000);   // dopo l'avvio la memoria di inizializzazione non serve piu'
        PreviewKeyDown += OnKey;
        Closing += (_, _) => OnClosing();

        Content = BuildRoot();
        var last = s.Settings.LastPage;
        ShowPage(last is not null && _pages.ContainsKey(last) ? last : "dash");

        if (_startMinimized) WindowState = WindowState.Minimized;
        _s.Monitor.LightMode = s.Ui.LightMode;
        _timer.Tick += (_, _) => Tick();
        ApplyPower(ComputeEco());
        _timer.Start();
    }

    // ---------------------------------------------------------------- risparmio energetico / leggerezza
    private bool Hidden => WindowState == WindowState.Minimized || !IsVisible;

    private static Demand DemandFor(string page) => page switch
    {
        "dash" or "cpu" or "ram" or "ai" => Demand.Processes | Demand.History,
        "gpu" => Demand.GpuEngines | Demand.History,
        "io" => Demand.Io | Demand.History,
        "fps" => Demand.History,
        "sens" => Demand.SensorStats,
        _ => Demand.None,
    };

    /// <summary>Risparmio attivo solo se nulla richiede dati in tempo reale.</summary>
    private bool ComputeEco() =>
        _s.Ui.EcoBackground && Hidden && _overlay is null && !_s.Monitor.Recording && !_s.Monitor.Fps.Active
        && _s.Overclock.FanMode == "auto" && !_s.Overclock.Dirty;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottling { public uint Version, ControlMask, StateMask; }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottling info, int size);

    /// <summary>EcoQoS (Windows 11) + priorita' ridotta: il sistema esegue OverTool sui core efficienti.</summary>
    private static void SetEfficiency(bool on)
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            var st = new PowerThrottling { Version = 1, ControlMask = on ? 1u : 0u, StateMask = on ? 1u : 0u };
            SetProcessInformation(me.Handle, 4, ref st, Marshal.SizeOf<PowerThrottling>());   // 4 = ProcessPowerThrottling
            me.PriorityClass = on ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal;
        }
        catch (Exception) { /* sistema o permessi non compatibili: nessun problema */ }
    }

    private void ApplyPower(bool eco)
    {
        bool changed = eco != _eco;
        _eco = eco;
        _s.Monitor.Eco = eco;
        _s.Monitor.LightMode = _s.Ui.LightMode;
        double seconds = eco ? HardwareMonitor.EcoInterval : Math.Max(_s.Ui.LightMode ? 2.0 : 0.5, _s.Ui.Interval);
        _timer.Interval = TimeSpan.FromSeconds(seconds);
        if (!changed) return;
        SetEfficiency(eco);
        if (eco) TrimLater(1500);
        else if (_pages.TryGetValue(_cur, out var page) && _s.Monitor.State.Snapshot is not null) page.Refresh(_s.Monitor.State);
    }

    private DispatcherTimer? _trimTimer;

    /// <summary>Compatta la memoria dell'app dopo un breve ritardo (se nel frattempo si e' riaperta la finestra, non serve).</summary>
    private void TrimLater(int ms)
    {
        _trimTimer?.Stop();
        _trimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        _trimTimer.Tick += (_, _) =>
        {
            _trimTimer?.Stop();
            if (Hidden || ms >= 6000) Task.Run(Cleanup.TrimSelf);
        };
        _trimTimer.Start();
    }

    private void OnStateChanged() => ApplyPower(ComputeEco());

    private void DarkTitleBar()
    {
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            int on = 1;
            foreach (int attr in new[] { 20, 19 }) DwmSetWindowAttribute(h, attr, ref on, sizeof(int));
        }
        catch (Exception) { /* Windows precedente a 10 */ }
    }

    // ---------------------------------------------------------------- costruzione
    private UIElement BuildRoot()
    {
        _pages.Clear();
        _nav.Clear();
        _pages["dash"] = new DashboardPage(_s);
        _pages["cpu"] = new CpuPage(_s);
        _pages["gpu"] = new GpuPage(_s);
        _pages["ram"] = new RamPage(_s);
        _pages["io"] = new IoPage(_s);
        _pages["fps"] = new FpsPage(_s);
        _pages["sens"] = new SensorsPage(_s);
        _pages["opt"] = new OptimizePage(_s);
        _pages["oc"] = new OverclockPage(_s);
        _pages["settings"] = new SettingsPage(_s);

        var root = new Grid { Background = Theme.Bg };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        root.Children.Add(BuildSidebar());
        var line = new Border { Background = Theme.Line };
        Grid.SetColumn(line, 1);
        root.Children.Add(line);

        var main = new Grid { Margin = new Thickness(22, 16, 10, 8) };
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1) });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new DockPanel { Margin = new Thickness(0, 0, 14, 12), LastChildFill = true };
        _btnRec = new ActionButton(Loc.T("rec")) { Accent = Theme.Red, VerticalAlignment = VerticalAlignment.Center };
        _btnRec.Click += ToggleRec;
        _btnOverlay = new ActionButton(Loc.T("overlay")) { Accent = Theme.Gold, VerticalAlignment = VerticalAlignment.Center };
        _btnOverlay.Click += ToggleOverlay;
        _btnRec.Solid = _s.Monitor.Recording;
        _btnOverlay.Solid = _overlay is not null;
        var actions = UI.H(_alert.M(0, 0, 16, 0), _btnOverlay.M(0, 0, 8, 0), _btnRec);
        actions.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(actions, Dock.Right);
        header.Children.Add(actions);
        header.Children.Add(UI.V(_title, _sub));
        main.Children.Add(header);

        var sep = new Border { Background = Theme.Line, Margin = new Thickness(0, 0, 14, 10) };
        Grid.SetRow(sep, 1);
        main.Children.Add(sep);

        Grid.SetRow(_host, 2);
        main.Children.Add(_host);
        Grid.SetColumn(main, 2);
        root.Children.Add(main);
        return root;
    }

    private UIElement BuildSidebar()
    {
        var side = new Border { Background = Theme.Side };
        var dock = new DockPanel();

        var logo = new Image { Width = 196, Margin = new Thickness(20, 26, 20, 4), Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        try { logo.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")); } catch (Exception) { /* risorsa mancante */ }
        var head = UI.V(logo, UI.T($"v{AppInfo.Version}", 11, Theme.Mute).M(22, 0, 0, 14));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);

        // ---- in basso: lingua e stato admin
        var bottom = new StackPanel { Margin = new Thickness(16, 10, 16, 18) };
        var lang = new Segmented(new[] { ("it", "IT"), ("en", "EN") }, Loc.Lang) { HorizontalAlignment = HorizontalAlignment.Left };
        lang.Changed += SetLanguage;
        bottom.Children.Add(lang);
        if (AppInfo.IsWindows)
        {
            if (Sys.IsAdmin()) bottom.Children.Add(new Tag(Loc.T("admin_ok"), Theme.Mint) { HorizontalAlignment = HorizontalAlignment.Left }.M(0, 10, 0, 0));
            else
            {
                var b = new ActionButton(Loc.T("admin")) { Accent = Theme.Orange, ButtonHeight = 30, HorizontalAlignment = HorizontalAlignment.Left };
                b.Click += RestartAsAdmin;
                bottom.Children.Add(b.M(0, 10, 0, 0));
            }
        }
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);

        // ---- navigazione
        var nav = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
        foreach (var (key, group) in Nav)
        {
            if (group is not null)
                nav.Children.Add(UI.T(Loc.T(group), 10.5, Theme.Mute, bold: true).M(10, 14, 0, 6));
            var b = new NavButton(key, Loc.T("nav_" + key));
            string k = key;
            b.Click += () => ShowPage(k);
            nav.Children.Add(b.M(0, 1, 0, 1));
            _nav[key] = b;
        }
        dock.Children.Add(new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
        side.Child = dock;
        return side;
    }

    // ---------------------------------------------------------------- pagine
    private void ShowPage(string key)
    {
        if (!_pages.TryGetValue(key, out var page)) return;
        if (_nav.TryGetValue(_cur, out var old)) old.Active = false;
        _cur = key;
        _s.Settings.LastPage = key;
        _host.Content = page;
        _nav[key].Active = true;
        _title.Text = Loc.T("pt_" + key);
        _sub.Text = Loc.T("ps_" + key);
        _s.Monitor.Needs = DemandFor(key);
        page.OnShown();
        if (_s.Monitor.State.Snapshot is not null) page.Refresh(_s.Monitor.State);
    }

    private void SetLanguage(string lang)
    {
        if (lang == Loc.Lang) return;
        (_pages.GetValueOrDefault("oc") as OverclockPage)?.PersistCurrent();
        Loc.Lang = lang;
        _s.Settings.Lang = lang;
        _s.Save();
        Content = BuildRoot();
        ShowPage(_cur);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        int idx = e.Key switch
        {
            >= Key.D1 and <= Key.D9 => Math.Min(e.Key - Key.D1, Nav.Length - 2),
            Key.D0 => Nav.Length - 1,
            >= Key.NumPad1 and <= Key.NumPad9 => e.Key - Key.NumPad1,
            Key.NumPad0 => Nav.Length - 1,
            _ => -1,
        };
        if (idx >= 0 && idx < Nav.Length)
        {
            ShowPage(Nav[idx].Key);
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------- aggiornamento periodico
    private void Tick()
    {
        try
        {
            bool eco = ComputeEco();
            if (eco != _eco) ApplyPower(eco);
            var st = _s.Monitor.State;
            if (st.Snapshot is not { } d) return;
            if (!Hidden) _pages[_cur].Refresh(st);   // con la finestra ridotta non si disegna nulla
            _overlay?.UpdateData(d);

            var warn = _s.Overclock.Evaluate(d, _s.Ui, out bool beep);
            _s.Alerts.Update(warn);
            if (beep) MessageBeep(0x30);
            if (!Hidden) _alert.Text = warn.Count > 0 ? "⚠  " + string.Join("  |  ", warn.Select(Loc.T)) : "";
            _s.Overclock.FanStep(d);
        }
        catch (Exception e)
        {
            Logger.Error(e, "tick");
        }
    }

    // ---------------------------------------------------------------- azioni
    private void ToggleRec()
    {
        var m = _s.Monitor;
        if (m.Recording)
        {
            var path = m.StopRecording();
            _btnRec.Solid = false;
            _btnRec.InvalidateVisual();
            UI.Info(Loc.T("rec_saved") + path);
        }
        else
        {
            try
            {
                m.StartRecording();
                _btnRec.Solid = true;
                _btnRec.InvalidateVisual();
            }
            catch (Exception e) { UI.Error(e.Message); }
        }
    }

    private void ToggleOverlay()
    {
        if (_overlay is not null)
        {
            _overlay.Close();
            _overlay = null;
        }
        else
        {
            _overlay = new OverlayWindow(_s);
            _overlay.Show();
            if (_s.Monitor.State.Snapshot is { } d) _overlay.UpdateData(d);
        }
        _btnOverlay.Solid = _overlay is not null;
        _btnOverlay.InvalidateVisual();
        ApplyPower(ComputeEco());
    }

    private void RestartAsAdmin()
    {
        if (UI.Ask(Loc.T("admin_howto")) != MessageBoxResult.OK) return;
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--wait") { UseShellExecute = true, Verb = "runas" });
            Close();
        }
        catch (Exception e)
        {
            Logger.Error(e, "restart admin");
            UI.Warn(Loc.T("admin_fail"));
        }
    }

    // ---------------------------------------------------------------- chiusura
    private void OnClosing()
    {
        _timer.Stop();
        try
        {
            _overlay?.Close();
            var oc = _pages.GetValueOrDefault("oc") as OverclockPage;
            oc?.PersistCurrent();
            _s.Settings.Window = new WindowBounds
            {
                Left = RestoreBounds.Left, Top = RestoreBounds.Top, Width = RestoreBounds.Width, Height = RestoreBounds.Height,
                Maximized = WindowState == WindowState.Maximized,
            };
            _s.Save();
            _s.Monitor.Dispose();
            if (_s.Tuner.Ready && (_s.Overclock.Dirty || _s.Overclock.FanMode != "auto") && (oc?.ResetOnExit ?? true))
                _s.Overclock.ResetHardware();
        }
        catch (Exception e)
        {
            Logger.Error(e, "closing");
        }
    }
}
