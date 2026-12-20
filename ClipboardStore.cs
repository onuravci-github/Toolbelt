using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toolbelt;

public enum ClipKind { Text, Link, Image, Files }

public sealed class ClipItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public ClipKind Kind { get; set; }
    public string Text { get; set; }
    public List<string> Files { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string Hash { get; set; }
    public DateTime Time { get; set; } = DateTime.Now;
    public bool Pinned { get; set; }
    public string Source { get; set; }
    /// <summary>Looks like a password, card or IBAN: removed automatically after a minute.</summary>
    public DateTime? ExpiresAt { get; set; }

    [JsonIgnore] public string ImagePath => Path.Combine(ClipboardStore.ImageDir, Id + ".png");
    [JsonIgnore] public string ThumbPath => Path.Combine(ClipboardStore.ImageDir, Id + ".thumb.jpg");
}

/// <summary>When unpinned history is removed.</summary>
public enum Retention { Session, Day, Week, Month, Forever }
public enum SensitiveMode { Off, ExpireSoon, DontSave }

/// <summary>
/// Clipboard history: listens through <see cref="TrayIcon.ClipboardChanged"/>, keeps the list in memory
/// (text only; images stay on disk as PNG + a small JPEG thumbnail) and in clipboard\history.json.
/// </summary>
public sealed class ClipboardStore
{
    public static string Dir => Path.Combine(AppPaths.Data, "clipboard");
    public static string ImageDir => Path.Combine(Dir, "img");
    static string IndexPath => Path.Combine(Dir, "history.json");

    public readonly List<ClipItem> Items = new();
    public event Action Changed;
    /// <summary>An image arrived (for the automatic QR check).</summary>
    public event Action<ClipItem> ImageAdded;

    readonly Settings _s;
    DateTime _ignoreUntil;
    string _lastSelfHash;
    System.Windows.Threading.DispatcherTimer _debounce, _tick;
    public DateTime PausedUntil { get; private set; }
    public bool IsPaused => DateTime.Now < PausedUntil;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public ClipboardStore(Settings s)
    {
        _s = s;
        Load();
        if (_s.Retention == Retention.Session) PurgeUnpinned(save: true); // left over from a session that did not end cleanly
        ApplyRetention();
        _tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _tick.Tick += (_, _) => ApplyRetention();
        _tick.Start();
    }

    void Load()
    {
        try
        {
            if (File.Exists(IndexPath))
            {
                var list = JsonSerializer.Deserialize<List<ClipItem>>(File.ReadAllText(IndexPath), Json);
                if (list != null) Items.AddRange(list.Where(i => i.Kind != ClipKind.Image || File.Exists(i.ImagePath)));
            }
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = IndexPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Items, Json));
            File.Move(tmp, IndexPath, true);
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    // ---------- capture ----------

    /// <summary>Called on WM_CLIPBOARDUPDATE; reads the clipboard a moment later (apps often write several formats).</summary>
    public void OnClipboardChanged()
    {
        if (_debounce == null)
        {
            _debounce = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _debounce.Tick += (_, _) => { _debounce.Stop(); Capture(); };
        }
        _debounce.Stop();
        _debounce.Start();
    }

    public void Pause(TimeSpan d) { PausedUntil = d == TimeSpan.Zero ? DateTime.MinValue : DateTime.Now + d; Changed?.Invoke(); }

    void Capture()
    {
        if (!_s.SaveHistory || IsPaused || DateTime.Now < _ignoreUntil) return;
        IDataObject data = null;
        for (int i = 0; i < 4 && data == null; i++)
        {
            try { data = Clipboard.GetDataObject(); }
            catch { Thread.Sleep(40); }
        }
        if (data == null) return;
        try
        {
            // apps mark secrets (password managers) so clipboard managers skip them
            var fmts = data.GetFormats(false);
            if (fmts.Contains("ExcludeClipboardContentFromMonitorProcessing") || fmts.Contains("Clipboard Viewer Ignore")) return;
            if (fmts.Contains("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms
                && ms.Length >= 4 && BitConverter.ToInt32(ms.ToArray(), 0) == 0) return;

            string source = OwnerProcess();
            if (source != null && _s.ExcludedApps.Any(a => string.Equals(TrimExe(a), source, StringComparison.OrdinalIgnoreCase))) return;

            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                AddText(ClipKind.Files, string.Join("\n", files), files.ToList(), source);
                return;
            }
            if (data.GetDataPresent(DataFormats.UnicodeText))
            {
                var t = data.GetData(DataFormats.UnicodeText) as string;
                if (!string.IsNullOrWhiteSpace(t)) AddText(IsLink(t) ? ClipKind.Link : ClipKind.Text, t, null, source);
                return;
            }
            if (_s.KeepImages)
            {
                var img = ReadImage(data);
                if (img != null) AddImage(img, source);
            }
        }
        catch (Exception ex) { App.LogError(ex); }
    }

