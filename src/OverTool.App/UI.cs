using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OverTool.App.Controls;
using OverTool.Core.Localization;
using OverTool.Core.Monitoring;

namespace OverTool.App;

/// <summary>Piccola libreria per costruire le pagine a codice con lo stile OverTool.</summary>
public static class UI
{
    public static string L(string key) => Loc.T(key);

    public static TextBlock T(string text, double size = 13, Brush? fg = null, bool bold = false, bool mono = false, bool wrap = false)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = fg ?? Theme.Text,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontFamily = mono ? Theme.Mono : Theme.Ui,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>Scheda con titolo opzionale e barra colorata a sinistra.</summary>
    public static Border Card(UIElement content, string? titleKey = null, Brush? stripe = null, double pad = 18, double margin = 6)
    {
        var inner = new StackPanel();
        if (titleKey is not null)
            inner.Children.Add(new TextBlock
            {
                Text = L(titleKey).ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Theme.Dim,
                Margin = new Thickness(0, 0, 0, 12), FontFamily = Theme.Ui,
            });
        inner.Children.Add(content);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (stripe is not null)
            grid.Children.Add(new Border { Width = 4, Background = stripe, CornerRadius = new CornerRadius(14, 0, 0, 14) });
        Grid.SetColumn(inner, 1);
        inner.Margin = new Thickness(pad);
        grid.Children.Add(inner);

        return new Border
        {
            Background = Theme.Card,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(margin),
            Child = grid,
            ClipToBounds = true,
        };
    }

    /// <summary>Elementi in n colonne di uguale larghezza.</summary>
    public static UniformGrid Cols(int n, params UIElement[] items)
    {
        var g = new UniformGrid { Columns = n };
        foreach (var i in items) g.Children.Add(i);
        return g;
    }

    public static StackPanel V(params UIElement[] items)
    {
        var s = new StackPanel();
        foreach (var i in items) s.Children.Add(i);
        return s;
    }

    public static StackPanel H(params UIElement[] items)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) s.Children.Add(i);
        return s;
    }

    public static T M<T>(this T el, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement
    {
        el.Margin = new Thickness(l, t, r, b);
        return el;
    }

    public static TextBlock Dim(string text, double size = 12, bool wrap = true) => T(text, size, Theme.Dim, wrap: wrap);

    /// <summary>Riga "interruttore + testo" usata nelle impostazioni.</summary>
    public static Grid ToggleRow(ToggleSwitch toggle, string title, string? desc = null)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toggle.VerticalAlignment = VerticalAlignment.Top;
        toggle.Margin = new Thickness(0, 0, 12, 0);
        g.Children.Add(toggle);
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(T(title, 13, Theme.Text, bold: true, wrap: true));
        if (desc is not null) col.Children.Add(Dim(desc, 12));
        Grid.SetColumn(col, 1);
        g.Children.Add(col);
        return g;
    }

    public static MessageBoxResult Ask(string text, MessageBoxButton buttons = MessageBoxButton.OKCancel, MessageBoxImage icon = MessageBoxImage.Question) =>
        MessageBox.Show(Application.Current.MainWindow, text, "OverTool", buttons, icon);

    public static void Info(string text) => Ask(text, MessageBoxButton.OK, MessageBoxImage.Information);
    public static void Warn(string text) => Ask(text, MessageBoxButton.OK, MessageBoxImage.Warning);
    public static void Error(string text) => Ask(text, MessageBoxButton.OK, MessageBoxImage.Error);
}

/// <summary>Elenco chiave / valore aggiornabile (etichetta a sinistra, valore monospazio a destra).</summary>
public sealed class KvList : StackPanel
{
    private readonly Dictionary<string, TextBlock> _values = new();

    public KvList Row(string id, string label)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(UI.T(label, 12.5, Theme.Dim));
        var v = UI.T("--", 12.5, Theme.Text, mono: true);
        v.HorizontalAlignment = HorizontalAlignment.Right;
        v.TextTrimming = TextTrimming.CharacterEllipsis;
        v.MaxWidth = 330;
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        Children.Add(g);
        _values[id] = v;
        return this;
    }

    public void Set(string id, string? text, Brush? brush = null)
    {
        if (!_values.TryGetValue(id, out var v)) return;
        v.Text = text ?? Loc.T("none");
        v.Foreground = brush ?? Theme.Text;
    }
}

/// <summary>Pagina scorrevole: i contenuti vanno in Body, Refresh riceve i dati aggiornati.</summary>
public abstract class PageBase : ScrollViewer
{
    protected readonly StackPanel Body = new() { Margin = new Thickness(0, 2, 14, 18) };

    protected PageBase()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Content = Body;
        Focusable = false;
        Padding = new Thickness(0);
    }

    public abstract void Refresh(MonitorState state);

    /// <summary>Chiamato quando la pagina diventa visibile.</summary>
    public virtual void OnShown() { }

    protected static string Pct(double? v) => v is null ? Loc.T("none") : v.Value.ToString("0") + " %";
}
