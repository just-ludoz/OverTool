using System.Windows;
using System.Windows.Media;

namespace OverTool.App.Controls;

/// <summary>Mappa dei core CPU: una tessera per core con carico (barra) e temperatura.</summary>
public sealed class CoreGrid : Canv
{
    private double[] _loads = Array.Empty<double>();
    private double[]? _temps;
    public double CpuWarn { get; set; } = 90;

    private const double TileW = 84, TileH = 50, Gap = 8;

    public void Set(double[] loads, double[]? temps)
    {
        bool relayout = loads.Length != _loads.Length;
        _loads = loads;
        _temps = temps;
        if (relayout) InvalidateMeasure();
        InvalidateVisual();
    }

    private int Columns(double width) => Math.Max(1, (int)((width + Gap) / (TileW + Gap)));

    protected override Size MeasureOverride(Size s)
    {
        double w = double.IsInfinity(s.Width) ? 600 : s.Width;
        int cols = Columns(w);
        int rows = Math.Max(1, (int)Math.Ceiling(_loads.Length / (double)cols));
        return new Size(w, rows * (TileH + Gap) - Gap);
    }

    protected override void Draw(DrawingContext dc)
    {
        int cols = Columns(ActualWidth);
        double tw = (ActualWidth - Gap * (cols - 1)) / cols;
        for (int i = 0; i < _loads.Length; i++)
        {
            int cx = i % cols, cy = i / cols;
            var r = new Rect(cx * (tw + Gap), cy * (TileH + Gap), tw, TileH);
            double load = _loads[i];
            var accent = Theme.Level(load, 60, 85);
            var col = Theme.ColorOf(accent);
            dc.DrawRoundedRectangle(Theme.WithAlpha(col, 0.05 + 0.20 * Math.Clamp(load / 100, 0, 1)), new Pen(Theme.WithAlpha(col, 0.35), 1), r, 9, 9);
            dc.DrawText(Txt("C" + i, 10, Theme.Mute, bold: true), new Point(r.X + 8, r.Y + 5));
            var v = Txt(load.ToString("0") + "%", 14, Theme.Text, bold: true);
            dc.DrawText(v, new Point(r.X + 8, r.Y + 17));
            if (_temps is { } t && i < t.Length && t[i] > 0)
            {
                var tt = Txt(t[i].ToString("0") + "°", 11, Theme.Level(t[i], CpuWarn - 20, CpuWarn), bold: true);
                dc.DrawText(tt, new Point(r.Right - tt.Width - 8, r.Y + 5));
            }
            dc.DrawRoundedRectangle(Theme.Line, null, new Rect(r.X + 8, r.Bottom - 9, r.Width - 16, 4), 2, 2);
            dc.DrawRoundedRectangle(accent, null, new Rect(r.X + 8, r.Bottom - 9, Math.Max(3, (r.Width - 16) * Math.Clamp(load / 100, 0, 1)), 4), 2, 2);
        }
    }
}
