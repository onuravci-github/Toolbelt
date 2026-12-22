namespace Toolbelt;

/// <summary>
/// File pictures: the Finder icon, and the preview (a small photo, a video frame, a PDF page…). Picture files are read inside this
/// process; films and documents are drawn by Quick Look, icons by the Finder's icon service. Both services can fail to answer, for
/// ever: each has threads of its own, and there is a substitute for everything, at the end the icon the app draws itself.
/// </summary>
public static class MacThumbs
{
    static readonly Worker Icons_ = new("Finder icons", 4000), Files_ = new("Icon files", 4000), Looks = new("Quick Look", 5000);
    static readonly Worker[] Images_ = { new("Pictures 1", 8000), new("Pictures 2", 8000) };
    static int _turn;
    static Worker Reader => Images_[Interlocked.Increment(ref _turn) & 1] is { Healthy: true } w ? w : Images_[(_turn + 1) & 1];

#if LOCAL_TESTS
    /// <summary>Stands in for the Finder's icon service (tests on every system: one that never answers…).</summary>
    internal static Func<string, Pix> TestFinder;
#endif

    // ---------- icons ----------

    /// <summary>
    /// The Finder icon of a file, folder or app; for an app else the icon in its own files, else Quick Look's. Null when there is
    /// none in time: the caller keeps its drawn icon then. Not having an icon is not an error.
    /// </summary>
    public static async Task<Pix> Icon(string path, double size = 48)
    {
        Func<string, Pix> finder = p => FromFinder(p, size);
        bool ask = MacNative.Mac;
#if LOCAL_TESTS
        if (TestFinder != null) { finder = TestFinder; ask = true; }
#endif
        if (!ask) return null;
        bool app = path.EndsWith(".app", StringComparison.OrdinalIgnoreCase);
        Task<Pix> Own() => Files_.Ask(() => AppIconFile.Read(path, (int)(size * 2)), null, 4000);
        // the icon service has just failed to answer: an app's own file comes first
        if (app && !Icons_.Healthy && await Own() is { } own) return own;
        var icon = await Icons_.Ask(() => finder(path), null, 4000);
        if (icon == null && app) icon = await Own();
        // Quick Look takes its icons from the same service: only asked while that one answers
        if (icon == null && Icons_.Healthy) icon = await FromQuickLook(path, size, 1);
        return icon;
    }

    internal static unsafe Pix FromFinder(string path, double size)
    {
        using var pool = ObjC.Pool.Open();
        var img = ObjC.Call(ObjC.Call("NSWorkspace", "sharedWorkspace"), "iconForFile:", ObjC.Str(path));
        if (img == IntPtr.Zero) return null;
        var r = new CGRect { W = size * 2, H = size * 2 };
        return MacImage.FromCGImage(ObjC.Send(img, ObjC.Sel("CGImageForProposedRect:context:hints:"), (IntPtr)(&r), IntPtr.Zero, IntPtr.Zero));
    }

    // ---------- previews ----------

    /// <summary>Picture files only macOS can read: Photoshop and camera files.</summary>
    static readonly string[] More = { ".psd", ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2", ".raf", ".avif", ".jp2", ".tga" };

    /// <summary>What is in a file, as a small picture; null when it only has an icon. A file that is only in iCloud isn't downloaded for this.</summary>
    public static async Task<Pix> Preview(string path, double size)
    {
        if (await Files_.Ask(() => MacNative.IsCloudOnly(path), true, 4000)) return null;
        int px = (int)(size * 2);
        if (Pix.IsImage(path) || More.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            var p = await Reader.Ask(() => new FileInfo(path) is { Exists: true, Length: > 0 and <= 300 << 20 } ? MacImage.DecodeFile(path, px) ?? (Pix.IsImage(path) ? Pix.Load(path, px) : null) : null, null, 8000);
            if (p != null || Pix.IsImage(path)) return p;
        }
        return await FromQuickLook(path, size, 4);
    }

    // ---------- Quick Look ----------

    const int Limit = 12_000, Tries = 3, Pause = 5 * 60_000;
    static int _misses; static long _missed; // questions in a row without an answer, and when the last one was

    /// <summary>
    /// macOS draws in another process and answers when it is ready, or never: after a few questions without an answer Quick Look is
    /// left alone for some minutes.
    /// </summary>
    /// <param name="kind">What to give: 1 = the file's icon, 4 = a real preview only.</param>
    internal static async Task<Pix> FromQuickLook(string path, double size, nuint kind)
    {
        if (!MacNative.Mac) return null;
        if (Volatile.Read(ref _misses) >= Tries)
        {
            // one question after the pause; the others still get no picture until it is answered
            long since = Interlocked.Read(ref _missed);
            if (Environment.TickCount64 - since < Pause || Interlocked.CompareExchange(ref _missed, Environment.TickCount64, since) != since) return null;
        }
        // the calls themselves run on a thread of their own, because the first one has to reach the service
        bool missed = false;
        var (request, asked) = await Looks.Ask(() => Start(path, size, kind, () => missed = true), default, 5000).ConfigureAwait(false);
        if (request == IntPtr.Zero) return null;
        var answer = await asked.ConfigureAwait(false);
        if (missed) { Interlocked.Exchange(ref _missed, Environment.TickCount64); Interlocked.Increment(ref _misses); } else Volatile.Write(ref _misses, 0);
        return await Looks.Ask(() =>
        {
            using var pool = ObjC.Pool.Open();
            try
            {
                if (missed) ObjC.SendVoid(ObjC.Call("QLThumbnailGenerator", "sharedGenerator"), ObjC.Sel("cancelRequest:"), request);
                return answer == IntPtr.Zero ? null : MacImage.FromCGImage(ObjC.Call(answer, "CGImage"));
            }
            finally { ObjC.Release(answer); ObjC.Release(request); }
        }, null, 5000).ConfigureAwait(false);
    }

    /// <summary>The request (it belongs to the caller) and its coming answer.</summary>
    static (IntPtr Request, Task<IntPtr> Answer) Start(string path, double size, nuint kind, Action missed)
    {
        if (!ObjC.Load("QuickLookThumbnailing")) return default;
        using var pool = ObjC.Pool.Open();
        var request = ObjC.SendUrlSize(ObjC.Call("QLThumbnailGenerationRequest", "alloc"), ObjC.Sel("initWithFileAtURL:size:scale:representationTypes:"), ObjC.FileUrl(path), new CGSize { W = size, H = size }, 2, kind);
        if (request == IntPtr.Zero) return default;
        return (request, ObjC.Ask(block => ObjC.SendVoid(ObjC.Call("QLThumbnailGenerator", "sharedGenerator"), ObjC.Sel("generateBestRepresentationForRequest:completionHandler:"), request, block), Limit, quiet: true, missed));
    }
}
