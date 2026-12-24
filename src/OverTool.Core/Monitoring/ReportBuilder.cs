using System.Globalization;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;
using OverTool.Core.Optimization;

namespace OverTool.Core.Monitoring;

public static class ReportBuilder
{
    /// <summary>Testo con tutte le informazioni correnti del sistema (da allegare a una richiesta di supporto).</summary>
    public static string Build(Snapshot? d, OverclockController oc, OptEngine opt)
    {
        var inv = CultureInfo.InvariantCulture;
        var L = new List<string>
        {
            $"{AppInfo.Name} {AppInfo.Version} - report {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"OS: {SystemInfo.OsDescription()}   .NET: {Environment.Version}   Admin: {(AppInfo.IsWindows ? Sys.IsAdmin().ToString() : "n/a")}",
            "",
        };
        if (d is not null)
        {
            var c = d.Cpu;
            var r = d.Ram;
            L.Add("[CPU]");
            L.Add($"  {c.Name}  ({c.Physical}C/{c.Logical}T)");
            L.Add($"  load {c.Pct.ToString("0", inv)}%  freq {Fmt.V(c.Freq, "0", " MHz")}  temp {Fmt.V(c.Temp, "0", " C")}  power {Fmt.V(c.Power, "0", " W")}");
            L.Add("");
            L.Add("[RAM]");
            L.Add($"  {Fmt.Bytes(r.Used)} / {Fmt.Bytes(r.Total)} ({r.Pct:0}%)   swap {Fmt.Bytes(r.SwapUsed)} / {Fmt.Bytes(r.SwapTotal)}");
            L.Add("");
            L.Add("[GPU]");
            foreach (var g in d.Gpus)
                L.Add($"  {g.Name} ({g.Vendor}) util {Fmt.V(g.Util, "0", "%")} temp {Fmt.V(g.Temp, "0", " C")} " +
                      $"hotspot {Fmt.V(g.Hotspot, "0", " C")} power {Fmt.V(g.Power, "0", " W")} " +
                      $"core {Fmt.V(g.Core, "0", " MHz")} mem {Fmt.V(g.Mem, "0", " MHz")} " +
                      $"vram {Fmt.V(g.VramUsed, "0", " MB")}/{Fmt.V(g.VramTotal, "0", " MB")} driver {g.Driver}");
            L.Add("");
            L.Add("[DISKS]");
            L.AddRange(d.Disks.Select(x => $"  {x.Mount} {Fmt.Bytes(x.Used)} / {Fmt.Bytes(x.Total)} ({x.Pct:0}%)"));
            if (d.Sensors.All.Count > 0)
            {
                L.Add("");
                L.Add("[SENSORS]");
                L.AddRange(d.Sensors.All.Select(s => $"  [{s.Group}] {s.Name}: {SensorParser.Format(s.Type, s.Value)}"));
            }
        }
        L.Add("");
        L.Add("[OVERCLOCK]");
        L.Add($"  backend: {oc.Tuner.Label} ready={oc.Tuner.Ready} {oc.Tuner.Error}");
        L.Add($"  applied/dirty: {oc.Dirty}   fan mode: {oc.FanMode}");
        L.Add("");
        L.Add("[OPTIMIZATION]");
        foreach (var tw in opt.Tweaks)
            L.Add($"  {tw.Id}: {(AppInfo.IsWindows ? opt.State(tw)?.ToString() ?? "n/a" : "n/a")}");
        return string.Join("\n", L) + "\n";
    }

    public static string Save(string report)
    {
        Directory.CreateDirectory(AppInfo.ReportDir);
        string path = Path.Combine(AppInfo.ReportDir, $"OverTool_report_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllText(path, report);
        return path;
    }
}
