using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Toolbelt;

/// <summary>Opening and showing files on a Mac, and the open/save panels.</summary>
public static class Files
{
    /// <summary>A server or USB disk that is gone can keep a simple question waiting for a minute: then the file counts as missing.</summary>
    static T Quick<T>(string path, Func<T> ask, T otherwise)
    {
        try { return !MacNative.Mac || !path.StartsWith("/Volumes/") ? ask() : Task.Run(ask) is var t && t.Wait(500) ? t.Result : otherwise; } catch { return otherwise; }
    }

    public static bool Exists(string p) => Quick(p, () => File.Exists(p) || Directory.Exists(p), false);
    /// <summary>Text with composed letters: macOS often gives "ü" as "u" and a separate "¨", which looks the same but is another text.</summary>
    public static string Composed(string s) { try { return s?.Normalize(System.Text.NormalizationForm.FormC); } catch (ArgumentException) { return s; } }

    /// <summary>
    /// One spelling for one file, so it can't be in the history or on the shelf twice: composed letters and no "/" at the end of a
    /// folder. A disk that tells the two spellings apart (some servers) keeps the one it knows.
    /// </summary>
    public static string Clean(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        if (path.Length > 1 && path.EndsWith('/')) path = path.TrimEnd('/') is { Length: > 0 } p ? p : "/";
        var c = Composed(path);
        return c == path || Exists(c) || !Exists(path) ? c : path;
    }

    /// <summary>A file's size; 0 for folders and missing files.</summary>
    public static long Size(string p) => Quick(p, () => new FileInfo(p) is { Exists: true } f ? f.Length : 0, 0);

    static void Run(string exe, params string[] args)
    {
        if (!MacNative.Mac) return;
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
        }
        catch (Exception e) { App.LogError(e); }
    }

    /// <summary>Where files from the phone go.</summary>
    public static string PhoneFolder => AppPaths.IsOverride ? Path.Combine(AppPaths.Data, "from-phone") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Toolbelt");

    public static void Open(string path) => Run("/usr/bin/open", "--", path);
    public static void Reveal(string path) => Run("/usr/bin/open", "-R", "--", path);

    /// <summary>Creaps Hub on this Mac, or null.</summary>
    public static string Hub => !MacNative.Mac ? null : new[] { "/Applications", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications") }.Select(d => Path.Combine(d, "Creaps Hub.app")).FirstOrDefault(Directory.Exists);
    public static void OpenHub() => Run("/usr/bin/open", "-b", "Creaps.Hub");

    /// <summary>Opens a web, mail, phone or settings link; anything else (a file path hidden in a QR code…) is refused.</summary>
    public static void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto" or "tel" or "x-apple.systempreferences") Run("/usr/bin/open", u.AbsoluteUri);
    }

    public static async Task<string> PickFile(Window owner, string title, FilePickerFileType type, string folder = null)
    {
        var o = new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = new[] { type } };
        if (folder != null) o.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(folder);
        return Clean((await owner.StorageProvider.OpenFilePickerAsync(o)).FirstOrDefault()?.TryGetLocalPath());
    }

    public static async Task<string> SavePng(Window owner, string name) =>
        (await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = name, DefaultExtension = "png",
            FileTypeChoices = new[] { new FilePickerFileType("PNG") { Patterns = new[] { "*.png" }, AppleUniformTypeIdentifiers = new[] { "public.png" } } },
        }))?.TryGetLocalPath();

    public static FilePickerFileType Images => new(Loc.T("scan.filter"))
    {
        Patterns = Pix.Extensions.Select(e => "*" + e).ToArray(), AppleUniformTypeIdentifiers = new[] { "public.image" },
    };
}
