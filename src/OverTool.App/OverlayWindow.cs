using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverTool.Core.Monitoring;

namespace OverTool.App;

/// <summary>Overlay sempre in primo piano (FPS, CPU, GPU, RAM): trascinabile, tasto destro per chiuderlo.</summary>
public sealed class OverlayWindow : Window
{
    private readonly AppServices _s;
    private readonly StackPanel _rows = new() { Margin = new Thickness(12, 9, 14, 9) };

    public OverlayWindow(AppServices s)
    {
        _s = s;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = false;
        Title = "OverTool overlay";

        Content = new Border
        {
            Background = Theme.WithAlpha(Color.FromRgb(10, 10, 14), 0.94),
            BorderBrush = Theme.Line2,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Child = _rows,
            MinWidth = 150,
        };

        var ov = s.Ui.Overlay;
        var area = SystemParameters.WorkArea;
        Left = ov.X is double x ? Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - 100)) : area.Right - 260;
        Top = ov.Y is double y ? Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - 60)) : area.Top + 24;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch (InvalidOperationException) { /* rilascio durante il drag */ }
            ov.X = Left;
            ov.Y = Top;
            _s.Save();
        };
        MouseRightButtonUp += (_, _) => _s.ToggleOverlay();
        ApplyConfig();
    }

    public void ApplyConfig() => Opacity = Math.Clamp(_s.Ui.Overlay.Alpha, 30, 100) / 100.0;

    private void AddRow(Brush color, string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = color, VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(dot);
        var l = UI.T(label, 12.5, color, bold: true, mono: true);
        Grid.SetColumn(l, 1);
        g.Children.Add(l);
        var v = UI.T(value, 12.5, Theme.Text, bold: true, mono: true);
        Grid.SetColumn(v, 2);
        g.Children.Add(v);
        _rows.Children.Add(g);
    }

    public void UpdateData(Snapshot d)
    {
        var ov = _s.Ui.Overlay;
        _rows.Children.Clear();
        if (ov.Fps && d.Fps.Fps is double fps)
            AddRow(Theme.Mint, "FPS", fps.ToString("0") + (d.Fps.Low1 is double low ? $"   1% {low:0}" : ""));
        if (ov.Cpu)
        {
            var c = d.Cpu;
            AddRow(Theme.Yellow, "CPU", $"{c.Pct,3:0}%" + (c.Temp is double t ? $"  {t:0}°" : "") + (c.Freq is double f ? $"  {f / 1000:0.0}GHz" : ""));
        }
        if (ov.Gpu && d.Gpus.Count > 0)
        {
            var g = d.Gpus[0];
            AddRow(Theme.Orange, "GPU", $"{g.Util ?? 0,3:0}%" + (g.Temp is double t ? $"  {t:0}°" : "") +
                (g.Power is double p ? $"  {p:0}W" : "") + (g.Fan is double fan ? $"  {fan:0}%" : ""));
        }
        if (ov.Ram) AddRow(Theme.Ice, "RAM", $"{d.Ram.Used / 1073741824.0:0.0}/{d.Ram.Total / 1073741824.0:0} GB");
        if (_rows.Children.Count == 0) AddRow(Theme.Dim, "—", "");
    }
}