    static string TrimExe(string a) { a = a.Trim(); return a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a; }

    static string OwnerProcess()
    {
        try
        {
            var h = GetClipboardOwner();
            if (h == IntPtr.Zero) return null;
            GetWindowThreadProcessId(h, out uint pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return null; }
    }

    static BitmapSource ReadImage(IDataObject data)
    {
        // "PNG" keeps transparency; the DIB path (GetImage) is the fallback
        try
        {
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream png)
            {
                var dec = BitmapDecoder.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var f = dec.Frames[0]; f.Freeze(); return f;
            }
        }
        catch { }
        try { var b = Clipboard.GetImage(); b?.Freeze(); return b; } catch { return null; }
    }

    public static bool IsLink(string t)
    {
        t = t.Trim();
        if (t.Length > 2048 || t.Contains(' ') || t.Contains('\n')) return false;
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")
            || Regex.IsMatch(t, @"^www\.[\w-]+(\.[\w-]+)+(/\S*)?$");
    }

    internal void AddText(ClipKind kind, string text, List<string> files, string source)
    {
        if (text.Length > 200_000) text = text[..200_000];
        var hash = "t:" + Sha(Encoding.UTF8.GetBytes(text));
        if (hash == _lastSelfHash) { _lastSelfHash = null; return; }
        DateTime? exp = null;
        if (kind == ClipKind.Text && _s.Sensitive != SensitiveMode.Off && Sensitive.Looks(text))
        {
            if (_s.Sensitive == SensitiveMode.DontSave) return;
            exp = DateTime.Now.AddMinutes(1);
        }
        var old = Items.FirstOrDefault(i => i.Hash == hash);
        if (old != null)
        {
            Items.Remove(old);
            old.Time = DateTime.Now;
            Items.Insert(0, old);
        }
        else Items.Insert(0, new ClipItem { Kind = kind, Text = text, Files = files, Hash = hash, Source = source, ExpiresAt = exp });
        Trim();
        Save();
        Changed?.Invoke();
    }

    internal void AddImage(BitmapSource img, string source)
    {
        if (img.PixelWidth < 2 || img.PixelHeight < 2) return;
        var conv = img.Format == PixelFormats.Bgra32 || img.Format == PixelFormats.Pbgra32 ? img : new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int stride = conv.PixelWidth * 4;
        var px = new byte[stride * conv.PixelHeight];
        conv.CopyPixels(px, stride, 0);
        var hash = "i:" + Sha(px);
        if (hash == _lastSelfHash) { _lastSelfHash = null; return; }
        var old = Items.FirstOrDefault(i => i.Hash == hash);
        if (old != null)
        {
            Items.Remove(old); old.Time = DateTime.Now; Items.Insert(0, old);
            Save(); Changed?.Invoke();
            return;
        }
        var item = new ClipItem { Kind = ClipKind.Image, Width = conv.PixelWidth, Height = conv.PixelHeight, Hash = hash, Source = source };
        try
        {
            Directory.CreateDirectory(ImageDir);
            var full = BitmapSource.Create(conv.PixelWidth, conv.PixelHeight, 96, 96, conv.Format, null, px, stride);
            full.Freeze();
            SavePng(full, item.ImagePath);
            SaveThumb(full, item.ThumbPath);
        }
        catch (Exception ex) { App.LogError(ex); return; }
        Items.Insert(0, item);
        Trim();
        Save();
        Changed?.Invoke();
        ImageAdded?.Invoke(item);
    }

