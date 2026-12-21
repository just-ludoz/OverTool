using System.Windows;
using System.Windows.Media;

namespace OverTool.App.Controls;

/// <summary>Base dei controlli disegnati a mano (OnRender): dimensioni, DPI e stato disabilitato.</summary>
public abstract class Canv : FrameworkElement
{
    protected Canv()
    {
        SnapsToDevicePixels = true;
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    protected double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    protected FormattedText Txt(string s, double size, Brush brush, bool bold = false, bool mono = false) =>
        Theme.Format(s, size, brush, Dpi, bold, mono);

    protected void DrawText(DrawingContext dc, string s, double x, double y, double size, Brush brush, bool bold = false, bool mono = false)
    {
        dc.DrawText(Txt(s, size, brush, bold, mono), new Point(x, y));
    }

    protected double TextWidth(string s, double size, bool bold = false, bool mono = false) => Txt(s, size, Theme.Text, bold, mono).WidthIncludingTrailingWhitespace;

    protected static Pen MakePen(Brush b, double w, bool round = true)
    {
        var p = new Pen(b, w);
        if (round) { p.StartLineCap = PenLineCap.Round; p.EndLineCap = PenLineCap.Round; p.LineJoin = PenLineJoin.Round; }
        return p;
    }

    protected static StreamGeometry Arc(Point c, double r, double a0, double a1)
    {
        double R(double d) => d * Math.PI / 180.0;
        var p0 = new Point(c.X + r * Math.Cos(R(a0)), c.Y + r * Math.Sin(R(a0)));
        var p1 = new Point(c.X + r * Math.Cos(R(a1)), c.Y + r * Math.Sin(R(a1)));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(p0, false, false);
            ctx.ArcTo(p1, new Size(r, r), 0, Math.Abs(a1 - a0) > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!IsEnabled) dc.PushOpacity(0.45);
        Draw(dc);
        if (!IsEnabled) dc.Pop();
    }

    protected abstract void Draw(DrawingContext dc);
}
