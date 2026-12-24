using System.Globalization;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;

namespace OverTool.Core.Ai;

public enum Severity { Good = 0, Info = 1, Tip = 2, Warning = 3, Critical = 4 }

/// <summary>Un suggerimento dell'analisi locale. Testo e titolo vengono dalle traduzioni (chiave + "_t").</summary>
public sealed record Insight(Severity Severity, string Key, object[] Args, string? Page = null)
{
    public string Title => Loc.T(Key + "_t");
    public string Text => string.Format(CultureInfo.InvariantCulture, Loc.T(Key), Args);
}

public sealed class AdvisorInput
{
    public required Snapshot Snapshot { get; init; }
    public MonitorState? State { get; init; }
    public required UiSettings Ui { get; init; }
    public bool SensorsAvailable { get; init; }
    public bool OverclockApplied { get; init; }
    /// <summary>Impostazioni di Windows ottimizzate / totali (null se non ancora controllate).</summary>
    public (int On, int Total)? OptScore { get; init; }
}

/// <summary>
/// Analisi "intelligente" locale: regole su carichi, temperature, memoria e processi, con tendenza degli ultimi secondi.
/// Funziona offline, senza costi e senza inviare nulla.
/// </summary>
public static class Advisor
{
    public static List<Insight> Analyze(AdvisorInput x)
    {
        var d = x.Snapshot;
        var ui = x.Ui;
        var res = new List<Insight>();
        var g = d.Gpus.FirstOrDefault();

        double cpu = Avg(x.State, "cpu", 10, d.Cpu.Pct);
        double? gpu = g?.Util is double gu ? Avg(x.State, "g0_util", 10, gu) : null;
        double? ct = d.Cpu.Temp;

        // ---- collo di bottiglia
        if (gpu is double gl && cpu >= 85 && gl <= 60)
            res.Add(new(Severity.Warning, "ai_cpu_bound", new object[] { Rnd(cpu), Rnd(gl) }, "cpu"));
        else if (gpu is double gh && gh >= 95 && cpu <= 70)
            res.Add(new(Severity.Info, "ai_gpu_bound", new object[] { Rnd(gh), Rnd(cpu) }, "oc"));

        // ---- CPU: temperatura
        if (ct is double t)
        {
            if (t >= ui.CpuWarn) res.Add(new(Severity.Critical, "ai_cpu_hot", new object[] { Rnd(t), ui.CpuWarn }, "oc"));
            else if (t >= ui.CpuWarn - 8) res.Add(new(Severity.Warning, "ai_cpu_hot", new object[] { Rnd(t), ui.CpuWarn }, "oc"));
            else if (cpu < 25 && t >= 70) res.Add(new(Severity.Warning, "ai_cpu_idle_hot", new object[] { Rnd(t) }, "cpu"));

            if (t >= 88 && d.Cpu.Pct >= 70 && d.Cpu.Freq is double f && d.Cpu.FreqMax is double fm && fm > 0 && f < fm * 0.85)
                res.Add(new(Severity.Warning, "ai_cpu_throttle", new object[] { Rnd(f), Rnd(fm), Rnd(t) }, "cpu"));
        }

        // ---- GPU
        if (g?.Temp is double gt)
        {
            if (gt >= ui.GpuWarn - 8)
            {
                var sev = gt >= ui.GpuWarn ? Severity.Critical : Severity.Warning;
                // con l'overclock attivo il consiglio giusto e' ridurre gli offset, non solo "raffreddare"
                if (x.OverclockApplied) res.Add(new(sev, "ai_oc_hot", new object[] { Rnd(gt), ui.GpuCrit }, "oc"));
                else res.Add(new(sev, "ai_gpu_hot", new object[] { Rnd(gt), ui.GpuWarn }, "oc"));
            }
            if (g.Fan is double fan && fan < 45 && gt >= 75)
                res.Add(new(Severity.Tip, "ai_gpu_fan", new object[] { Rnd(fan), Rnd(gt) }, "oc"));
        }
        if (g is { VramTotal: > 0, VramUsed: not null } && 100 * g.VramUsed.Value / g.VramTotal.Value >= 92)
            res.Add(new(Severity.Tip, "ai_vram", new object[] { Rnd(100 * g.VramUsed.Value / g.VramTotal.Value) }, "gpu"));

        // ---- memoria
        var r = d.Ram;
        if (r.Pct >= 85)
        {
            var top = d.Procs.Memory.Count > 0 ? d.Procs.Memory[0] : ("n/d", 0.0);
            res.Add(new(r.Pct >= 92 ? Severity.Critical : Severity.Warning, "ai_ram_high",
                new object[] { Rnd(r.Pct), Fmt.Bytes(r.Used), Fmt.Bytes(r.Total), top.Item1, Fmt.Bytes(top.Item2) }, "opt"));
        }
        else if (r.SwapPct >= 60 && r.Pct >= 70)
            res.Add(new(Severity.Tip, "ai_swap", new object[] { Rnd(r.SwapPct), Rnd(r.Pct) }, "ram"));

        // ---- dischi, batteria
        foreach (var dk in d.Disks.Where(k => k.Pct >= 90).OrderByDescending(k => k.Pct).Take(1))
            res.Add(new(Severity.Warning, "ai_disk", new object[] { dk.Mount.TrimEnd('\\'), Rnd(dk.Pct) }, "opt"));
        if (d.Battery is { Plugged: false, Pct: <= 20 } b)
            res.Add(new(Severity.Warning, "ai_batt", new object[] { Rnd(b.Pct) }, null));

        // ---- processi in background
        if (d.Procs.Cpu.Count > 0)
        {
            var (name, v) = d.Procs.Cpu[0];
            if (v >= 30 && !string.Equals(name, d.Foreground, StringComparison.OrdinalIgnoreCase))
                res.Add(new(Severity.Tip, "ai_bg_hog", new object[] { name, Rnd(v) }, "cpu"));
        }

        // ---- configurazione
        if (AppInfo.IsWindows && !x.SensorsAvailable && d.Cpu.Temp is null)
            res.Add(new(Severity.Info, "ai_no_sensors", Array.Empty<object>(), "settings"));
        if (x.OptScore is { Total: > 0 } o && o.On * 2 < o.Total)
            res.Add(new(Severity.Tip, "ai_opt_low", new object[] { o.On, o.Total }, "opt"));

        if (!res.Any(i => i.Severity >= Severity.Warning))
            res.Add(new(Severity.Good, "ai_good", Array.Empty<object>(), null));

        return res.OrderByDescending(i => i.Severity).ToList();
    }

    /// <summary>Punteggio 0-100: parte da 100 e perde punti per ogni problema.</summary>
    public static int Score(IEnumerable<Insight> insights)
    {
        int s = 100;
        foreach (var i in insights)
            s -= i.Severity switch { Severity.Critical => 30, Severity.Warning => 15, Severity.Tip => 5, _ => 0 };
        return Math.Clamp(s, 0, 100);
    }

    private static double Rnd(double v) => Math.Round(v);

    private static double Avg(MonitorState? st, string key, int n, double fallback)
    {
        var s = st?.Series(key);
        if (s is null || s.Length == 0) return fallback;
        int take = Math.Min(n, s.Length);
        double sum = 0;
        for (int i = s.Length - take; i < s.Length; i++) sum += s[i];
        return sum / take;
    }
}
