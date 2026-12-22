namespace Toolbelt;

/// <summary>File pictures from the system: the Finder icon, and the Quick Look preview (a video frame, a PDF page, a document…).</summary>
public static class MacThumbs
{
    static readonly Worker Icons_ = new("Finder icons", 4000);

    /// <summary>The Finder icon of a file, folder or app; null if there is none (or its server doesn't answer).</summary>
    public static Task<Pix> Icon(string path, double size = 48) => MacNative.Mac ? Icons_.Ask(() => IconNow(path, size), null, 8000) : Task.FromResult<Pix>(null);

    static unsafe Pix IconNow(string path, double size)
    {
        try
        {
            using var pool = ObjC.Pool.Open();
            var img = ObjC.Call(ObjC.Call("NSWorkspace", "sharedWorkspace"), "iconForFile:", ObjC.Str(path));
            if (img == IntPtr.Zero) return null;
            var r = new CGRect { W = size * 2, H = size * 2 };
            return MacImage.FromCGImage(ObjC.Send(img, ObjC.Sel("CGImageForProposedRect:context:hints:"), (IntPtr)(&r), IntPtr.Zero, IntPtr.Zero));
        }
        catch (Exception e) { App.LogError(e); return null; }
    }

    /// <summary>The Quick Look preview, or null when the file only has an icon.</summary>
    public static async Task<Pix> Preview(string path, double size)
    {
        if (!MacNative.Mac || !ObjC.Load("QuickLookThumbnailing")) return null;
        IntPtr request;
        using (ObjC.Pool.Open())
            request = ObjC.SendUrlSize(ObjC.Call("QLThumbnailGenerationRequest", "alloc"), ObjC.Sel("initWithFileAtURL:size:scale:representationTypes:"), ObjC.FileUrl(path), new CGSize { W = size, H = size }, 2, 4 /* real previews only */);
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
