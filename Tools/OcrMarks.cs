using System.Text.RegularExpressions;

namespace Toolbelt;

/// <summary>
/// Dots and underscores for the text recognition. The system's engines are made for sentences: in file names, addresses and code
/// they drop an underscore, read it as a space or a hyphen, and put spaces around dots. An underscore is easy to see in the pixels,
/// so it is found there, taken out of the picture before reading, and put back between the words that were read.
/// Pure pixel and text work, shared by the Windows and the Mac app.
/// </summary>
public static class OcrMarks
{
    /// <summary>A word that was read and where it is, in pixels of the picture.</summary>
    public sealed class Word
    {
        public string Text;
        public double X, Y, W, H;
        public double Right => X + W;
    }

    /// <summary>An underscore in the picture (or several in a row).</summary>
    public sealed record Line(int X, int Y, int W, int H, int Count);

    sealed class Blob { public int X0, Y0, X1, Y1, N; public int W => X1 - X0 + 1; public int H => Y1 - Y0 + 1; }

    // ---------- finding ----------

    /// <summary>Which pixels are ink: clearly different from the usual brightness around them (light on dark works too).</summary>
    static bool[] Ink(byte[] px, int w, int h)
    {
        const int B = 24;
        var lum = new byte[w * h];
        for (int i = 0; i < lum.Length; i++) lum[i] = (byte)((px[i * 4] * 29 + px[i * 4 + 1] * 150 + px[i * 4 + 2] * 77) >> 8);
        int bw = (w + B - 1) / B, bh = (h + B - 1) / B;
        // the background of a block is the most common brightness in and around it
        var hist = new int[bw * bh * 32];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) hist[(y / B * bw + x / B) * 32 + (lum[y * w + x] >> 3)]++;
        var back = new byte[bw * bh];
        var sum = new int[32];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                Array.Clear(sum);
                for (int y = Math.Max(0, by - 1); y <= Math.Min(bh - 1, by + 1); y++)
                    for (int x = Math.Max(0, bx - 1); x <= Math.Min(bw - 1, bx + 1); x++)
                        for (int k = 0; k < 32; k++) sum[k] += hist[(y * bw + x) * 32 + k] * (x == bx && y == by ? 3 : 1);
                int best = 0;
                for (int k = 1; k < 32; k++) if (sum[k] > sum[best]) best = k;
                back[by * bw + bx] = (byte)(best * 8 + 4);
            }
        // how strong the writing is there: the soft edges of letters must not tie an underscore to its neighbours
        var strong = new int[bw * bh];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int b = y / B * bw + x / B; strong[b] = Math.Max(strong[b], Math.Abs(lum[y * w + x] - back[b])); }
        var need = new int[bw * bh];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int m = 0;
                for (int y = Math.Max(0, by - 1); y <= Math.Min(bh - 1, by + 1); y++) for (int x = Math.Max(0, bx - 1); x <= Math.Min(bw - 1, bx + 1); x++) m = Math.Max(m, strong[y * bw + x]);
                need[by * bw + bx] = Math.Max(36, m * 45 / 100);
            }
        var ink = new bool[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int b = y / B * bw + x / B; ink[y * w + x] = Math.Abs(lum[y * w + x] - back[b]) > need[b]; }
        return ink;
    }

    static List<Blob> Blobs(bool[] ink, int w, int h)
    {
        var seen = new bool[ink.Length];
        var o = new List<Blob>();
        var stack = new Stack<int>();
        for (int s = 0; s < ink.Length; s++)
        {
            if (!ink[s] || seen[s]) continue;
            var b = new Blob { X0 = int.MaxValue, Y0 = int.MaxValue };
            seen[s] = true;
            stack.Push(s);
            while (stack.Count > 0)
            {
                int p = stack.Pop(), x = p % w, y = p / w;
                b.N++;
                b.X0 = Math.Min(b.X0, x); b.X1 = Math.Max(b.X1, x); b.Y0 = Math.Min(b.Y0, y); b.Y1 = Math.Max(b.Y1, y);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx != 0 && dy != 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int n = ny * w + nx;
                        if (ink[n] && !seen[n]) { seen[n] = true; stack.Push(n); }
                    }
            }
            o.Add(b);
        }
        return o;
    }

    /// <summary>
    /// The underscores in the picture: flat strokes on or under the foot of the letters next to them, with nothing written above
    /// (so the line under a link is not one, and neither is a hyphen or a table border).
    /// </summary>
    public static List<Line> Find(byte[] bgra, int w, int h)
    {
        var found = new List<Line>();
        if (w < 8 || h < 6) return found;
        var ink = Ink(bgra, w, h);
        var blobs = Blobs(ink, w, h);
        var letters = blobs.Where(b => b.H >= 5 && b.H <= 160 && b.W <= b.H * 12).OrderBy(b => b.X0).ToList();
        foreach (var u in blobs)
        {
            if (u.W < 4 || u.H > Math.Max(2, u.W * 0.34) || u.N < u.W * u.H * 0.6) continue;
            // letters close to it on the left or right, tall enough to belong to the same writing
            var near = letters.Where(b => b != u && b.H >= u.H * 2.5 && b.H >= u.W * 0.33 && b.H <= u.W * 6
                && Gap(b, u) <= Math.Max(4, b.H * 2.2) && b.Y0 < u.Y0 && b.Y1 >= u.Y0 - Math.Max(3, b.H * 0.6) && b.Y1 <= u.Y1 + b.H * 0.6).ToList();
            if (!near.Any(b => Gap(b, u) <= Math.Max(3, b.H * 0.75))) continue;
            // under the line the letters stand on: a hyphen is above it, the foot of an "s" or "L" is on it (g and p go below, they don't count)
            int above = near.Count(b => b.Y1 < u.Y0), on = near.Count(b => b.Y1 >= u.Y0 && b.Y1 <= u.Y1);
            if (above == 0 || above < on) continue;
            int tall = near.Max(b => b.H);
            if (u.W < tall * 0.42 || u.W > tall * 6) continue;
            int cut = Math.Max(1, u.W / 6), top = Math.Max(0, u.Y0 - (int)(tall * 0.9));
            bool empty = true;
            for (int y = top; y < u.Y0 - 1 && empty; y++) for (int x = u.X0 + cut; x <= u.X1 - cut; x++) if (ink[y * w + x]) { empty = false; break; }
            if (!empty) continue;
            // one or several: measured by the usual width of a letter in the same row
            var widths = letters.Where(b => b.H >= tall * 0.55 && b.H <= tall * 1.8 && b.W >= b.H * 0.4 && b.W <= b.H * 1.15 && b.Y0 < u.Y0 && b.Y1 > u.Y0 - tall && Gap(b, u) < tall * 12).Select(b => b.W).Order().ToList();
            double one = Math.Max(tall * 0.5, widths.Count > 0 ? widths[widths.Count / 2] : tall * 0.65);
            found.Add(new Line(u.X0, u.Y0, u.W, u.H, u.W < one * 1.66 ? 1 : Math.Max(2, (int)Math.Round(u.W / one / 1.4))));
        }
        return found.OrderBy(l => l.X).ToList();
    }

    internal static double Target = 21;
    /// <summary>How much to enlarge before reading: small screen text reads best when its letters are about 20 pixels tall or more.</summary>
    public static double Scale(byte[] bgra, int w, int h, int maxSide)
    {
        var tall = Blobs(Ink(bgra, w, h), w, h).Where(b => b.H >= 5 && b.H <= 120 && b.W <= b.H * 2 && b.W >= 2).Select(b => b.H).Order().ToList();
        double k = tall.Count == 0 ? 2 : Math.Clamp(Math.Round(Target / tall[tall.Count / 2]), Math.Max(w, h) < 1400 ? 2 : 1, 4);
        k = Math.Min(k, Math.Max(1, Math.Floor(Math.Sqrt(12e6 / ((double)w * h))))); // a whole screen: not more than reads quickly
        return Math.Min(k, maxSide / (double)Math.Max(w, h));
    }

    static int Gap(Blob a, Blob b) => a.X1 < b.X0 ? b.X0 - a.X1 : b.X1 < a.X0 ? a.X0 - b.X1 : 0;

    /// <summary>A copy of the picture without these strokes, their soft edges included (a rest under a letter reads as a cedilla).</summary>
    public static byte[] Erase(byte[] bgra, int w, int h, List<Line> lines)
    {
        var o = (byte[])bgra.Clone();
        var ink = Ink(bgra, w, h);
        foreach (var l in lines)
        {
            int from = (Math.Max(0, l.Y - 3) * w + l.X + l.W / 2) * 4; // above the middle of the stroke: background
            for (int y = Math.Max(0, l.Y - 1); y <= Math.Min(h - 1, l.Y + l.H); y++)
                for (int x = Math.Max(0, l.X - (y < l.Y ? 0 : 2)); x <= Math.Min(w - 1, l.X + l.W + (y < l.Y ? -1 : 1)); x++)
                    if (y >= l.Y && y < l.Y + l.H && x >= l.X && x < l.X + l.W || !ink[y * w + x]) Buffer.BlockCopy(bgra, from, o, (y * w + x) * 4, 4); // never a letter beside it
        }
        return o;
    }

    // ---------- putting back ----------

    /// <summary>Puts the underscores between the words that were read, closes the gaps around dots, and repairs names and addresses.</summary>
    public static void Repair(List<Word> words, List<Line> lines)
    {
        foreach (var l in lines)
        {
            double mid = l.X + l.W / 2.0;
            var same = words.Where(v => l.Y >= v.Y + v.H * 0.4 && l.Y <= v.Y + v.H * 1.6).ToList();
            string mark = new('_', l.Count);
            var inside = same.FirstOrDefault(v => mid > v.X + 1 && mid < v.Right - 1);
            if (inside != null)
            {
                // read as one word: the place inside it follows from the widths
                int at = Math.Clamp((int)Math.Round((l.X - inside.X) / Math.Max(1, inside.W - l.W) * inside.Text.Length), 0, inside.Text.Length);
                inside.Text = inside.Text[..at] + mark + inside.Text[at..];
                continue;
            }
            var left = same.Where(v => v.Right <= mid).MaxBy(v => v.Right);
            var right = same.Where(v => v.X >= mid).MinBy(v => v.X);
            double reach(Word v) => Math.Max(4, v.H * 0.45);
            if (left != null && l.X - left.Right > reach(left)) left = null;
            if (right != null && right.X - (l.X + l.W) > reach(right)) right = null;
            if (left != null)
            {
                left.Text += mark;
                left.W = l.X + l.W - left.X;
                if (right != null) { Join(left, right); words.Remove(right); }
            }
            else if (right != null) { right.Text = mark + right.Text; right.W += right.X - l.X; right.X = l.X; }
        }
        CloseGaps(words);
        foreach (var v in words) v.Text = Name(v.Text);
    }

    static void Join(Word a, Word b)
    {
        double right = Math.Max(a.Right, b.Right), bottom = Math.Max(a.Y + a.H, b.Y + b.H);
        a.Text += b.Text;
        a.Y = Math.Min(a.Y, b.Y);
        a.W = right - a.X;
        a.H = bottom - a.Y;
    }

    /// <summary>"com. creaps . app" back to "com.creaps.app": around a mark the gap decides whether there really was a space.</summary>
    static void CloseGaps(List<Word> words)
    {
        const string marks = "._@/\\";
        for (bool again = true; again;)
        {
            again = false;
            foreach (var a in words.OrderBy(v => v.X).ToList())
            {
                var b = words.Where(v => v != a && v.X >= a.Right - 2 && Math.Min(v.Y + v.H, a.Y + a.H) - Math.Max(v.Y, a.Y) > -Math.Max(a.H, v.H) * 0.15).MinBy(v => v.X);
                if (b == null || a.Text.Length == 0 || b.Text.Length == 0) continue;
                bool path = Regex.IsMatch(a.Text, @"^[A-Z]:$") && b.Text[0] is ('X' or 'N' or '\\');
                if (!path && !marks.Contains(a.Text[^1]) && !marks.Contains(b.Text[0])) continue;
                // ". A" is the end of a sentence far more often than a name
                double most = path ? 0.8 : a.Text[^1] == '.' && char.IsUpper(b.Text[0]) ? 0.16 : 0.36;
                if (b.X - a.Right >= Math.Max(Size(a), Size(b)) * most) continue;
                Join(a, b);
                words.Remove(b);
                again = true;
                break;
            }
        }
    }

    /// <summary>The height of a capital letter in this word's writing (a word like "name" is lower than that).</summary>
    static double Size(Word v) => v.Text.Any(c => char.IsUpper(c) || char.IsDigit(c) || "bdfhklt".Contains(c)) ? v.H : v.Text.Any(char.IsLetter) ? v.H * 1.4 : 0;

    static readonly Regex Technical = new(@"_|@|://|^www\.|\.[a-z]{2,4}(/|$)|\w\.\w+\.\w", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Numbers = new(@"^[vV]?[0-9oOlI]+(\.[0-9oOlI]+)+$", RegexOptions.Compiled);

    /// <summary>What only happens in names, addresses and versions: the Turkish reader writes ı for i there, and o for 0 between dots.</summary>
    public static string Name(string t)
    {
        if (Numbers.IsMatch(t) && t.Any(char.IsDigit))
        {
            bool v = t[0] is 'v' or 'V';
            return (v ? t[..1] : "") + t[(v ? 1 : 0)..].Replace('o', '0').Replace('O', '0').Replace('l', '1').Replace('I', '1');
        }
        // "\" is read as X or N: D:\Work\app comes back as D:XWorkXapp
        if (Regex.IsMatch(t, @"^[A-Z]:[XN\/]\w")) return t[..2] + "\\" + Regex.Replace(t[3..], @"(?<=[\p{Ll}\d_])X(?=[\w])", @"\");
        t = Regex.Replace(t, @"^(https?):[il1|]/", "$1://", RegexOptions.IgnoreCase);
        // an e-mail, a web address, a file or variable name: no dotless ı, unless it is clearly Turkish
        if (Technical.IsMatch(t)) t = Regex.Replace(t, @"(?<![\p{L}])([üÜ])şer(?![\p{L}])", m => m.Groups[1].Value == "ü" ? "user" : "User"); // the commonest word in code
        return Technical.IsMatch(t) && !t.Any(c => "çğöşüÇĞÖŞÜ".Contains(c)) ? t.Replace('ı', 'i').Replace('İ', 'I') : t;
    }
}
