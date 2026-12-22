using Avalonia.Threading;

namespace Toolbelt;

/// <summary>The Mac side of the clipboard history: noticing copies, reading and writing the pasteboard, and the image files.</summary>
public sealed partial class ClipboardStore
{
    int _seen;
    AppInfo _from;
    DispatcherTimer _poll;
    /// <summary>The app the user works in, kept up to date here (macOS sends no message for clipboard changes, so it is checked twice a second).</summary>
    public AppInfo LastApp { get; private set; }

    /// <summary>Starts noticing copies. What is on the clipboard already is left alone.</summary>
    public void Watch()
    {
        _seen = MacBoard.Count;
        _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _poll.Tick += (_, _) => Poll();
        _poll.Start();
    }

    bool _polling;
    int _writes; // our own copies

    internal async void Poll()
    {
        if (_polling) return; // the last look isn't answered yet
        _polling = true;
        try
        {
            var before = LastApp;
            if (MacNative.FrontApp() is { } a) LastApp = a;
            int writes = _writes, n = await MacBoard.Ask(() => MacBoard.Count, -1);
            if (n == -1 || n == _seen || writes != _writes) return;
            _seen = n;
            // the copy may be from the app that was in front a moment ago (copy, then ⌘Tab): an ignored one counts then too
            _from = before != null && Ignored(before) ? before : LastApp;
            OnClipboardChanged();
        }
        catch (Exception ex) { App.LogError(ex); }
        finally { _polling = false; }
    }

    /// <summary>What was copied, read away from the screens.</summary>
    sealed record Copied(ClipKind Kind, string Text, List<string> Files, Pix Image, byte[] File);

    internal async void Capture()
    {
        if (!_s.SaveHistory || IsPaused || _from != null && Ignored(_from)) return;
        try
        {
            string source = _from?.Name;
            bool images = _s.KeepImages;
            int writes = _writes;
            var c = await MacBoard.Ask(() => Read(images), null, 30000);
            if (c == null || writes != _writes || !_s.SaveHistory || IsPaused) return;
            if (c.Kind == ClipKind.Image) AddImage(c.Image, source, c.File); else AddText(c.Kind, c.Text, c.Files, source);
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    static Copied Read(bool images)
    {
        // "asks every time" or "never": reading would only bring up a question at every copy; the clipboard window explains it
        if (MacBoard.Access is 1 or 3) return null;
        var types = MacBoard.Types();
        // apps mark secrets (password managers) so clipboard managers skip them
        if (MacBoard.IsSecret(types)) return null;
        if (MacBoard.HasFiles(types) && MacBoard.FilePaths() is { Count: > 0 } files) return new(ClipKind.Files, string.Join("\n", files), files, null, null);
        bool image = images && MacBoard.HasImage(types);
        if (MacBoard.HasText(types))
        {
            var t = MacBoard.Text();
            // a picture copied in a browser also carries its address: then the picture is meant
            if (!string.IsNullOrWhiteSpace(t) && !(image && IsLink(t))) return new(IsLink(t) ? ClipKind.Link : ClipKind.Text, t, null, null, null);
        }
        return image && MacBoard.Image() is { } data && Pix.Decode(data) is { } p ? new(ClipKind.Image, null, null, p, data) : null;
    }

    bool Ignored(AppInfo a) => _s.ExcludedApps.Any(n => string.Equals(TrimExe(n), a.Name, StringComparison.OrdinalIgnoreCase)
        || a.Path != null && _s.ExcludedAppPaths.TryGetValue(n, out var p) && p == a.Path);

    byte[] _asFile;

    internal void AddImage(Pix p, string source, byte[] file = null)
    {
        // a copied PNG is kept as it is instead of being written again
        _asFile = file is { Length: > 8 } && file[0] == 0x89 && file[1] == 'P' ? file : null;
        try { AddImage(p.Bgra, p.Width, p.Height, source); } finally { _asFile = null; }
    }

    void SaveImageFiles(byte[] px, int width, int height, ClipItem item)
    {
        var full = new Pix(px, width, height);
        File.WriteAllBytes(item.ImagePath, _asFile ?? full.Png());
        double s = Math.Min(1.0, 400.0 / Math.Max(width, height * 1.6));
        // flattened onto the card colour so the JPEG looks right
        File.WriteAllBytes(item.ThumbPath, (s < 1 ? full.Resize(s) : full).Flatten(0x1B, 0x1C, 0x33).Jpeg(86));
    }

    bool WriteToClipboard(ClipItem it) => Own(() =>
    {
        switch (it.Kind)
        {
            case ClipKind.Image: return File.Exists(it.ImagePath) && MacBoard.SetImage(File.ReadAllBytes(it.ImagePath));
            case ClipKind.Files:
                var there = it.Files.Where(Files.Exists).Distinct().ToList();
                return there.Count == 0 ? MacBoard.SetText(it.Text) : MacBoard.SetFiles(there);
            default: return MacBoard.SetText(it.Text);
        }
    });

    /// <summary>A copy made by Toolbelt itself: it is not a new item.</summary>
    bool Own(Func<bool> write)
    {
        try { return write(); }
        catch (Exception ex) { App.LogError(ex); return false; }
        finally { _writes++; if (MacBoard.Count is var n && n != -1) _seen = n; }
    }

    /// <summary>Puts text on the clipboard without adding it to history twice.</summary>
    public bool SetTextQuiet(string text) => Own(() => MacBoard.SetText(text));
    /// <summary>Puts files on the clipboard without adding them to the history.</summary>
    public bool SetFilesQuiet(IReadOnlyList<string> paths) => Own(() => MacBoard.SetFiles(paths));
    /// <summary>Puts an image on the clipboard without adding it to history or triggering the QR check.</summary>
    public bool SetImageQuiet(Pix p) => Own(() => MacBoard.SetImage(p.Png()));

    public static Pix LoadFull(ClipItem it) => Pix.Load(it.ImagePath);
}
