using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
#if MAC
using Avalonia.Threading;
#else
using System.Windows.Threading;
#endif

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
/// Clipboard history: keeps the list in memory (text only; images stay on disk as PNG + a small JPEG thumbnail) and in
/// clipboard\history.json. This file is shared by the Windows and the Mac app; reading and writing the system clipboard
/// and the image files is in ClipboardStore.Windows.cs and Mac\ClipboardStore.Mac.cs.
/// </summary>
public sealed partial class ClipboardStore
{
    public static string Dir => Path.Combine(AppPaths.Data, "clipboard");
    public static string ImageDir => Path.Combine(Dir, "img");
    static string IndexPath => Path.Combine(Dir, "history.json");

    public readonly List<ClipItem> Items = new();
    public event Action Changed;
    /// <summary>An image arrived (for the automatic QR check).</summary>
    public event Action<ClipItem> ImageAdded;

    readonly Settings _s;
    string _lastSelfHash;
    DispatcherTimer _debounce, _tick;
    public DateTime PausedUntil { get; private set; }
    public bool IsPaused => DateTime.Now < PausedUntil;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public ClipboardStore(Settings s)
    {
        _s = s;
        Load();
        if (_s.Retention == Retention.Session) PurgeUnpinned(save: true); // left over from a session that did not end cleanly
        ApplyRetention();
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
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
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _debounce.Tick += (_, _) => { _debounce.Stop(); Capture(); };
        }
        _debounce.Stop();
        _debounce.Start();
    }

    public void Pause(TimeSpan d) { PausedUntil = d == TimeSpan.Zero ? DateTime.MinValue : DateTime.Now + d; Changed?.Invoke(); }

    static string TrimExe(string a) { a = a.Trim(); return a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a; }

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

    /// <summary>Adds an image given as 32-bit BGRA pixels.</summary>
    internal void AddImage(byte[] px, int width, int height, string source)
    {
        if (width < 2 || height < 2) return;
        var hash = "i:" + Sha(px);
        if (hash == _lastSelfHash) { _lastSelfHash = null; return; }
        var old = Items.FirstOrDefault(i => i.Hash == hash);
        if (old != null)
        {
            Items.Remove(old); old.Time = DateTime.Now; Items.Insert(0, old);
            Save(); Changed?.Invoke();
            return;
        }
        var item = new ClipItem { Kind = ClipKind.Image, Width = width, Height = height, Hash = hash, Source = source };
        try
        {
            Directory.CreateDirectory(ImageDir);
            SaveImageFiles(px, width, height, item);
        }
        catch (Exception ex) { App.LogError(ex); return; }
        Items.Insert(0, item);
        Trim();
        Save();
        Changed?.Invoke();
        ImageAdded?.Invoke(item);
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
            if (!WriteToClipboard(it)) return false;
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

    /// <summary>Adds text to the history without touching the clipboard (unless the history is off or paused).</summary>
    public void AddExternal(string text)
    {
        if (_s.SaveHistory && !IsPaused) AddText(IsLink(text) ? ClipKind.Link : ClipKind.Text, text, null, AppPaths.Name);
    }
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
