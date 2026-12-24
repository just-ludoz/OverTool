using System.Windows;
using System.Windows.Media;

namespace OverTool.App.Controls;

/// <summary>Indicatore circolare (270 gradi) con valore centrale e didascalia.</summary>
public sealed class Gauge : Canv
{
    private double? _value;
    public double? Value { get => _value; set { _value = value; InvalidateVisual(); } }
    public string Unit { get; set; } = "%";
    public string Caption { get; set; } = "";
    public double Diameter { get; set; } = 150;
    public double Warn { get; set; } = 60;
    public double Crit { get; set; } = 85;
    /// <summary>Valore massimo della scala (100 per le percentuali).</summary>
    public double Max { get; set; } = 100;
    /// <summary>Testo al posto del numero (es. "n/d").</summary>
    public string? Override { get; set; }
    /// <summary>true = valore alto e' buono (es. punteggio di salute): i colori si invertono.</summary>
    public bool HigherIsBetter { get; set; }

    protected override Size MeasureOverride(Size availableSize) => new(Diameter, Diameter);

    protected override void Draw(DrawingContext dc)
    {
        double d = Diameter, th = Math.Max(8, d * 0.075);
        var c = new Point(d / 2, d / 2);
        double r = d / 2 - th;
        dc.DrawGeometry(null, MakePen(Theme.Line, th), Arc(c, r, 135, 405));

        if (_value is double v)
        {
            double frac = Math.Clamp(v / Max, 0, 1);
            double pctOfMax = v / Max * 100;
            var brush = Theme.Level(HigherIsBetter ? 100 - pctOfMax : pctOfMax, Warn, Crit);
            if (frac > 0.004)
            {
                var glow = Theme.WithAlpha(Theme.ColorOf(brush), 0.18);
                dc.DrawGeometry(null, MakePen(glow, th + 7), Arc(c, r, 135, 135 + 270 * frac));
                dc.DrawGeometry(null, MakePen(brush, th), Arc(c, r, 135, 135 + 270 * frac));
            }
        }

        string num = Override ?? (_value is double x ? (Max <= 100 ? x.ToString("0") : x.ToString("0")) : "--");
        var big = Txt(num, d * 0.27, Theme.Text, bold: true);
        var unit = Txt(Unit, d * 0.11, Theme.Dim);
        double total = big.WidthIncludingTrailingWhitespace + (Override is null ? unit.Width + 2 : 0);
        double x0 = (d - total) / 2, y0 = d * 0.5 - big.Height * 0.62;
        dc.DrawText(big, new Point(x0, y0));
        if (Override is null) dc.DrawText(unit, new Point(x0 + big.WidthIncludingTrailingWhitespace + 2, y0 + big.Height - unit.Height - d * 0.035));
        if (Caption.Length > 0)
        {
            var cap = Txt(Caption, d * 0.085, Theme.Dim);
            dc.DrawText(cap, new Point((d - cap.Width) / 2, d * 0.5 + big.Height * 0.38));
        }
    }
}
