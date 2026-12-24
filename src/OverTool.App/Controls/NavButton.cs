using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OverTool.App.Controls;

/// <summary>Icone a tratto (viewbox 24x24) della barra laterale.</summary>
public static class Icons
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["dash"] = "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z",
        ["cpu"] = "M7,7 H17 V17 H7 Z M10,10 H14 V14 H10 Z M9,3 V7 M15,3 V7 M9,17 V21 M15,17 V21 M3,9 H7 M3,15 H7 M17,9 H21 M17,15 H21",
        ["gpu"] = "M2,7 H20 V17 H2 Z M20,10 H22 V14 H20 M5,12 A2.5,2.5 0 1 0 10,12 A2.5,2.5 0 1 0 5,12 M14,10 H17 M14,14 H17",
        ["ram"] = "M3,8 H21 V16 H3 Z M7,16 V19 M12,16 V19 M17,16 V19 M7,11 V13 M12,11 V13 M17,11 V13",
        ["io"] = "M4,6 C4,3.5 20,3.5 20,6 C20,8.5 4,8.5 4,6 V18 C4,20.5 20,20.5 20,18 V6 M4,12 C4,14.5 20,14.5 20,12",
        ["fps"] = "M3,17 A9,9 0 1 1 21,17 M12,17 L16,10",
        ["sens"] = "M10,5 A2,2 0 0 1 14,5 V13.2 A4,4 0 1 1 10,13.2 Z",
        ["opt"] = "M13,2 L5,13 H11 L10,22 L19,10 H13 Z",
        ["oc"] = "M5,15 L12,8 L19,15 M5,20 L12,13 L19,20",
        ["ai"] = "M12,3 L13.8,9.2 L20,11 L13.8,12.8 L12,19 L10.2,12.8 L4,11 L10.2,9.2 Z M19,3 V7 M17,5 H21 M5,16 V20 M3,18 H7",
        ["settings"] = "M4,7 H20 M4,17 H20 M9,4 V10 M15,14 V20",
    };

    private static readonly Dictionary<string, Geometry> Cache = new();

    public static Geometry Get(string name)
    {
        if (Cache.TryGetValue(name, out var g)) return g;
        var geo = Geometry.Parse(Paths.TryGetValue(name, out var p) ? p : Paths["dash"]);
        geo.Freeze();
        return Cache[name] = geo;
    }
}

/// <summary>Voce della barra laterale: icona, testo, indicatore giallo quando e' attiva.</summary>
public sealed class NavButton : Canv
{
    private bool _hot, _active;
    private readonly string _icon;
    private string _text;
    public event Action? Click;

    public NavButton(string icon, string text)
    {
        _icon = icon;
        _text = text;
        Cursor = Cursors.Hand;
    }

    public bool Active
    {
        get => _active;
        set { _active = value; InvalidateVisual(); }
    }

    protected override Size MeasureOverride(Size s) => new(double.IsInfinity(s.Width) ? 200 : s.Width, 40);

    protected override void OnMouseEnter(MouseEventArgs e) { _hot = true; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hot = false; InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => Click?.Invoke();

    protected override void Draw(DrawingContext dc)
    {
        var r = new Rect(0, 0, ActualWidth, ActualHeight);
        if (_active)
        {
            var fill = new LinearGradientBrush(Color.FromArgb(46, 255, 214, 10), Color.FromArgb(4, 255, 214, 10), 0);
            dc.DrawRoundedRectangle(fill, null, r, 10, 10);
            dc.DrawRoundedRectangle(Theme.BrandGradient(), null, new Rect(0, 9, 3.5, ActualHeight - 18), 2, 2);
        }
        else if (_hot) dc.DrawRoundedRectangle(Theme.WithAlpha(Theme.SilverC, 0.06), null, r, 10, 10);

        var brush = _active ? Theme.Yellow : _hot ? Theme.Text : Theme.Dim;
        var geo = Icons.Get(_icon);
        dc.PushTransform(new TranslateTransform(16, (ActualHeight - 19) / 2));
        dc.PushTransform(new ScaleTransform(19 / 24.0, 19 / 24.0));
        dc.DrawGeometry(null, MakePen(brush, 1.9), geo);
        dc.Pop();
        dc.Pop();
        var t = Txt(_text, 13, brush, bold: _active);
        dc.DrawText(t, new Point(46, (ActualHeight - t.Height) / 2));
    }
}
