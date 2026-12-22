#if MAC
using Avalonia.Media;
using Brush = Avalonia.Media.IBrush;
#else
using System.Windows.Media;
#endif

namespace Toolbelt;

/// <summary>HEX, RGB and HSL text of a colour, and back.</summary>
public static class ColorText
{
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    public static string Rgb(Color c) => $"rgb({c.R}, {c.G}, {c.B})";
    public static string Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, h = 0, s = 0;
        if (max != min)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h *= 60;
        }
        return $"hsl({Math.Round(h)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)";
    }
    public static string HslShort(Color c) => Hsl(c).Replace("hsl(", "").Replace(")", "").Replace(",", "");
    public static bool TryParse(string s, out Color c)
    {
        c = default;
        s = s?.Trim().TrimStart('#') ?? "";
        if (s.Length == 3) s = string.Concat(s.Select(ch => $"{ch}{ch}"));
        if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
        c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
    /// <summary>Readable text colour on top of c.</summary>
    public static Brush On(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 150 ? Ui.Hex("#1A1B2E") : Brushes.White;
}
