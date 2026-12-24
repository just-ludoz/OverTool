using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OverTool.App.Controls;

/// <summary>Interruttore on / off.</summary>
public sealed class ToggleSwitch : Canv
{
    private bool _on;
    public event Action? Changed;
    public Brush Accent { get; set; } = Theme.Yellow;

    public bool IsOn
    {
        get => _on;
        set { if (_on != value) { _on = value; InvalidateVisual(); } }
    }

    public ToggleSwitch() { Cursor = Cursors.Hand; }

    protected override Size MeasureOverride(Size s) => new(46, 26);

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsEnabled) return;
        _on = !_on;
        InvalidateVisual();
        Changed?.Invoke();
    }

    protected override void Draw(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(_on ? Accent : Theme.Line2, null, new Rect(1, 2, 44, 22), 11, 11);
        double x = _on ? 24 : 4;
        dc.DrawEllipse(_on ? Theme.OnAccent : Theme.Text, null, new Point(x + 9, 13), 8, 8);
    }
}

/// <summary>Cursore con valore numerico a destra.</summary>
public sealed class SliderEx : Canv
{
    private double _value;
    private bool _drag;
    public event Action<double>? ValueChanged;

    public double Min { get; set; }
    public double Max { get; set; } = 100;
    public double Step { get; set; } = 1;
    public string Format { get; set; } = "{0:0}";
    public Brush Accent { get; set; } = Theme.Yellow;

    public double Value
    {
        get => _value;
        set { _value = Math.Clamp(value, Min, Max); InvalidateVisual(); }
    }

    public SliderEx() { Cursor = Cursors.Hand; }

    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 240 : s.Width, 32);

    private double TrackWidth => Math.Max(10, ActualWidth - 86);

    private void SetFromX(double x)
    {
        double f = Math.Clamp((x - 8) / (TrackWidth - 16), 0, 1);
        double v = Min + (Max - Min) * f;
        v = Math.Round(v / Step) * Step;
        v = Math.Clamp(v, Min, Max);
        if (Math.Abs(v - _value) < 1e-9) return;
        _value = v;
        InvalidateVisual();
        ValueChanged?.Invoke(v);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled) return;
        _drag = true;
        CaptureMouse();
        SetFromX(e.GetPosition(this).X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag) SetFromX(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _drag = false;
        ReleaseMouseCapture();
    }

    protected override void Draw(DrawingContext dc)
    {
        double tw = TrackWidth, cy = ActualHeight / 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        dc.DrawRoundedRectangle(Theme.Line2, null, new Rect(8, cy - 3, tw - 16, 6), 3, 3);
        double f = Max > Min ? (_value - Min) / (Max - Min) : 0;
        double x = 8 + (tw - 16) * f;
        // se la scala attraversa lo zero (offset) la barra parte dallo zero
        double zero = Min < 0 && Max > 0 ? 8 + (tw - 16) * (0 - Min) / (Max - Min) : 8;
        double a = Math.Min(zero, x), b = Math.Max(zero, x);
        if (b - a > 0.5) dc.DrawRoundedRectangle(Accent, null, new Rect(a, cy - 3, b - a, 6), 3, 3);
        dc.DrawEllipse(Theme.Text, MakePen(Accent, 3), new Point(x, cy), 8, 8);
        string s = string.Format(CultureInfo.InvariantCulture, Format, _value);
        var t = Txt(s, 12, Theme.Text, bold: true, mono: true);
        dc.DrawText(t, new Point(ActualWidth - t.Width, cy - t.Height / 2));
    }
}

/// <summary>Selettore a pillole (una sola voce attiva).</summary>
public sealed class Segmented : Canv
{
    private readonly List<(string Key, string Text)> _items;
    private string _selected;
    public event Action<string>? Changed;
    public Brush Accent { get; set; } = Theme.Yellow;

    public Segmented(IEnumerable<(string Key, string Text)> items, string selected)
    {
        _items = items.ToList();
        _selected = selected;
        Cursor = Cursors.Hand;
    }

    public string Selected
    {
        get => _selected;
        set { _selected = value; InvalidateVisual(); }
    }

    private double ItemWidth(string text) => TextWidth(text, 12, bold: true) + 26;