    static void SavePng(BitmapSource b, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(b));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    static void SaveThumb(BitmapSource b, string path)
    {
        double s = Math.Min(1.0, 400.0 / Math.Max(b.PixelWidth, b.PixelHeight * 1.6));
        BitmapSource t = s < 1 ? new TransformedBitmap(b, new ScaleTransform(s, s)) : b;
        // flatten transparency onto the card colour so the JPEG looks right
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1C, 0x33)), null, new Rect(0, 0, t.PixelWidth, t.PixelHeight));
            dc.DrawImage(t, new Rect(0, 0, t.PixelWidth, t.PixelHeight));
        }
        var rt = new RenderTargetBitmap(Math.Max(1, t.PixelWidth), Math.Max(1, t.PixelHeight), 96, 96, PixelFormats.Pbgra32);
        rt.Render(dv);
        var enc = new JpegBitmapEncoder { QualityLevel = 86 };
        enc.Frames.Add(BitmapFrame.Create(rt));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b))[..24];

    // ---------- limits and retention ----------

    void Trim()
    {
        int limit = Math.Max(10, _s.HistoryLimit);
        var unpinned = Items.Where(i => !i.Pinned).ToList();
        foreach (var it in unpinned.Skip(limit)) RemoveInternal(it);
        // image space limit
        long quota = (long)Math.Max(20, _s.ImageQuotaMB) * 1024 * 1024, used = 0;
        foreach (var it in Items.Where(i => i.Kind == ClipKind.Image).ToList())
        {
            long len = 0;
            try { len = new FileInfo(it.ImagePath).Length; } catch { }
            used += len;
            if (used > quota && !it.Pinned) RemoveInternal(it);
        }
    }

    public void ApplyRetention()
    {
        var now = DateTime.Now;
        DateTime cut = _s.Retention switch
        {
            Retention.Day => now.AddDays(-1),
            Retention.Week => now.AddDays(-7),
            Retention.Month => now.AddDays(-30),
            _ => DateTime.MinValue,
        };
        var gone = Items.Where(i => !i.Pinned && (i.Time < cut || (i.ExpiresAt != null && i.ExpiresAt < now))).ToList();
        if (gone.Count == 0) return;
        foreach (var it in gone) RemoveInternal(it);
        Save();
        Changed?.Invoke();
    }

    /// <summary>"Clear when the computer shuts down": removes unpinned items (called on exit / session end).</summary>
    public void OnExit()
    {
        if (_s.Retention == Retention.Session) PurgeUnpinned(save: true);
        else Save();
    }

    void PurgeUnpinned(bool save)
    {
        foreach (var it in Items.Where(i => !i.Pinned).ToList()) RemoveInternal(it);
        if (save) Save();
    }

    void RemoveInternal(ClipItem it)
    {
        Items.Remove(it);
        if (it.Kind == ClipKind.Image)
        {
            try { File.Delete(it.ImagePath); } catch { }
            try { File.Delete(it.ThumbPath); } catch { }
        }
    }

    public void Remove(ClipItem it) { RemoveInternal(it); Save(); Changed?.Invoke(); }

    public void Clear(bool includePinned)
    {
        foreach (var it in Items.Where(i => includePinned || !i.Pinned).ToList()) RemoveInternal(it);
        Save();
        Changed?.Invoke();
    }

    public void TogglePin(ClipItem it) { it.Pinned = !it.Pinned; it.ExpiresAt = null; Save(); Changed?.Invoke(); }

    public long DiskBytes()
    {
        try { return Directory.Exists(Dir) ? new DirectoryInfo(Dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
        catch { return 0; }
    }

    // ---------- putting an item back on the clipboard ----------

    public bool CopyToClipboard(ClipItem it)
    {
        try
        {
            _ignoreUntil = DateTime.Now.AddMilliseconds(400);
            switch (it.Kind)
            {
                case ClipKind.Image:
                    var bmp = LoadFull(it);
                    if (bmp == null) return false;
                    var dobj = new DataObject();
                    dobj.SetImage(bmp);
                    using (var ms = new MemoryStream())
                    {
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(bmp));
                        enc.Save(ms);
                        dobj.SetData("PNG", new MemoryStream(ms.ToArray()));
                    }
                    Clipboard.SetDataObject(dobj, true);
                    break;
                case ClipKind.Files:
                    var col = new System.Collections.Specialized.StringCollection();
                    col.AddRange(it.Files.Where(File.Exists).Concat(it.Files.Where(Directory.Exists)).Distinct().ToArray());
                    if (col.Count == 0) { Clipboard.SetText(it.Text); break; }
                    Clipboard.SetFileDropList(col);
                    break;
                default:
                    Clipboard.SetText(it.Text);
                    break;
            }
            // move to the top
            Items.Remove(it);
            it.Time = DateTime.Now;
            Items.Insert(0, it);
            Save();
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex) { App.LogError(ex); return false; }
    }

    /// <summary>Puts text on the clipboard without adding it to history twice.</summary>
    public void SetTextQuiet(string text)
    {
        _ignoreUntil = DateTime.Now.AddMilliseconds(400);
        try { Clipboard.SetText(text); } catch (Exception ex) { App.LogError(ex); }
    }

    /// <summary>Puts an image on the clipboard without adding it to history or triggering the QR check.</summary>
    public void SetImageQuiet(BitmapSource b)
    {
        _ignoreUntil = DateTime.Now.AddMilliseconds(600);
        try { Clipboard.SetImage(b); } catch (Exception ex) { App.LogError(ex); }
    }

    /// <summary>Adds text to the history without touching the clipboard.</summary>
    public void AddExternal(string text) => AddText(IsLink(text) ? ClipKind.Link : ClipKind.Text, text, null, AppPaths.Name);

    public static BitmapSource LoadFull(ClipItem it)
    {
        try
        {
            using var fs = File.OpenRead(it.ImagePath);
            var d = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var f = d.Frames[0]; f.Freeze(); return f;
        }
        catch { return null; }
    }

    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}

