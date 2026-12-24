using LibreHardwareMonitor.Hardware;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;

namespace OverTool.App;

/// <summary>Sensori hardware integrati (LibreHardwareMonitorLib): temperature CPU, clock, ventole, dischi, sensori GPU.</summary>
public sealed class LhmSensorProvider : ISensorProvider
{
    private readonly Computer _computer;

    public string Name => "LibreHardwareMonitor";

    private LhmSensorProvider(Computer c) => _computer = c;

    /// <summary>Null se i sensori non sono disponibili (es. senza permessi di amministratore).</summary>
    public static LhmSensorProvider? TryCreate()
    {
        try
        {
            var c = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMemoryEnabled = true,
                IsMotherboardEnabled = true,
                IsStorageEnabled = true,
                IsControllerEnabled = true,
                IsNetworkEnabled = false,
                IsBatteryEnabled = false,
            };
            c.Open();
            return new LhmSensorProvider(c);
        }
        catch (Exception e)
        {
            Logger.Error(e, "LibreHardwareMonitor init");
            return null;
        }
    }

    public SensorSummary? Read()
    {
        var items = new List<SensorItem>();
        foreach (var hw in _computer.Hardware) Collect(hw, items);
        return SensorParser.Parse(items);
    }

    private static void Collect(IHardware hw, List<SensorItem> items)
    {
        try { hw.Update(); }
        catch (Exception) { return; }
        foreach (var s in hw.Sensors)
            items.Add(new SensorItem(s.Identifier.ToString(), s.SensorType.ToString(), s.Name, s.Value is float f ? f : null));
        foreach (var sub in hw.SubHardware) Collect(sub, items);
    }

    public void Dispose()
    {
        try { _computer.Close(); }
        catch (Exception) { /* chiusura best-effort */ }
    }
}
