namespace OverTool.Core.Monitoring;

public sealed record AlertEntry(DateTime Time, string Key);

/// <summary>Cronologia degli allarmi: una voce ogni volta che un allarme compare (non a ogni aggiornamento).</summary>
public sealed class AlertLog
{
    private readonly object _gate = new();
    private readonly List<AlertEntry> _entries = new();
    private HashSet<string> _active = new();
    private readonly int _max;

    public AlertLog(int max = 60) => _max = max;

    /// <summary>Aggiorna con gli allarmi attivi ora; registra solo quelli nuovi.</summary>
    public void Update(IEnumerable<string> activeKeys, DateTime? now = null)
    {
        var current = new HashSet<string>(activeKeys);
        lock (_gate)
        {
            foreach (var k in current)
                if (!_active.Contains(k))
                {
                    _entries.Insert(0, new AlertEntry(now ?? DateTime.Now, k));
                    if (_entries.Count > _max) _entries.RemoveAt(_entries.Count - 1);
                }
            _active = current;
        }
    }

    /// <summary>Dal piu' recente al meno recente.</summary>
    public IReadOnlyList<AlertEntry> Entries
    {
        get { lock (_gate) return _entries.ToList(); }
    }

    public void Clear()
    {
        lock (_gate) { _entries.Clear(); _active.Clear(); }
    }
}