/// <summary>Spots text that should not stay in history: card numbers, IBANs and password-like tokens.</summary>
public static class Sensitive
{
    public static bool Looks(string t)
    {
        t = t.Trim();
        if (t.Length < 8 || t.Length > 64 || t.Contains('\n')) return false;
        var digits = new string(t.Where(char.IsDigit).ToArray());
        // card number: 13-19 digits (spaces/dashes allowed) that pass the Luhn check
        if (Regex.IsMatch(t, @"^[\d \-]{13,23}$") && digits.Length is >= 13 and <= 19 && Luhn(digits)) return true;
        // IBAN with a valid checksum
        var compact = t.Replace(" ", "").ToUpperInvariant();
        if (Regex.IsMatch(compact, @"^[A-Z]{2}\d{2}[A-Z0-9]{11,30}$") && IbanOk(compact)) return true;
        // password-like: one token, no spaces, not a link or path, and at least 3 of: lower, upper, digit, symbol
        if (t.Contains(' ') || t.Contains('/') || t.Contains('\\') || t.Contains('@') && t.Contains('.') || t.Length > 40) return false;
        int kinds = (t.Any(char.IsLower) ? 1 : 0) + (t.Any(char.IsUpper) ? 1 : 0) + (t.Any(char.IsDigit) ? 1 : 0)
            + (t.Any(c => !char.IsLetterOrDigit(c)) ? 1 : 0);
        return kinds >= 4 || kinds == 3 && t.Length >= 12 && !t.Contains('_') && !t.Contains('.');
    }

    static bool Luhn(string d)
    {
        int sum = 0; bool alt = false;
        for (int i = d.Length - 1; i >= 0; i--)
        {
            int n = d[i] - '0';
            if (alt) { n *= 2; if (n > 9) n -= 9; }
            sum += n; alt = !alt;
        }
        return sum % 10 == 0;
    }

    static bool IbanOk(string s)
    {
        var r = s[4..] + s[..4];
        int mod = 0;
        foreach (char c in r)
        {
            int v = char.IsDigit(c) ? c - '0' : c - 'A' + 10;
            mod = v >= 10 ? (mod * 100 + v) % 97 : (mod * 10 + v) % 97;
        }
        return mod == 1;
    }
}
