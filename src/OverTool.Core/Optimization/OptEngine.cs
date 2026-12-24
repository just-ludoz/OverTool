using System.Text.Json;
using OverTool.Core.Hardware;
using OverTool.Core.Infrastructure;
using OverTool.Core.Localization;

namespace OverTool.Core.Optimization;

public sealed record AutoPlan(List<Tweak> ToApply, List<Tweak> AlreadyActive, List<(Tweak Tweak, string ReasonKey)> Skipped);
public sealed record AutoResult(List<Tweak> Applied, List<(Tweak Tweak, string Error)> Failed, long FreedBytes);

/// <summary>Applica / ripristina le impostazioni tenendo i valori originali in settings.Opt.Backup.</summary>
public sealed class OptEngine
{
    private readonly AppSettings _settings;
    private readonly object _lock = new();

    public OptEngine(AppSettings settings)
    {
        _settings = settings;
        Tweaks = TweakCatalog.Build(settings.Opt.FastPlans);
    }

    public IReadOnlyList<Tweak> Tweaks { get; }
    private Dictionary<string, JsonElement> Backup => _settings.Opt.Backup;

    public bool HasBackup(Tweak tw) { lock (_lock) return Backup.ContainsKey(tw.Id); }
    public bool AnyBackup { get { lock (_lock) return Backup.Count > 0; } }

    public bool? State(Tweak tw)
    {
        try { return tw.State(); }
        catch (Exception) { return null; }
    }

    public string Apply(Tweak tw)
    {
        bool created = false;
        lock (_lock)
        {
            if (!Backup.ContainsKey(tw.Id))
            {
                try
                {
                    Backup[tw.Id] = JsonSerializer.SerializeToElement(tw.Snapshot());
                    created = true;
                    SettingsStore.Save(_settings);
                }
                catch (Exception e) { return e.Message; }
            }
        }
        string err;
        try { err = tw.Apply(); }
        catch (Exception e) { err = Reg.ErrorText(e); }
        lock (_lock)
        {
            if (err.Length > 0 && created) Backup.Remove(tw.Id);
            SettingsStore.Save(_settings);
        }
        return err;
    }

    public string Revert(Tweak tw)
    {
        JsonElement? snap;
        lock (_lock) snap = Backup.TryGetValue(tw.Id, out var s) ? s : null;
        string err;
        try { err = tw.Restore(snap); }
        catch (Exception e) { err = Reg.ErrorText(e); }
        if (err.Length == 0)
            lock (_lock)
            {
                Backup.Remove(tw.Id);
                SettingsStore.Save(_settings);
            }
        return err;
    }

    /// <summary>Ripristina tutte le voci salvate. Restituisce (numero ripristinate, errori).</summary>
    public (int Done, List<string> Errors) RestoreAll()
    {
        int done = 0;
        var errs = new List<string>();
        foreach (var tw in Tweaks.Reverse())
        {
            if (!HasBackup(tw)) continue;
            var err = Revert(tw);
            if (err.Length > 0) errs.Add($"{Loc.T("opt_t_" + tw.Id)}: {err}");
            else done++;
        }
        return (done, errs);
    }

    public AutoPlan PlanAuto()
    {
        var todo = new List<Tweak>();
        var already = new List<Tweak>();
        var skipped = new List<(Tweak, string)>();
        bool batt = NativeSystem.OnBattery();
        foreach (var tw in Tweaks.Where(t => t.Auto))
        {
            if (tw.Id == "power_plan" && batt) skipped.Add((tw, "opt_r_batt"));
            else if (tw.NeedsAdmin && AppInfo.IsWindows && !Sys.IsAdmin()) skipped.Add((tw, "opt_r_admin"));
            else if (State(tw) == true) already.Add(tw);
            else todo.Add(tw);
        }
        return new AutoPlan(todo, already, skipped);
    }

    public AutoResult RunAuto(List<Tweak> todo)
    {
        var ok = new List<Tweak>();
        var fail = new List<(Tweak, string)>();
        foreach (var tw in todo)
        {
            var err = Apply(tw);
            if (err.Length > 0) fail.Add((tw, err)); else ok.Add(tw);
        }
        long freed = 0;
        try { freed = Cleanup.CleanTemp(); } catch (Exception e) { Logger.Error(e, "clean temp"); }
        return new AutoResult(ok, fail, freed);
    }
}