    protected override Size MeasureOverride(Size s) => new(_items.Sum(i => ItemWidth(i.Text)) + 8, 34);

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsEnabled) return;
        double x = e.GetPosition(this).X - 4;
        foreach (var (key, text) in _items)
        {
            double w = ItemWidth(text);
            if (x >= 0 && x < w)
            {
                if (key != _selected)
                {
                    _selected = key;
                    InvalidateVisual();
                    Changed?.Invoke(key);
                }
                return;
            }
            x -= w;
        }
    }

    protected override void Draw(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(Theme.Card2, new Pen(Theme.Line, 1), new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1), 10, 10);
        double x = 4;
        foreach (var (key, text) in _items)
        {
            double w = ItemWidth(text);
            bool on = key == _selected;
            if (on) dc.DrawRoundedRectangle(Accent, null, new Rect(x, 4, w, ActualHeight - 8), 7, 7);
            var t = Txt(text, 12, on ? Theme.OnAccent : Theme.Dim, bold: true);
            dc.DrawText(t, new Point(x + (w - t.Width) / 2, (ActualHeight - t.Height) / 2));
            x += w;
        }
    }
}

/// <summary>Pulsante pieno o a contorno.</summary>
public sealed class ActionButton : Canv
{
    private bool _hot, _down;
    public event Action? Click;
    public string Text { get; set; }
    public Brush Accent { get; set; } = Theme.Yellow;
    public bool Solid { get; set; }
    public double FontSize { get; set; } = 12;
    public double ButtonHeight { get; set; } = 34;
    public double PadX { get; set; } = 18;

    public ActionButton(string text, bool solid = false, Brush? accent = null)
    {
        Text = text;
        Solid = solid;
        if (accent is not null) Accent = accent;
        Cursor = Cursors.Hand;
    }

    public void SetText(string text) { Text = text; InvalidateMeasure(); InvalidateVisual(); }
    public void SetAccent(Brush b) { Accent = b; InvalidateVisual(); }

    protected override Size MeasureOverride(Size s) => new(TextWidth(Text, FontSize, bold: true) + PadX * 2, ButtonHeight);

    protected override void OnMouseEnter(MouseEventArgs e) { _hot = true; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hot = false; _down = false; InvalidateVisual(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { _down = true; InvalidateVisual(); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool fire = _down && IsEnabled;
        _down = false;
        InvalidateVisual();
        if (fire) Click?.Invoke();
    }

    protected override void Draw(DrawingContext dc)
    {
        var r = new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1);
        var accent = Theme.ColorOf(Accent);
        if (Solid)
        {
            var top = _hot ? Color.FromRgb(255, 232, 70) : accent;
            var fill = new LinearGradientBrush(top, Color.FromRgb((byte)(accent.R * 0.86), (byte)(accent.G * 0.74), accent.B), 90);
            dc.DrawRoundedRectangle(fill, null, r, 10, 10);
        }
        else
        {
            var bg = Theme.WithAlpha(accent, _down ? 0.26 : _hot ? 0.16 : 0.07);
            dc.DrawRoundedRectangle(bg, new Pen(Theme.WithAlpha(accent, _hot ? 0.9 : 0.55), 1), r, 10, 10);
        }
        var t = Txt(Text, FontSize, Solid ? Theme.OnAccent : Accent, bold: true);
        dc.DrawText(t, new Point((ActualWidth - t.Width) / 2, (ActualHeight - t.Height) / 2));
    }
}

/// <summary>Etichetta a pillola (ADMIN, RIAVVIO...).</summary>
public sealed class Tag : Canv
{
    private readonly string _text;
    private readonly Brush _color;

    public Tag(string text, Brush color)
    {
        _text = text;
        _color = color;
    }

    protected override Size MeasureOverride(Size s) => new(TextWidth(_text, 10, bold: true) + 14, 20);

    protected override void Draw(DrawingContext dc)
    {
        var c = Theme.ColorOf(_color);
        dc.DrawRoundedRectangle(Theme.WithAlpha(c, 0.14), new Pen(Theme.WithAlpha(c, 0.5), 1), new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1), 6, 6);
        var t = Txt(_text, 10, _color, bold: true);
        dc.DrawText(t, new Point(7, (ActualHeight - t.Height) / 2));
    }
}
