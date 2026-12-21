using OverTool.Core.Infrastructure;

namespace OverTool.Core.Hardware;

/// <summary>Curva ventola temperatura (C) -> velocita' (%), con minimi di sicurezza.</summary>
public sealed class FanCurve
{
    public static readonly IReadOnlyList<(int Temp, int Pct)> Default =
        new[] { (40, 30), (55, 40), (65, 55), (75, 75), (85, 100) };

    public IReadOnlyList<(int Temp, int Pct)> Points { get; }

    public FanCurve(IEnumerable<(int Temp, int Pct)>? points = null)
    {
        var pts = (points ?? Default).OrderBy(p => p.Temp).ThenBy(p => p.Pct).ToList();
        if (pts.Count == 0) pts.AddRange(Default);
        var list = new List<(int, int)>();
        int top = 0;
        foreach (var (t, p) in pts)   // la velocita' non puo' mai diminuire all'aumentare della temperatura
        {
            top = Math.Max(top, Num.Clamp(p, 30, 100));
            list.Add((t, top));
        }
        Points = list;
    }

    public static FanCurve FromSettings(IEnumerable<CurvePoint>? pts) =>
        new(pts?.Select(p => (p.Temp, p.Pct)));

    public List<CurvePoint> ToSettings() => Points.Select(p => new CurvePoint(p.Temp, p.Pct)).ToList();

    /// <summary>Velocita' (%) richiesta a una data temperatura, con interpolazione lineare.</summary>
    public double Target(double temp)
    {
        var p = Points;
        if (temp <= p[0].Temp) return p[0].Pct;
        for (int i = 0; i + 1 < p.Count; i++)
        {
            var (t0, v0) = p[i];
            var (t1, v1) = p[i + 1];
            if (temp <= t1)
                return v0 + (v1 - v0) * (temp - t0) / Math.Max(1, t1 - t0);
        }
        return p[^1].Pct;
    }

    /// <summary>Minimi di sicurezza: anche in manuale la ventola non scende troppo se la GPU e' calda.</summary>
    public static int Safe(double temp, double pct)
    {
        int p = Num.Clamp((int)Math.Round(pct), 30, 100);
        if (temp >= 85) return 100;
        if (temp >= 75) return Math.Max(p, 70);
        if (temp >= 65) return Math.Max(p, 40);
        return p;
    }
}
