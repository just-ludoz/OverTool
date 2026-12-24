using System.Diagnostics;
using System.Globalization;
using OverTool.Core.Infrastructure;

namespace OverTool.Core.Monitoring;

/// <summary>FPS in gioco tramite PresentMon (opzionale: l'exe va copiato accanto a OverTool).</summary>
public sealed class FpsMonitor
{
    private static readonly HashSet<string> Ignore = new(StringComparer.OrdinalIgnoreCase)
    {
        "dwm.exe", "explorer.exe", "searchhost.exe", "startmenuexperiencehost.exe", "shellexperiencehost.exe",
        "applicationframehost.exe", "textinputhost.exe", "taskmgr.exe", "presentmon.exe", "overtool.exe",
    };

    private readonly object _lock = new();
    private readonly LinkedList<(DateTime Ts, string Name, double Ms)> _frames = new();
    private volatile bool _active;
    private volatile string _error = "";
    private Process? _proc;

    public bool Active => _active;
    public string Error => _error;

    public static string? FindExe()
    {
        try
        {
            var f = Directory.EnumerateFiles(AppInfo.BaseDir, "presentmon*.exe", SearchOption.TopDirectoryOnly).FirstOrDefault();
            if (f is not null) return f;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                var p = Path.Combine(dir.Trim(), "PresentMon.exe");
                if (File.Exists(p)) return p;
            }
        }
        catch (Exception) { /* cartella non leggibile */ }
        return null;
    }

    public bool Available => AppInfo.IsWindows && FindExe() is not null;

    public bool Start()
    {
        var exe = FindExe();
        if (!AppInfo.IsWindows || exe is null) { _error = "missing"; return false; }
        if (_active) return true;
        _active = true;
        _error = "";
        new Thread(() => Worker(exe)) { IsBackground = true, Name = "OverTool.PresentMon" }.Start();
        return true;
    }

    public void Stop()
    {
        _active = false;
        var p = Interlocked.Exchange(ref _proc, null);
        try { p?.Kill(true); } catch (Exception) { /* gia' terminato */ }
        lock (_lock) _frames.Clear();
    }

    private void Worker(string exe)
    {
        var variants = new[]
        {
            new[] { "--output_stdout", "--stop_existing_session" },
            new[] { "-output_stdout", "-stop_existing_session" },
            new[] { "--output_stdout" },
        };
        foreach (var args in variants)
        {
            if (!_active) return;
            if (Run(exe, args))
            {
                if (_active)   // PresentMon e' terminato da solo
                {
                    if (_error.Length == 0) _error = "PresentMon stopped";
                    _active = false;
                }
                return;
            }
        }
        if (_active)
        {
            if (_error.Length == 0) _error = "start failed";
            _active = false;
        }
    }

    private bool Run(string exe, string[] args)
    {
        Process p;
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = false,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            p = Process.Start(psi) ?? throw new InvalidOperationException("cannot start PresentMon");
        }
        catch (Exception e)
        {
            _error = e.Message;
            return false;
        }
        _proc = p;
        int procCol = -1, timeCol = -1;
        var tail = new List<string>();
        string? line;
        while (_active && (line = p.StandardOutput.ReadLine()) is not null)
        {
            line = line.Trim();
            if (line.Length == 0) continue;
            var cols = SplitCsv(line);
            if (procCol < 0)
            {
                var low = cols.Select(c => c.Trim().ToLowerInvariant()).ToList();
                bool hasTime = low.Contains("msbetweenpresents") || low.Contains("frametime");
                bool hasName = low.Contains("processname") || low.Contains("application");
                if (hasTime && hasName)
                {
                    procCol = low.Contains("application") ? low.IndexOf("application") : low.IndexOf("processname");
                    timeCol = low.Contains("msbetweenpresents") ? low.IndexOf("msbetweenpresents") : low.IndexOf("frametime");
                }
                else
                {
                    tail.Add(line);
                    if (tail.Count > 3) tail.RemoveAt(0);
                }
                continue;
            }
            if (cols.Count <= Math.Max(procCol, timeCol)) continue;
            if (!double.TryParse(cols[timeCol], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) || ms <= 0) continue;
            var now = DateTime.UtcNow;
            lock (_lock)
            {
                _frames.AddLast((now, cols[procCol], ms));
                while (_frames.First is { } f && f.Value.Ts < now.AddSeconds(-30)) _frames.RemoveFirst();
            }
        }
        try { if (!p.HasExited) p.Kill(true); } catch (Exception) { /* gia' terminato */ }
        if (procCol < 0)
        {
            _error = string.Join(" | ", tail);
            return false;
        }
        return true;
    }

    private static List<string> SplitCsv(string line)
    {
        var res = new List<string>();
        var sb = new System.Text.StringBuilder();
        bool quoted = false;
        foreach (char c in line)
        {
            if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }

    public FpsData Stats(string? foreground)
    {
        if (!_active) return new FpsData { Active = false, Error = _error };
        var now = DateTime.UtcNow;
        List<(DateTime Ts, string Name, double Ms)> fr;
        lock (_lock) fr = _frames.ToList();

        var counts = fr.Where(f => (now - f.Ts).TotalSeconds <= 1.0 && !Ignore.Contains(f.Name))
                       .GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.Count());
        if (counts.Count == 0) return new FpsData { Active = true, Error = _error };

        string? proc = counts.Keys.FirstOrDefault(n => string.Equals(n, foreground, StringComparison.OrdinalIgnoreCase))
                       ?? counts.OrderByDescending(kv => kv.Value).First().Key;
        var mine = fr.Where(f => f.Name == proc).ToList();
        var last = mine.Where(f => (now - f.Ts).TotalSeconds <= 1.0).Select(f => f.Ms).ToList();
        var recent = mine.Where(f => (now - f.Ts).TotalSeconds <= 5.0).Select(f => f.Ms).ToList();
        var all = mine.Select(f => f.Ms).OrderBy(x => x).ToList();
        return new FpsData
        {
            Active = true,
            Error = _error,
            Process = proc,
            Fps = last.Count,
            Average = recent.Count > 0 ? 1000.0 / recent.Average() : null,
            Low1 = all.Count > 0 ? 1000.0 / all[Math.Min(all.Count - 1, (int)(all.Count * 0.99))] : null,
            FrameTime = last.Count > 0 ? last.Average() : null,
        };
    }
}
