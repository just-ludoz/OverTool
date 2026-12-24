using System.Windows;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;
using OverTool.Core.Optimization;

namespace OverTool.App;

public static class Program
{
    private static Mutex? _instance;

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Logger.Write(e.ExceptionObject.ToString() ?? "unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, e) => { Logger.Error(e.Exception, "task"); e.SetObserved(); };

        // una sola istanza (con --wait si attende la chiusura della precedente, usato dal riavvio come admin)
        _instance = new Mutex(true, @"Local\OverTool.SingleInstance", out bool created);
        if (!created)
        {
            bool waited = args.Contains("--wait") && TryWait(_instance);
            if (!waited)
            {
                MessageBox.Show("OverTool è già in esecuzione.\nOverTool is already running.", "OverTool", MessageBoxButton.OK, MessageBoxImage.Information);
                return 0;
            }
        }

        var settings = SettingsStore.Load();
        Loc.Lang = settings.Lang ?? Loc.DefaultLang();
        Environment.CurrentDirectory = AppInfo.BaseDir;

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Logger.Error(e.Exception, "ui");
            e.Handled = true;
        };

        try
        {
            // sensori integrati: servono i permessi di amministratore per leggere temperature e ventole
            // (creati in un thread a parte: l'apertura dei driver non rallenta la comparsa della finestra)
            bool useSensors = settings.Ui.UseSensors && Sys.IsAdmin();
            var monitor = new HardwareMonitor(useSensors ? LhmSensorProvider.TryCreate : null)
            {
                Interval = settings.Ui.Interval,
                LightMode = settings.Ui.LightMode,
            };
            var tuner = GpuTunerFactory.Create();
            var services = new AppServices
            {
                Settings = settings,
                Monitor = monitor,
                Overclock = new OverclockController(tuner, settings),
                Optimizer = new OptEngine(settings),
                SensorsRunning = useSensors,
            };
            monitor.Start();
            var win = new MainWindow(services, startMinimized: args.Contains("--minimized"));
            app.MainWindow = win;
            return app.Run(win);
        }
        catch (Exception e)
        {
            Logger.Error(e, "startup");
            MessageBox.Show("Errore di avvio / Startup error.\n" + AppInfo.ErrorLog, "OverTool", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        finally
        {
            try { _instance?.ReleaseMutex(); } catch (ApplicationException) { /* non posseduto */ }
        }
    }

    private static bool TryWait(Mutex m)
    {
        try { return m.WaitOne(10000); }
        catch (AbandonedMutexException) { return true; }
    }
}
