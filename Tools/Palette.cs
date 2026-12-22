#if MAC
using Avalonia.Media;
#else
using System.Windows.Media;
using System.Windows.Media.Imaging;
#endif

namespace Toolbelt;

/// <summary>
/// Dominant colours of an image: a 15-bit colour histogram, weighted k-means in Oklab (a perceptual space),
/// then near-identical colours are merged and the largest ones are kept.
/// </summary>
public static class Palette
{
    public readonly record struct Swatch(Color Color, double Share);

#if !MAC
    public static List<Swatch> Extract(BitmapSource img, int count = 10)
    {
        var src = img.Format == PixelFormats.Bgra32 ? img : new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        return Extract(px, w, h, count);
    }
#endif

    public static List<Swatch> Extract(byte[] bgra, int w, int h, int count = 10)
    {
        // 1) histogram over a sample of at most ~250k pixels
        int step = Math.Max(1, (int)Math.Sqrt(w * (double)h / 250_000));
        var cnt = new int[32768];
        var sr = new long[32768]; var sg = new long[32768]; var sb = new long[32768];
        long total = 0;
        for (int y = 0; y < h; y += step)
        {
            int row = y * w * 4;
            for (int x = 0; x < w; x += step)
            {
                int i = row + x * 4;
                if (bgra[i + 3] < 128) continue; // transparent
                int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                int k = (r >> 3) << 10 | (g >> 3) << 5 | (b >> 3);
                cnt[k]++; sr[k] += r; sg[k] += g; sb[k] += b;
                total++;
            }
        }
        if (total == 0) return new();

        var pts = new List<(double L, double A, double B, double W, int N)>();
        for (int k = 0; k < cnt.Length; k++)
        {
            if (cnt[k] == 0) continue;
            var (L, A, B) = Oklab(sr[k] / (double)cnt[k], sg[k] / (double)cnt[k], sb[k] / (double)cnt[k]);
            // dampen huge flat areas so smaller accent colours still get their own cluster
            pts.Add((L, A, B, Math.Pow(cnt[k], 0.75), cnt[k]));
        }

        // 2) weighted k-means with farthest-point seeding (deterministic)
        int kk = Math.Min(Math.Max(count + 6, 16), pts.Count);
        var cent = new List<(double L, double A, double B)>();
        var first = pts.OrderByDescending(p => p.W).First();
        cent.Add((first.L, first.A, first.B));
        var dmin = pts.Select(p => D2(p.L, p.A, p.B, first.L, first.A, first.B)).ToArray();
        while (cent.Count < kk)
        {
            int best = -1; double bv = -1;
            for (int i = 0; i < pts.Count; i++)
            {
                double v = dmin[i] * Math.Sqrt(pts[i].W);
                if (v > bv) { bv = v; best = i; }
            }
            if (best < 0 || bv <= 0) break;
            var c = pts[best];
            cent.Add((c.L, c.A, c.B));
            for (int i = 0; i < pts.Count; i++) dmin[i] = Math.Min(dmin[i], D2(pts[i].L, pts[i].A, pts[i].B, c.L, c.A, c.B));
        }
        var assign = new int[pts.Count];
        for (int it = 0; it < 14; it++)
        {
            for (int i = 0; i < pts.Count; i++)
            {
                int bi = 0; double bd = double.MaxValue;
                for (int c = 0; c < cent.Count; c++)
                {
                    double d = D2(pts[i].L, pts[i].A, pts[i].B, cent[c].L, cent[c].A, cent[c].B);
                    if (d < bd) { bd = d; bi = c; }
                }
                assign[i] = bi;
            }
            var acc = new double[cent.Count, 4];
            for (int i = 0; i < pts.Count; i++)
            {
                int c = assign[i]; double wgt = pts[i].W;
                acc[c, 0] += pts[i].L * wgt; acc[c, 1] += pts[i].A * wgt; acc[c, 2] += pts[i].B * wgt; acc[c, 3] += wgt;
            }
            for (int c = 0; c < cent.Count; c++)
                if (acc[c, 3] > 0) cent[c] = (acc[c, 0] / acc[c, 3], acc[c, 1] / acc[c, 3], acc[c, 2] / acc[c, 3]);
        }

        // 3) clusters with their real pixel share; the shown colour is the most common colour inside the cluster
        var clusters = new List<(double L, double A, double B, long N, int Top, int TopN)>();
        for (int c = 0; c < cent.Count; c++) clusters.Add((cent[c].L, cent[c].A, cent[c].B, 0, -1, 0));
        for (int i = 0; i < pts.Count; i++)
        {
            var cl = clusters[assign[i]];
            cl.N += pts[i].N;
            if (pts[i].N > cl.TopN) { cl.TopN = pts[i].N; cl.Top = i; }
            clusters[assign[i]] = cl;
        }
        clusters = clusters.Where(c => c.N > 0).OrderByDescending(c => c.N).ToList();

        // 4) merge near-identical colours (ΔE in Oklab below ~0.045)
        var merged = new List<(double L, double A, double B, long N, int Top)>();
        foreach (var c in clusters)
        {
            int hit = merged.FindIndex(m => D2(m.L, m.A, m.B, c.L, c.A, c.B) < 0.045 * 0.045);
            if (hit >= 0) { var m = merged[hit]; m.N += c.N; merged[hit] = m; }
            else merged.Add((c.L, c.A, c.B, c.N, c.Top));
        }

        return merged.OrderByDescending(m => m.N).Take(count).Select(m =>
        {
            var p = pts[m.Top];
            var (r, g, b) = FromOklab(p.L, p.A, p.B);
            return new Swatch(Color.FromRgb(r, g, b), m.N / (double)total);
        }).ToList();
    }

    static double D2(double l1, double a1, double b1, double l2, double a2, double b2)
    {
        double dl = l1 - l2, da = a1 - a2, db = b1 - b2;
        return dl * dl + da * da + db * db;
    }

    static double Lin(double c) { c /= 255; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
    static byte Gam(double c) { c = c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055; return (byte)Math.Clamp(Math.Round(c * 255), 0, 255); }

    static (double, double, double) Oklab(double r8, double g8, double b8)
    {
        double r = Lin(r8), g = Lin(g8), b = Lin(b8);
        double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    static (byte, byte, byte) FromOklab(double L, double A, double B)
    {
        double l = L + 0.3963377774 * A + 0.2158037573 * B;
        double m = L - 0.1055613458 * A - 0.0638541728 * B;
        double s = L - 0.0894841775 * A - 1.2914855480 * B;
        l = l * l * l; m = m * m * m; s = s * s * s;
        return (Gam(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s),
                Gam(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s),
                Gam(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s));
    }
}
