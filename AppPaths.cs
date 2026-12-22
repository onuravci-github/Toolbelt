namespace Toolbelt;

/// <summary>
/// App identity and data folders.
/// Settings/data: %APPDATA%\Creaps\Toolbelt · cache: %LOCALAPPDATA%\Creaps\Toolbelt.
/// On a Mac: ~/Library/Application Support/Creaps/Toolbelt · ~/Library/Caches/Creaps.Toolbelt.
/// If CREAPS_DATA_DIR is set, everything goes there (for tests).
/// </summary>
public static class AppPaths
{
    /// <summary>App identity: AppUserModelID, single-instance lock, Run registry value name.</summary>
    public const string Id = "Creaps.Toolbelt";
    public const string Name = "Toolbelt";

    /// <summary>Windows start-up: start with the dock hidden (tray + hotkey only).</summary>
    public const string ArgTray = "--tray";
    /// <summary>Asks a running instance to exit cleanly (used by the installer before an update or uninstall).</summary>
    public const string ArgQuit = "--quit";
    public const string ArgRestart = "--restart";

    public static readonly bool IsOverride;
    public static readonly string Data;
    public static readonly string Cache;

    static AppPaths()
    {
        var o = Environment.GetEnvironmentVariable("CREAPS_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(o))
        {
            IsOverride = true;
            Data = Path.GetFullPath(o);
            Cache = Path.Combine(Data, "cache");
        }
        else
        {
#if MAC
            var library = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library");
            Data = Path.Combine(library, "Application Support", "Creaps", Name);
            Cache = Path.Combine(library, "Caches", Id);
#else
            Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Creaps", Name);
            Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Creaps", Name);
#endif
        }
    }

    /// <summary>
    /// Name for the single-instance lock and the open/quit signals. A test copy (CREAPS_DATA_DIR set, e.g. an installer
    /// sandbox) gets its own, so it never talks to the real running Toolbelt.
    /// </summary>
    public static string InstanceId => IsOverride
        ? Id + "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Data.ToLowerInvariant())))[..12]
        : Id;

    public static string Version
    {
        get
        {
            var v = typeof(AppPaths).Assembly.GetName().Version;
            return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }
}
