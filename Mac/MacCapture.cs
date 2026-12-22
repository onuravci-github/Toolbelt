using System.Runtime.InteropServices;
using Avalonia;

namespace Toolbelt;

/// <summary>
/// Pictures of the screens, kept in memory only: ScreenCaptureKit, or the older call if that gives
/// nothing. Needs the Screen Recording permission.
/// </summary>
public static class MacCapture
{
    /// <summary>One screen: where it is (in points) and its picture (in real pixels).</summary>
    public sealed record Shot(PixelRect Bounds, Pix Image);

    /// <summary>Tests and the development preview: pictures to use instead of the real screens.</summary>
    internal static Func<List<Shot>> Fake { get; set; }

    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [DllImport(CG)] static extern unsafe int CGGetActiveDisplayList(uint max, uint* displays, uint* count);
    [DllImport(CG)] static extern CGRect CGDisplayBounds(uint display);
    [DllImport(CG)] static extern IntPtr CGDisplayCopyDisplayMode(uint display);
    [DllImport(CG)] static extern nuint CGDisplayModeGetPixelWidth(IntPtr mode);
    [DllImport(CG)] static extern nuint CGDisplayModeGetWidth(IntPtr mode);
    [DllImport(CG)] static extern IntPtr CGDisplayCreateImage(uint display);

    static unsafe List<uint> Displays()
    {
        var ids = stackalloc uint[16]; uint n = 0;
        CGGetActiveDisplayList(16, ids, &n);
        var l = new List<uint>();
        for (int i = 0; i < n; i++) l.Add(ids[i]);
        return l;
    }

    static double PixelsPerPoint(uint d)
    {
        var m = CGDisplayCopyDisplayMode(d);
        if (m == IntPtr.Zero) return 2;
        double k = CGDisplayModeGetPixelWidth(m) / (double)Math.Max(1, CGDisplayModeGetWidth(m));
        ObjC.Release(m);
        return k;
    }

    static PixelRect Bounds(uint d) { var r = CGDisplayBounds(d); return new PixelRect((int)r.X, (int)r.Y, (int)r.W, (int)r.H); }

    /// <summary>All screens. A screen that can't be captured is left out.</summary>
    public static async Task<List<Shot>> All()
    {
        if (Fake != null) return Fake();
        if (!MacNative.Mac) return new();
        return await Take(Displays());
    }

    /// <summary>The whole screen under the pointer, or null.</summary>
    public static async Task<Pix> AtCursor()
    {
        var (x, y) = MacNative.CursorPos();
        if (Fake != null) return Fake().OrderByDescending(s => Placement.Contains(s.Bounds, x, y)).FirstOrDefault()?.Image;
        if (!MacNative.Mac) return null;
        var all = Displays();
        return (await Take(all.OrderByDescending(d => Placement.Contains(Bounds(d), x, y)).Take(1).ToList())).FirstOrDefault()?.Image;
    }

    static async Task<List<Shot>> Take(List<uint> displays)
    {
        var l = new List<Shot>();
        IntPtr content = IntPtr.Zero;
        try
        {
            if (OperatingSystem.IsMacOSVersionAtLeast(14) && ObjC.Load("ScreenCaptureKit"))
                content = await ObjC.Ask(block => { using var pool = ObjC.Pool.Open(); ObjC.SendBools(ObjC.Class("SCShareableContent"), ObjC.Sel("getShareableContentExcludingDesktopWindows:onScreenWindowsOnly:completionHandler:"), false, false, block); }, 5000);
            foreach (var d in displays)
            {
                var img = content == IntPtr.Zero ? IntPtr.Zero : await Kit(content, d);
                if (img == IntPtr.Zero) img = await Worker.Limit(Task.Run(() => Old(d)), 4000, IntPtr.Zero, late: ObjC.Release);
                if (img == IntPtr.Zero) continue;
                var handle = img;
                var p = await Task.Run(() => MacImage.FromCGImage(handle));
                ObjC.Release(img);
                if (p != null) l.Add(new Shot(Bounds(d), p));
            }
        }
        catch (Exception e) { App.LogError(e); }
        finally { ObjC.Release(content); }
        return l;
    }

    static Task<IntPtr> Kit(IntPtr content, uint display)
    {
        IntPtr filter = IntPtr.Zero, config = IntPtr.Zero;
        using (ObjC.Pool.Open())
        {
            var screen = ObjC.Items(ObjC.Call(content, "displays")).FirstOrDefault(s => (uint)ObjC.Int(s, ObjC.Sel("displayID")) == display);
            if (screen == IntPtr.Zero) return Task.FromResult(IntPtr.Zero);
            // our own windows are never in the picture ("read the screen when Scan opens" runs while the window appears)
            var me = ObjC.Items(ObjC.Call(content, "applications")).Where(x => ObjC.Int(x, ObjC.Sel("processID")) == Environment.ProcessId).ToList();
            filter = ObjC.Send(ObjC.Call("SCContentFilter", "alloc"), ObjC.Sel("initWithDisplay:excludingApplications:exceptingWindows:"), screen, ObjC.Array(me), ObjC.Call("NSArray", "array"));
            config = ObjC.New("SCStreamConfiguration");
            var b = Bounds(display); double k = PixelsPerPoint(display);
            ObjC.SendVoid(config, ObjC.Sel("setWidth:"), (IntPtr)Math.Round(b.Width * k));
            ObjC.SendVoid(config, ObjC.Sel("setHeight:"), (IntPtr)Math.Round(b.Height * k));
            ObjC.SetBool(config, ObjC.Sel("setShowsCursor:"), false);
        }
        return Done();

        async Task<IntPtr> Done()
        {
            try { return await ObjC.Ask(block => { using var pool = ObjC.Pool.Open(); ObjC.SendVoid(ObjC.Class("SCScreenshotManager"), ObjC.Sel("captureImageWithFilter:configuration:completionHandler:"), filter, config, block); }, 5000); }
            finally { ObjC.Release(filter); ObjC.Release(config); }
        }
    }

    static IntPtr Old(uint display)
    {
        try { return CGDisplayCreateImage(display); }
        catch (EntryPointNotFoundException) { return IntPtr.Zero; } // gone from this macOS
    }
}
