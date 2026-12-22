using System.Text;

namespace Toolbelt;

/// <summary>
/// The Mac's text recognition: Apple Vision (offline). Which languages it reads depends on the macOS version, so the list is
/// asked from the system; Turkish is used first whenever it is wanted and this macOS knows it.
/// </summary>
public static partial class OcrService
{
    static List<string> _languages;
    /// <summary>Tests and pictures: a language list to use instead of the system's.</summary>
    internal static List<string> TestLanguages { get; set; }

    /// <summary>The languages this macOS can read, as tags ("en-US", "tr-TR"…).</summary>
    public static List<string> Installed()
    {
        if (TestLanguages != null) return TestLanguages;
        if (_languages != null) return _languages;
        if (!MacNative.Mac) return new();
        try
        {
            using var pool = ObjC.Pool.Open();
            ObjC.Load("Vision");
            var r = Request();
            try { _languages = ObjC.Items(ObjC.Call(r, "supportedRecognitionLanguagesAndReturnError:", IntPtr.Zero)).Select(ObjC.Text).ToList(); }
            finally { ObjC.Release(r); }
        }
        catch (Exception e) { App.LogError(e); }
        return _languages ?? new();
    }

    /// <summary>Turkish text is likely: Toolbelt speaks Turkish, or Turkish is one of the user's languages.</summary>
    public static bool WantsTurkish() => Loc.IsTr || MacNative.Languages().Any(IsTurkish);

    /// <summary>Turkish is wanted but this macOS can't read it.</summary>
    public static bool TurkishMissing() => WantsTurkish() && !Installed().Any(IsTurkish);

    static IntPtr Request()
    {
        var r = ObjC.New("VNRecognizeTextRequest");
        ObjC.SendVoid(r, ObjC.Sel("setRecognitionLevel:"), IntPtr.Zero); // accurate
        return r;
    }

    /// <summary>Reads the text; null when text reading isn't available. <paramref name="language"/>: a tag, or null for the automatic choice.</summary>
    public static async Task<string> Read(Pix img, string language = null)
    {
        if (!MacNative.Mac || TestText != null) return TestText ?? "";
        var installed = Installed();
        if (installed.Count == 0) return null;
        var tag = language ?? Choose(App.Current?.S?.OcrLanguage, WantsTurkish(), installed);
        // small crops read much better when enlarged
        return await Task.Run(() => ReadNow(Math.Max(img.Width, img.Height) < 1400 ? img.Resize(2) : img, tag));
    }
    internal static string TestText { get; set; }

    static string ReadNow(Pix img, string tag)
    {
        using var pool = ObjC.Pool.Open();
        IntPtr request = Request(), handler = IntPtr.Zero;
        try
        {
            if (tag != null)
            {
                var order = new List<string> { tag };
                if (!tag.StartsWith("en")) order.Add("en-US"); // mixed text: English words in between stay right
                ObjC.SendVoid(request, ObjC.Sel("setRecognitionLanguages:"), ObjC.Array(order.Select(ObjC.Str).ToList()));
            }
            else ObjC.SetBool(request, ObjC.Sel("setAutomaticallyDetectsLanguage:"), true);
            ObjC.SetBool(request, ObjC.Sel("setUsesLanguageCorrection:"), true);
            handler = ObjC.Send(ObjC.Call("VNImageRequestHandler", "alloc"), ObjC.Sel("initWithData:options:"), ObjC.Data(img.Png()), ObjC.Call("NSDictionary", "dictionary"));
            if (!ObjC.Bool(handler, ObjC.Sel("performRequests:error:"), ObjC.Array(new[] { request }), IntPtr.Zero)) return null;
            var lines = new List<(string, double, double, double, double)>();
            foreach (var o in ObjC.Items(ObjC.Call(request, "results")))
            {
                var best = ObjC.Items(ObjC.Call(o, "topCandidates:", 1)).FirstOrDefault();
                if (best == IntPtr.Zero) continue;
                var r = ObjC.Rect(o, "boundingBox"); // 0..1, counted from the bottom left
                lines.Add((ObjC.Text(ObjC.Call(best, "string")).Normalize(NormalizationForm.FormC), r.X * img.Width, (1 - r.Y - r.H) * img.Height, r.W * img.Width, r.H * img.Height));
            }
            return Arrange(lines);
        }
        finally { ObjC.Release(handler); ObjC.Release(request); }
    }
}
