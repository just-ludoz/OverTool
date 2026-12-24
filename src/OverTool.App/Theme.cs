using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace OverTool.App;

/// <summary>Palette OverTool: giallo del logo come colore principale, con sfumature ambra / arancio e neutri grafite / argento.</summary>
public static class Theme
{
    private static Color Hex(string h) => (Color)ColorConverter.ConvertFromString(h);

    private static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    // ---- colori
    public static readonly Color YellowC = Hex("#FFD60A");
    public static readonly Color GoldC = Hex("#FFB800");
    public static readonly Color AmberC = Hex("#FF9500");
    public static readonly Color OrangeC = Hex("#FF6A00");
    public static readonly Color SilverC = Hex("#D9DBE1");
    public static readonly Color IceC = Hex("#5CC8FF");
    public static readonly Color MintC = Hex("#3DDC97");
    public static readonly Color RedC = Hex("#FF4D5E");

    // ---- superfici (grafite caldo)
    public static readonly Brush Bg = Solid(Hex("#0A0A0E"));
    public static readonly Brush Side = Solid(Hex("#0E0E14"));
    public static readonly Brush Card = Solid(Hex("#14141C"));
    public static readonly Brush Card2 = Solid(Hex("#101017"));
    public static readonly Brush Line = Solid(Hex("#262632"));
    public static readonly Brush Line2 = Solid(Hex("#383846"));

    // ---- testo
    public static readonly Brush Text = Solid(Hex("#F4F2EA"));
    public static readonly Brush Dim = Solid(Hex("#A09EAE"));
    public static readonly Brush Mute = Solid(Hex("#615F70"));

    // ---- accenti
    public static readonly Brush Yellow = Solid(YellowC);
    public static readonly Brush Gold = Solid(GoldC);
    public static readonly Brush Amber = Solid(AmberC);
    public static readonly Brush Orange = Solid(OrangeC);
    public static readonly Brush Silver = Solid(SilverC);
    public static readonly Brush Ice = Solid(IceC);
    public static readonly Brush Mint = Solid(MintC);
    public static readonly Brush Red = Solid(RedC);
    public static readonly Brush OnAccent = Solid(Hex("#14110A"));   // testo scuro sui pulsanti gialli

    public static readonly FontFamily Ui = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    /// <summary>Sfumatura del logo: giallo in alto, arancio in basso.</summary>
    public static LinearGradientBrush BrandGradient(bool vertical = true)
    {
        var g = new LinearGradientBrush(YellowC, OrangeC, vertical ? 90 : 0);
        g.Freeze();
        return g;
    }

    public static Brush WithAlpha(Color c, double a)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(255 * a), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public static Color ColorOf(Brush b) => b is SolidColorBrush s ? s.Color : YellowC;

    /// <summary>Colore per un livello: normale = giallo del brand, attenzione = arancio, critico = rosso.</summary>
    public static Brush Level(double? v, double warn = 60, double crit = 85)
    {
        if (v is null) return Dim;
        return v < warn ? Yellow : v < crit ? Orange : Red;
    }

    public static Brush Mix(Brush a, Brush b, double t)
    {
        var c1 = ColorOf(a);
        var c2 = ColorOf(b);
        t = Math.Clamp(t, 0, 1);
        var c = Color.FromRgb((byte)(c1.R + (c2.R - c1.R) * t), (byte)(c1.G + (c2.G - c1.G) * t), (byte)(c1.B + (c2.B - c1.B) * t));
        return Solid(c);
    }

    public static Typeface Face(bool bold = false, bool mono = false) =>
        new(mono ? Mono : Ui, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);

    public static FormattedText Format(string text, double size, Brush brush, double dpi, bool bold = false, bool mono = false) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face(bold, mono), size, brush, dpi);
}
