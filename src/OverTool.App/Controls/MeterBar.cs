using System.Windows;
using System.Windows.Media;

namespace OverTool.App.Controls;

/// <summary>Barra orizzontale 0-100 con colore che cambia secondo il livello.</summary>
public sealed class MeterBar : Canv
{
    private double? _value;
    public double? Value { get => _value; set { _value = value; InvalidateVisual(); } }
    public double Warn { get; set; } = 60;
    public double Crit { get; set; } = 85;
    public double BarHeight { get; set; } = 8;
    public Brush? Fixed { get; set; }

    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 120 : s.Width, BarHeight + 2);

    protected override void Draw(DrawingContext dc)
    {
        double w = ActualWidth, h = BarHeight, y = (ActualHeight - h) / 2;
        dc.DrawRoundedRectangle(Theme.Line, null, new Rect(0, y, w, h), h / 2, h / 2);
        if (_value is double v && v > 0)
        {
            double fw = Math.Max(h, w * Math.Clamp(v, 0, 100) / 100);
            var c = Fixed ?? Theme.Level(v, Warn, Crit);
            var col = Theme.ColorOf(c);
            var g = new LinearGradientBrush(Color.FromArgb(200, col.R, col.G, col.B), col, 0);
            dc.DrawRoundedRectangle(g, null, new Rect(0, y, fw, h), h / 2, h / 2);
        }
    }
}
