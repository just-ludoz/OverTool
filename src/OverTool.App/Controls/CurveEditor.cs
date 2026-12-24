using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OverTool.App.Controls;

/// <summary>Editor grafico della curva ventola: si trascinano i punti (temperatura / velocita').</summary>
public sealed class CurveEditor : Canv
{
    private const double TMin = 30, TMax = 100, PMin = 30, PMax = 100;
    private const double ML = 38, MR = 12, MT = 10, MB = 26;

    private (int T, int P)[] _pts;
    private int _drag = -1, _hover = -1;
    private double? _liveT, _liveP;

    public event Action? Changed;
    public Brush Accent { get; set; } = Theme.Yellow;

    public CurveEditor(IEnumerable<(int Temp, int Pct)> points)
    {
        _pts = points.Select(p => (p.Temp, p.Pct)).ToArray();
        Cursor = Cursors.Hand;
    }

    public IReadOnlyList<(int Temp, int Pct)> Points => _pts.Select(p => (p.T, p.P)).ToList();

    public void SetPoints(IEnumerable<(int Temp, int Pct)> points)
    {
        _pts = points.Select(p => (p.Temp, p.Pct)).ToArray();
        InvalidateVisual();
    }

    public void SetLive(double temp, double pct)
    {
        _liveT = temp;
        _liveP = pct;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 360 : s.Width, 210);

    private Point ToPx(double t, double p)
    {
        double w = ActualWidth - ML - MR, h = ActualHeight - MT - MB;
        return new Point(ML + w * (t - TMin) / (TMax - TMin), MT + h * (1 - (p - PMin) / (PMax - PMin)));
    }

    private (double T, double P) FromPx(Point px)
    {
        double w = ActualWidth - ML - MR, h = ActualHeight - MT - MB;
        return (TMin + (px.X - ML) / w * (TMax - TMin), PMin + (1 - (px.Y - MT) / h) * (PMax - PMin));
    }

    private int Hit(Point px)
    {
        for (int i = 0; i < _pts.Length; i++)
        {
            var q = ToPx(_pts[i].T, _pts[i].P);
            if ((q - px).Length <= 14) return i;
        }
        return -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled) return;
        _drag = Hit(e.GetPosition(this));
        if (_drag >= 0) CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var px = e.GetPosition(this);
        if (_drag >= 0 && IsEnabled)
        {
            var (t, p) = FromPx(px);
            int lo = _drag > 0 ? _pts[_drag - 1].T + 2 : (int)TMin;
            int hi = _drag < _pts.Length - 1 ? _pts[_drag + 1].T - 2 : (int)TMax;
            int plo = _drag > 0 ? _pts[_drag - 1].P : (int)PMin;
            int phi = _drag < _pts.Length - 1 ? _pts[_drag + 1].P : (int)PMax;
            _pts[_drag] = (Math.Clamp((int)Math.Round(t), lo, hi), Math.Clamp((int)Math.Round(p), plo, phi));
            InvalidateVisual();
            Changed?.Invoke();
        }
        else
        {
            int h = Hit(px);
            if (h != _hover) { _hover = h; InvalidateVisual(); }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _drag = -1;
        ReleaseMouseCapture();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = -1;
        InvalidateVisual();
    }

    protected override void Draw(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        dc.DrawRoundedRectangle(Theme.Card2, new Pen(Theme.Line, 1), new Rect(ML, MT, w - ML - MR, h - MT - MB), 8, 8);
        var grid = new Pen(Theme.Line, 1) { DashStyle = new DashStyle(new[] { 2.0, 4.0 }, 0) };
        for (int t = 40; t <= 90; t += 10)
        {
            var a = ToPx(t, PMin);
            dc.DrawLine(grid, new Point(a.X, MT), new Point(a.X, h - MB));
            var tx = Txt(t + "°", 9, Theme.Mute);
            dc.DrawText(tx, new Point(a.X - tx.Width / 2, h - MB + 5));
        }
        for (int p = 40; p <= 100; p += 20)
        {
            var a = ToPx(TMin, p);
            dc.DrawLine(grid, new Point(ML, a.Y), new Point(w - MR, a.Y));
            var tx = Txt(p + "%", 9, Theme.Mute);
            dc.DrawText(tx, new Point(ML - tx.Width - 6, a.Y - tx.Height / 2));
        }

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            var first = ToPx(TMin, _pts[0].P);
            ctx.BeginFigure(first, false, false);
            var list = new List<Point> { ToPx(_pts[0].T, _pts[0].P) };
            list.AddRange(_pts.Skip(1).Select(p => ToPx(p.T, p.P)));
            list.Add(ToPx(TMax, _pts[^1].P));
            ctx.PolyLineTo(list, true, true);
        }
        geo.Freeze();
        dc.DrawGeometry(null, MakePen(Accent, 2.5), geo);

        if (_liveT is double lt && _liveP is double lp)
        {
            var q = ToPx(Math.Clamp(lt, TMin, TMax), Math.Clamp(lp, PMin, PMax));
            dc.DrawLine(new Pen(Theme.WithAlpha(Theme.ColorOf(Theme.Ice), 0.6), 1) { DashStyle = DashStyles.Dash }, new Point(q.X, MT), new Point(q.X, h - MB));
            dc.DrawEllipse(Theme.Ice, new Pen(Theme.Card, 2), q, 5, 5);
        }

        for (int i = 0; i < _pts.Length; i++)
        {
            var q = ToPx(_pts[i].T, _pts[i].P);
            bool on = i == _drag || i == _hover;
            dc.DrawEllipse(on ? Theme.Text : Accent, new Pen(Theme.Card, 2), q, on ? 8 : 6, on ? 8 : 6);
            if (on)
            {
                var t = Txt($"{_pts[i].T}°C  {_pts[i].P}%", 11, Theme.Text, bold: true);
                double tx = Math.Min(Math.Max(ML, q.X - t.Width / 2), w - MR - t.Width);
                dc.DrawRoundedRectangle(Theme.Card, new Pen(Theme.Line2, 1), new Rect(tx - 5, q.Y - 32, t.Width + 10, t.Height + 6), 6, 6);
                dc.DrawText(t, new Point(tx, q.Y - 29));
            }
        }
    }
}
