using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toolbelt;

public static partial class QrService
{
    public static List<Result> Decode(BitmapSource img)
    {
        var src = img.Format == PixelFormats.Bgra32 ? img : new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        return Decode(px, w, h);
    }

    /// <summary>A crisp QR image of the text (each module a whole number of pixels).</summary>
    public static BitmapSource Create(string text, int size = 360)
    {
        var (px, w, h) = CreatePixels(text, size);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }
}

/// <summary>
/// Text from an image with the OCR engine built into Windows (offline).
/// Each Windows OCR language is a separate recognizer: the English one drops ç ğ ı İ ö ş ü, so Turkish text needs the
/// Turkish recognizer. It is chosen whenever Turkish is wanted (Turkish UI, or Turkish among the Windows languages) and
/// installed; if it is missing, the Scan tool offers to install Windows' Turkish OCR pack.
/// </summary>
public static partial class OcrService
{
    /// <summary>Windows' optional feature with the Turkish recognizer.</summary>
    public const string TurkishCapability = "Language.OCR~~~tr-TR~0.0.1.0";

    /// <summary>The installed recognizer languages, as language tags ("tr", "en-US"…).</summary>
    public static List<string> Installed()
    {
        try { return Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList(); }
        catch { return new(); }
    }

    /// <summary>Turkish text is likely: Toolbelt speaks Turkish, or Turkish is one of the user's Windows languages.</summary>
    public static bool WantsTurkish()
    {
        if (Loc.IsTr) return true;
        try { return Windows.System.UserProfile.GlobalizationPreferences.Languages.Any(IsTurkish); }
        catch { return false; }
    }

    /// <summary>Turkish is wanted but Windows has no Turkish recognizer.</summary>
    public static bool TurkishMissing() => PreviewTurkishMissing || WantsTurkish() && !Installed().Any(IsTurkish);
    /// <summary>Tests only: shows the Turkish-pack note, to check its design.</summary>
    internal static bool PreviewTurkishMissing { get; set; }

    static Windows.Media.Ocr.OcrEngine Engine(string language)
    {
        var tag = language ?? Choose(App.Current?.S?.OcrLanguage, WantsTurkish(), Installed());
        Windows.Media.Ocr.OcrEngine engine = null;
        if (tag != null) { try { engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(tag)); } catch { } }
        return engine
            ?? Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
            ?? Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
    }

    /// <summary>
    /// Installs Windows' Turkish OCR pack: PowerShell Add-WindowsCapability, elevated (UAC), hidden. Blocking (a minute or
    /// more while Windows downloads it): call it on a worker thread. 0 = installed, 1 = failed, 2 = the UAC prompt was declined.
    /// </summary>
    public static int InstallTurkish()
    {
        var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var cmd = $"try {{ Add-WindowsCapability -Online -Name '{TurkishCapability}' -ErrorAction Stop | Out-Null; exit 0 }} catch {{ exit 1 }}";
        var psi = new System.Diagnostics.ProcessStartInfo(ps, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"{cmd}\"")
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = System.Diagnostics.Process.Start(psi);
            if (p == null) return 1;
            p.WaitForExit();
            if (p.ExitCode != 0) App.LogError(new Exception($"Turkish OCR pack: Add-WindowsCapability exit code {p.ExitCode}"));
            return p.ExitCode == 0 ? 0 : 1;
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return 2; } // ERROR_CANCELLED
        catch (Exception ex) { App.LogError(ex); return 1; }
    }

    /// <summary>Reads the text. <paramref name="language"/>: a recognizer tag, or null for the automatic choice.</summary>
    public static async Task<string> Read(BitmapSource img, string language = null)
    {
        var engine = Engine(language);
        if (engine == null) return null;
        var conv = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        // underscores are taken out before reading and put back afterwards (OcrMarks)
        var lines = OcrMarks.Find(px, w, h);
        if (lines.Count > 0) px = OcrMarks.Erase(px, w, h, lines);
        double k = OcrMarks.Scale(px, w, h, (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension - 2 * Pad);
        BitmapSource src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        if (Math.Abs(k - 1) > 0.01) src = new TransformedBitmap(src, new ScaleTransform(k, k));
        (px, w, h) = Padded(src);
        using var sb = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, w, h, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var res = await engine.RecognizeAsync(sb);
        if (res == null || res.Lines.Count == 0) return "";
        var words = res.Lines.SelectMany(l => l.Words).Select(r => new OcrMarks.Word
        {
            Text = r.Text, X = (r.BoundingRect.X - Pad) / k, Y = (r.BoundingRect.Y - Pad) / k, W = r.BoundingRect.Width / k, H = r.BoundingRect.Height / k,
        }).ToList();
        OcrMarks.Repair(words, lines);
        return Arrange(words.Select(r => (r.Text, r.X, r.Y, r.W, r.H)));
    }

    /// <summary>Room around the picture: text that touches the edge is read badly.</summary>
    const int Pad = 24;

    static (byte[] Pixels, int W, int H) Padded(BitmapSource s)
    {
        int w = s.PixelWidth, h = s.PixelHeight, W = w + Pad * 2, H = h + Pad * 2;
        var from = new byte[w * h * 4];
        s.CopyPixels(from, w * 4, 0);
        var to = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
        {
            int row = Math.Clamp(y - Pad, 0, h - 1) * w;
            for (int x = 0; x < Pad; x++) { Buffer.BlockCopy(from, row * 4, to, (y * W + x) * 4, 4); Buffer.BlockCopy(from, (row + w - 1) * 4, to, (y * W + W - 1 - x) * 4, 4); }
            Buffer.BlockCopy(from, row * 4, to, (y * W + Pad) * 4, w * 4);
        }
        return (to, W, H);
    }
}
