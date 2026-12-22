namespace Toolbelt;

/// <summary>File pictures from the system: the Finder icon, and the Quick Look preview (a video frame, a PDF page, a document…).</summary>
public static class MacThumbs
{
    static readonly Worker Icons_ = new("Finder icons", 15000);

    /// <summary>
    /// The Finder icon of a file, folder or app: from AppKit, else from Quick Look. Null if neither has one (or a server doesn't
    /// answer); the caller keeps its own drawn icon then. Not having an icon is not an error.
    /// </summary>
    public static async Task<Pix> Icon(string path, double size = 48)
    {
        if (!MacNative.Mac) return null;
        return await Icons_.Ask(() => FromWorkspace(path, size, tiff: false) ?? FromWorkspace(path, size, tiff: true), null, 20000) ?? await FromQuickLook(path, size, 1);
    }

    /// <summary>The first way draws the icon at this size; the second takes all its sizes as one file and shrinks the largest.</summary>
    internal static unsafe Pix FromWorkspace(string path, double size, bool tiff)
    {
        using var pool = ObjC.Pool.Open();
        var img = ObjC.Call(ObjC.Call("NSWorkspace", "sharedWorkspace"), "iconForFile:", ObjC.Str(path));
        if (img == IntPtr.Zero) return null;
        if (tiff) return ObjC.Bytes(ObjC.Call(img, "TIFFRepresentation")) is { Length: > 0 } b ? Pix.Decode(b, (int)(size * 2)) : null;
        var r = new CGRect { W = size * 2, H = size * 2 };
        return MacImage.FromCGImage(ObjC.Send(img, ObjC.Sel("CGImageForProposedRect:context:hints:"), (IntPtr)(&r), IntPtr.Zero, IntPtr.Zero));
    }

    /// <summary>The Quick Look preview, or null when the file only has an icon.</summary>
    public static Task<Pix> Preview(string path, double size) => FromQuickLook(path, size, 4);

    /// <param name="kind">What to give: 1 = the file's icon, 4 = a real preview only.</param>
    internal static async Task<Pix> FromQuickLook(string path, double size, nuint kind)
    {
        if (!MacNative.Mac || !ObjC.Load("QuickLookThumbnailing")) return null;
        IntPtr request;
        using (ObjC.Pool.Open())
            request = ObjC.SendUrlSize(ObjC.Call("QLThumbnailGenerationRequest", "alloc"), ObjC.Sel("initWithFileAtURL:size:scale:representationTypes:"), ObjC.FileUrl(path), new CGSize { W = size, H = size }, 2, kind);
        IntPtr answer = IntPtr.Zero;
        try
        {
            answer = await ObjC.Ask(block => { using var pool = ObjC.Pool.Open(); ObjC.SendVoid(ObjC.Call("QLThumbnailGenerator", "sharedGenerator"), ObjC.Sel("generateBestRepresentationForRequest:completionHandler:"), request, block); }, 15000, quiet: true);
            if (answer == IntPtr.Zero) return null;
            using var pool = ObjC.Pool.Open();
            return MacImage.FromCGImage(ObjC.Call(answer, "CGImage"));
        }
        catch (Exception e) { App.LogError(e); return null; }
        finally { ObjC.Release(answer); ObjC.Release(request); }
    }
}
