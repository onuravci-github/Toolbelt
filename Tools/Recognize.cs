using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace Toolbelt;

/// <summary>QR / 2D code reading and QR creation (ZXing.Net, loaded only when first used).</summary>
public static class QrService
{
    public enum Kind { Text, Link, Wifi, Email, Phone, Contact }

    public sealed record Result(string Raw, Kind Type, string Format)
    {
        public string WifiName => Field("S");
        public string WifiPassword => Field("P");
        public string WifiSecurity => Field("T");

        string Field(string key)
        {
            var m = Regex.Match(Raw, $@"(?:^WIFI:|;){key}:((?:\\.|[^;])*)", RegexOptions.IgnoreCase);
            return m.Success ? Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1") : "";
        }

        public string OpenTarget => Type switch
        {
            Kind.Link => Raw.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + Raw : Raw,
            Kind.Email => Raw.StartsWith("MATMSG:", StringComparison.OrdinalIgnoreCase) ? null : Raw,
            Kind.Phone => Raw,
            _ => null,
        };
    }

    static Kind Classify(string t)
    {
        var s = t.Trim();
        if (s.StartsWith("WIFI:", StringComparison.OrdinalIgnoreCase)) return Kind.Wifi;
        if (s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("MATMSG:", StringComparison.OrdinalIgnoreCase)) return Kind.Email;
        if (s.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)) return Kind.Phone;
        if (s.StartsWith("BEGIN:VCARD", StringComparison.OrdinalIgnoreCase) || s.StartsWith("MECARD:", StringComparison.OrdinalIgnoreCase)) return Kind.Contact;
        if (ClipboardStore.IsLink(s)) return Kind.Link;
        return Kind.Text;
    }

    /// <summary>All codes found in the image (thread-safe; call from a worker thread).</summary>
    public static List<Result> Decode(BitmapSource img)
    {
        var src = img.Format == PixelFormats.Bgra32 ? img : new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        return Decode(px, w, h);
    }

    public static List<Result> Decode(byte[] bgra, int w, int h)
    {
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats = new[] { BarcodeFormat.QR_CODE, BarcodeFormat.DATA_MATRIX, BarcodeFormat.AZTEC, BarcodeFormat.PDF_417 },
                CharacterSet = "UTF-8",
            },
        };
        var lum = new RGBLuminanceSource(bgra, w, h, RGBLuminanceSource.BitmapFormat.BGRA32);
        var found = reader.DecodeMultiple(lum);
        if (found == null || found.Length == 0)
        {
            var one = reader.Decode(lum);
            found = one == null ? Array.Empty<ZXing.Result>() : new[] { one };
        }
        // small codes on a big screen: try again on an enlarged copy
        if (found.Length == 0 && Math.Max(w, h) < 900)
        {
            var big = Upscale(bgra, w, h, 2);
            found = reader.DecodeMultiple(new RGBLuminanceSource(big, w * 2, h * 2, RGBLuminanceSource.BitmapFormat.BGRA32)) ?? Array.Empty<ZXing.Result>();
        }
        return found.Where(r => !string.IsNullOrEmpty(r.Text))
                    .GroupBy(r => r.Text).Select(g => g.First())
                    .Select(r => new Result(r.Text, Classify(r.Text), r.BarcodeFormat.ToString().Replace("_", " ")))
                    .ToList();
    }

    static byte[] Upscale(byte[] px, int w, int h, int k)
    {
        var o = new byte[w * k * h * k * 4];
        for (int y = 0; y < h * k; y++)
            for (int x = 0; x < w * k; x++)
                Buffer.BlockCopy(px, ((y / k) * w + x / k) * 4, o, (y * w * k + x) * 4, 4);
        return o;
    }

    /// <summary>A crisp QR image of the text (each module a whole number of pixels).</summary>
    public static BitmapSource Create(string text, int size = 360)
    {
        var writer = new ZXing.BarcodeWriterPixelData
        {
            Format = BarcodeFormat.QR_CODE,
            Options = new QrCodeEncodingOptions { Width = size, Height = size, Margin = 2, CharacterSet = "UTF-8", ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.M, DisableECI = true },
        };
        var pd = writer.Write(text);
        var bmp = BitmapSource.Create(pd.Width, pd.Height, 96, 96, PixelFormats.Bgra32, null, pd.Pixels, pd.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    public static string WifiPayload(string ssid, string password, string security)
    {
        static string E(string s) => Regex.Replace(s ?? "", @"([\\;,:""])", @"\$1");
        return string.IsNullOrEmpty(password) ? $"WIFI:T:nopass;S:{E(ssid)};;" : $"WIFI:T:{security};S:{E(ssid)};P:{E(password)};;";
    }
}

/// <summary>
/// Text from an image with the OCR engine built into Windows (offline).
/// Each Windows OCR language is a separate recognizer: the English one drops ç ğ ı İ ö ş ü, so Turkish text needs the
/// Turkish recognizer. It is chosen whenever Turkish is wanted (Turkish UI, or Turkish among the Windows languages) and
/// installed; if it is missing, the Scan tool offers to install Windows' Turkish OCR pack.
/// </summary>
public static class OcrService
{
    /// <summary>Windows' optional feature with the Turkish recognizer.</summary>
    public const string TurkishCapability = "Language.OCR~~~tr-TR~0.0.1.0";

    /// <summary>The installed recognizer languages, as language tags ("tr", "en-US"…).</summary>
    public static List<string> Installed()
    {
        try { return Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList(); }
        catch { return new(); }
    }

    static bool IsTurkish(string tag) => tag != null && (tag.Equals("tr", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("tr-", StringComparison.OrdinalIgnoreCase));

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

    /// <summary>
    /// The recognizer to use: the one picked in settings (if still installed), else Turkish when wanted and installed,
    /// else null = Windows' own choice from the user's languages.
    /// </summary>
    public static string Choose(string setting, bool wantTurkish, IReadOnlyList<string> installed)
    {
        if (!string.IsNullOrEmpty(setting))
        {
            var m = installed.FirstOrDefault(t => t.Equals(setting, StringComparison.OrdinalIgnoreCase));
            if (m != null) return m;
        }
        return wantTurkish ? installed.FirstOrDefault(IsTurkish) : null;
    }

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
        // small crops read much better when enlarged
        BitmapSource src = img;
        int max = (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        double k = Math.Max(img.PixelWidth, img.PixelHeight) < 1400 ? 2 : 1;
        k = Math.Min(k, max / (double)Math.Max(img.PixelWidth, img.PixelHeight));
        if (Math.Abs(k - 1) > 0.01) { var t = new TransformedBitmap(img, new ScaleTransform(k, k)); t.Freeze(); src = t; }
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        using var sb = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, w, h, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var res = await engine.RecognizeAsync(sb);
        if (res == null || res.Lines.Count == 0) return "";
        return Arrange(res.Lines.SelectMany(l => l.Words).Select(w => (w.Text, w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height)));
    }

    /// <summary>
    /// The engine groups text by blocks, so a numbered list comes back as "1. 2. 3." and then the sentences.
    /// Rebuild the lines from where the words really are: words whose vertical middles overlap form one line,
    /// lines go top to bottom, words left to right; a wide gap inside a line becomes a tab-like double space.
    /// </summary>
    public static string Arrange(IEnumerable<(string Text, double X, double Y, double W, double H)> words)
    {
        var list = words.Where(w => !string.IsNullOrWhiteSpace(w.Text)).OrderBy(w => w.Y + w.H / 2).ToList();
        var rows = new List<List<(string Text, double X, double Y, double W, double H)>>();
        foreach (var w in list)
        {
            double mid = w.Y + w.H / 2;
            var row = rows.LastOrDefault(r =>
            {
                double top = r.Min(x => x.Y), bottom = r.Max(x => x.Y + x.H), h = bottom - top;
                return mid > top + h * 0.15 && mid < bottom - h * 0.15;
            });
            if (row == null) rows.Add(row = new());
            row.Add(w);
        }
        var sb = new System.Text.StringBuilder();
        foreach (var r in rows.OrderBy(r => r.Min(x => x.Y)))
        {
            var ws = r.OrderBy(x => x.X).ToList();
            double avgH = ws.Average(x => x.H);
            for (int i = 0; i < ws.Count; i++)
            {
                if (i > 0) sb.Append(ws[i].X - (ws[i - 1].X + ws[i - 1].W) > avgH * 2.2 ? "  " : " ");
                sb.Append(ws[i].Text);
            }
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd();
    }
}
