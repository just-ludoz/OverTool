using OverTool.Core.Infrastructure;

namespace OverTool.Core.Monitoring;

public enum HealthLevel { Ok = 0, Warning = 1, Problem = 2 }

public static class Health
{
    /// <summary>Stato di salute del sistema e chiavi dei messaggi da mostrare.</summary>
    public static (HealthLevel Level, List<string> Messages) Evaluate(Snapshot d, UiSettings ui)
    {
        var level = HealthLevel.Ok;
        var msgs = new List<string>();
        void Add(HealthLevel l, string key)
        {
            if (l > level) level = l;
            msgs.Add(key);
        }

        double? ct = d.Cpu.Temp;
        if (ct >= ui.CpuWarn) Add(HealthLevel.Problem, "hl_cpu_hot");
        else if (ct >= ui.CpuWarn - 10) Add(HealthLevel.Warning, "hl_cpu_warm");

        foreach (var g in d.Gpus)
        {
            if (g.Temp >= ui.GpuWarn) { Add(HealthLevel.Problem, "hl_gpu_hot"); break; }
            if (g.Temp >= ui.GpuWarn - 10) { Add(HealthLevel.Warning, "hl_gpu_warm"); break; }
        }

        if (d.Ram.Pct >= 92) Add(HealthLevel.Problem, "hl_ram_full");
        else if (d.Ram.Pct >= 85) Add(HealthLevel.Warning, "hl_ram_high");

        if (d.Disks.Any(x => x.Pct >= 95)) Add(HealthLevel.Warning, "hl_disk_full");
        if (d.Battery is { Plugged: false, Pct: <= 15 }) Add(HealthLevel.Warning, "hl_batt_low");
        return (level, msgs);
    }
}
