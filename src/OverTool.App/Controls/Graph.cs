using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OverTool.App.Controls;

/// <summary>Grafico a linea con sfumatura sotto la curva, griglia e cursore che mostra il valore sotto il mouse.</summary>
public sealed class Graph : Canv
{
    private double[] _a = Array.Empty<double>(), _b = Array.Empty<double>();
    private double _hover = -1;

    public Brush Accent { get; set; } = Theme.Yellow;
    public Brush Accent2 { get; set; } = Theme.Ice;
    public string Unit { get; set; } = "%";
    public string Format { get; set; } = "0";
    public double? FixedMax { get; set; }
    public double GraphHeight { get; set; } = 110;
    public string Label2 { get; set; } = "";
    public string Label1 { get; set; } = "";

    public Graph()
    {
        Cursor = Cursors.Cross;
    }

    public void Set(double[] a, double[]? b = null)
    {
        _a = a;
        _b = b ?? Array.Empty<double>();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 200 : s.Width, GraphHeight);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _hover = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = -1;
        InvalidateVisual();
    }

    private static double NiceCeil(double x)
    {
        if (x <= 0) return 1;
        double p = Math.Pow(10, Math.Floor(Math.Log10(x)));
        foreach (var m in new[] { 1.0, 1.5, 2, 3, 5, 7.5, 10 })
            if (x <= m * p) return m * p;
        return 10 * p;
    }

    protected override void Draw(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // per ricevere il mouse
        double top = 4, bottom = h - 4, left = 0, right = w;
        double max = FixedMax ?? NiceCeil(Math.Max(_a.DefaultIfEmpty(0).Max(), _b.DefaultIfEmpty(0).Max()) * 1.08);
        var grid = new Pen(Theme.Line, 1) { DashStyle = new DashStyle(new[] { 2.0, 4.0 }, 0) };
        for (int i = 0; i <= 3; i++)
        {
            double y = top + (bottom - top) * i / 3;
            dc.DrawLine(grid, new Point(left, y), new Point(right, y));
        }
        dc.DrawText(Txt(max.ToString(Format, CultureInfo.InvariantCulture) + Unit, 9, Theme.Mute), new Point(4, top));

        DrawSeries(dc, _a, Accent, max, left, right, top, bottom, fill: true);
        if (_b.Length > 1) DrawSeries(dc, _b, Accent2, max, left, right, top, bottom, fill: false);

        if (_a.Length > 0)
        {
            string last = _a[^1].ToString(Format, CultureInfo.InvariantCulture) + Unit;
            var t = Txt((Label1.Length > 0 ? Label1 + " " : "") + last, 11, Accent, bold: true);
            dc.DrawText(t, new Point(right - t.Width - 4, top));
        }
        if (_b.Length > 0 && Label2.Length > 0)
        {
            var t = Txt(Label2 + " " + _b[^1].ToString(Format, CultureInfo.InvariantCulture) + Unit, 11, Accent2, bold: true);
            dc.DrawText(t, new Point(right - t.Width - 4, top + 15));
        }

        if (_hover >= 0 && _a.Length > 1)
        {
            int idx = (int)Math.Round(_hover / Math.Max(1, right - left) * (_a.Length - 1));
            idx = Math.Clamp(idx, 0, _a.Length - 1);
            double x = left + (right - left) * idx / (_a.Length - 1);
            dc.DrawLine(new Pen(Theme.Line2, 1), new Point(x, top), new Point(x, bottom));
            double y = bottom - (bottom - top) * Math.Clamp(_a[idx] / max, 0, 1);
            dc.DrawEllipse(Accent, new Pen(Theme.Card, 2), new Point(x, y), 4, 4);
            var label = Txt(_a[idx].ToString(Format, CultureInfo.InvariantCulture) + Unit, 11, Theme.Text, bold: true);
            double lx = Math.Min(Math.Max(2, x + 8), w - label.Width - 10);
            dc.DrawRoundedRectangle(Theme.Card2, new Pen(Theme.Line2, 1), new Rect(lx - 4, y - 24, label.Width + 8, label.Height + 4), 5, 5);
            dc.DrawText(label, new Point(lx, y - 22));
        }
    }

    private void DrawSeries(DrawingContext dc, double[] s, Brush accent, double max, double l, double r, double t, double b, bool fill)
    {
        if (s.Length < 2) return;
        var pts = new Point[s.Length];
        for (int i = 0; i < s.Length; i++)
            pts[i] = new Point(l + (r - l) * i / (s.Length - 1), b - (b - t) * Math.Clamp(s[i] / max, 0, 1));
        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(pts[0], false, false);
            ctx.PolyLineTo(pts.Skip(1).ToList(), true, true);
        }
        line.Freeze();
        if (fill)
        {
            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(pts[0].X, b), true, true);
                ctx.PolyLineTo(pts.ToList(), false, false);
                ctx.LineTo(new Point(pts[^1].X, b), false, false);
            }
            area.Freeze();
            var col = Theme.ColorOf(accent);
            var g = new LinearGradientBrush(Color.FromArgb(90, col.R, col.G, col.B), Color.FromArgb(0, col.R, col.G, col.B), 90);
            dc.DrawGeometry(g, null, area);
        }
        dc.DrawGeometry(null, MakePen(accent, 2), line);
        dc.DrawEllipse(accent, null, pts[^1], 3, 3);
    }
}
