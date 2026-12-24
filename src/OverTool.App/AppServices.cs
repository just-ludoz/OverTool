using OverTool.Core.Ai;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;
using OverTool.Core.Monitoring;
using OverTool.Core.Optimization;

namespace OverTool.App;

/// <summary>Servizi condivisi tra finestra, pagine e overlay.</summary>
public sealed class AppServices
{
    public required AppSettings Settings { get; init; }
    public required HardwareMonitor Monitor { get; init; }
    public required OverclockController Overclock { get; init; }
    public required OptEngine Optimizer { get; init; }
    public required bool SensorsRunning { get; init; }
    public AlertLog Alerts { get; } = new();
    /// <summary>Impostazioni di Windows ottimizzate / totali, aggiornato dalla pagina Ottimizzazione.</summary>
    public (int On, int Total)? OptScore { get; set; }

    public Action<string> Navigate { get; set; } = _ => { };
    public Action<string> SetLanguage { get; set; } = _ => { };
    public Action ToggleOverlay { get; set; } = () => { };
    public Action RestartAsAdmin { get; set; } = () => { };
    public Action OverlayConfigChanged { get; set; } = () => { };
    /// <summary>Da chiamare quando cambiano risparmio / modalita' leggera.</summary>
    public Action PowerChanged { get; set; } = () => { };

    /// <summary>Dati per l'analisi AI (null finche' il monitor non ha una prima misura).</summary>
    public AdvisorInput? BuildAdvisorInput()
    {
        var st = Monitor.State;
        if (st.Snapshot is not { } d) return null;
        return new AdvisorInput
        {
            Snapshot = d, State = st, Ui = Ui,
            SensorsAvailable = Monitor.HasSensors,
            OverclockApplied = Overclock.Dirty,
            OptScore = OptScore,
        };
    }

    public UiSettings Ui => Settings.Ui;
    public IGpuTuner Tuner => Overclock.Tuner;

    public void Save() => SettingsStore.Save(Settings);
}
