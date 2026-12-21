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

    public Action<string> Navigate { get; set; } = _ => { };
    public Action<string> SetLanguage { get; set; } = _ => { };
    public Action ToggleOverlay { get; set; } = () => { };
    public Action RestartAsAdmin { get; set; } = () => { };
    public Action OverlayConfigChanged { get; set; } = () => { };

    public UiSettings Ui => Settings.Ui;
    public IGpuTuner Tuner => Overclock.Tuner;

    public void Save() => SettingsStore.Save(Settings);
}
