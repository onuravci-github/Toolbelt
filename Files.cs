using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Toolbelt;

/// <summary>Folders and Explorer (the Mac has its own in Mac\Files.cs).</summary>
public static class Files
{
    /// <summary>Opens the folder with the file selected.</summary>
    public static void Reveal(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { App.LogError(ex); }
    }

    /// <summary>Where files from the phone go: Downloads\Toolbelt.</summary>
    public static string PhoneFolder => AppPaths.IsOverride ? Path.Combine(AppPaths.Data, "from-phone") : Path.Combine(Downloads(), "Toolbelt");

    static string Downloads()
    {
        // the user may have moved the Downloads folder to another drive
        try { if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0) return p; } catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, [MarshalAs(UnmanagedType.LPWStr)] out string path);
}
