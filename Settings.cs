using System.Text.Json;
using System.Text.Json.Serialization;
#if !MAC
using Microsoft.Win32;
#endif

namespace Toolbelt;

public enum DockEdge { Right, Left, Bottom }

/// <summary>User settings, stored in %APPDATA%\Creaps\Toolbelt\settings.json.</summary>
public sealed class Settings
{
    public static string Dir => AppPaths.Data;
    static string FilePath => Path.Combine(Dir, "settings.json");

    /// <summary>"" = follow Windows, "en", "tr".</summary>
    public string Language { get; set; } = "";
#if MAC
    /// <summary>
    /// Global hotkey: modifiers (⌥=1, ⌃=2, ⇧=4, ⌘=8) and the Mac's own key code. A letter or digit is kept as itself too, because
    /// it sits on another key in other keyboard layouts (Turkish F…). Default ⌃⌥Q.
    /// </summary>
    public uint HotkeyMods { get; set; } = 1 | 2;
    public uint HotkeyKey { get; set; } = 12;
    public string HotkeyLetter { get; set; } = "q";
    /// <summary>macOS asks for a permission by itself only once; after that its settings page has to be opened.</summary>
    public bool AskedScreen { get; set; }
    public bool AskedPaste { get; set; }
    /// <summary>"Open at login" was switched on once by itself, or the user has decided.</summary>
    public bool LoginDefaultDone { get; set; }
    /// <summary>What was allowed, and in which version: without an Apple certificate an update makes macOS forget it.</summary>
    public string PermissionVersion { get; set; } = "";
    public bool HadPaste { get; set; }
    public bool HadScreen { get; set; }
    public bool PermissionsLost { get; set; }
    /// <summary>The version being installed; still newer at the next start = it didn't work.</summary>
    public string Updating { get; set; } = "";
#else
    /// <summary>Global hotkey: modifiers (MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8) and virtual key. Default Alt+Q.</summary>
    public uint HotkeyMods { get; set; } = 1;
    public uint HotkeyKey { get; set; } = 0x51;
#endif
    public DockEdge Edge { get; set; } = DockEdge.Right;
    /// <summary>Position along the edge, 0..1 (0.5 = centred).</summary>
    public double EdgeOffset { get; set; } = 0.5;
    /// <summary>A point on the dock's monitor (physical pixels); 0,0 = the primary monitor.</summary>
    public int AnchorX { get; set; }
    public int AnchorY { get; set; }
    /// <summary>The hotkey opens the last used tool directly (otherwise only the dock).</summary>
    public bool HotkeyOpensLastTool { get; set; }
    /// <summary>Tools taken off the dock (<see cref="ToolList"/>). A tool that is new in an update is shown.</summary>
    public List<string> HiddenTools { get; set; } = new();
    /// <summary>1, 2, 3… open the tools while the dock is out; the numbers are shown on it.</summary>
    public bool DockKeys { get; set; } = true;
    public bool StartWithWindows { get; set; }

    // clipboard
    public bool SaveHistory { get; set; } = true;
    public Retention Retention { get; set; } = Retention.Week;
    public int HistoryLimit { get; set; } = 200;
    public bool KeepImages { get; set; } = true;
    public int ImageQuotaMB { get; set; } = 200;
    public SensitiveMode Sensitive { get; set; } = SensitiveMode.ExpireSoon;
    public List<string> ExcludedApps { get; set; } = new();
    /// <summary>Exe path of each ignored app, only to show its icon.</summary>
    public Dictionary<string, string> ExcludedAppPaths { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Choosing an item pastes it into the window you were in.</summary>
    public bool PasteDirectly { get; set; } = true;

    // scan
    /// <summary>A copied image with a QR code shows a small notice with its content.</summary>
    public bool AutoQr { get; set; } = true;
    /// <summary>Opening Scan reads the screen at once.</summary>
    public bool ScanOnOpen { get; set; } = true;
    /// <summary>Windows OCR language tag ("tr", "en-US"…); "" = automatic (Turkish when wanted and installed).</summary>
    public string OcrLanguage { get; set; } = "";

    // dictate
    /// <summary>"small" (quick) or "turbo" (more exact).</summary>
    public string DictateModel { get; set; } = "small";
    /// <summary>"" = the app's language, "tr", "en" or "auto".</summary>
    public string DictateLanguage { get; set; } = "";
#if MAC
    /// <summary>Starts and ends a dictation: ⌃⌥W.</summary>
    public uint DictateMods { get; set; } = 1 | 2;
    public uint DictateKey { get; set; } = 13;
    public string DictateLetter { get; set; } = "w";
#else
    /// <summary>Starts and ends a dictation: Alt+W.</summary>
    public uint DictateMods { get; set; } = 1;
    public uint DictateKey { get; set; } = 0x57;
#endif

#if !MAC
    // memory
    /// <summary>What "Clean RAM" empties. Writing changed data to the disk is off: it takes longer.</summary>
    public MemoryParts MemoryParts { get; set; } = MemoryParts.Programs | MemoryParts.Cache;
#endif

    // shelf
    public bool ShelfKeep { get; set; } = true;
    public List<string> Shelf { get; set; } = new();

    // updates (GitHub releases, through the Creaps Installer)
    public bool CheckForUpdatesAutomatically { get; set; } = true;
    public DateTime LastUpdateCheckUtc { get; set; }
    public string SkippedVersion { get; set; } = "";

    public string LastTool { get; set; } = "clipboard";
    public List<string> RecentColors { get; set; } = new();

    [JsonIgnore] public bool IsFirstRun { get; private set; }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static Settings Load()
    {
        if (File.Exists(FilePath))
        {
            // a file that can't be read is an existing user's: defaults, but never the first-install choices
            try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings(); }
            catch { return new Settings(); }
        }
        // the very first run (no settings file yet): start with Windows, in the tray (the Run value passes --tray).
        // A saved choice is never changed: from now on the file has StartWithWindows.
        return new Settings { IsFirstRun = true, StartWithWindows = true };
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { App.LogError(ex); }
    }

#if MAC
    /// <summary>Open at login (a launch agent). Never touched while tests use CREAPS_DATA_DIR.</summary>
    public static void ApplyStartup(bool on) { if (!AppPaths.IsOverride) LoginItem.Set(on); }
#else
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Writes or removes the HKCU Run value. Never touched while tests use CREAPS_DATA_DIR.</summary>
    public static void ApplyStartup(bool on)
    {
        if (AppPaths.IsOverride) return;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k == null) return;
            if (on) k.SetValue(AppPaths.Id, $"\"{Environment.ProcessPath}\" {AppPaths.ArgTray}");
            else if (k.GetValue(AppPaths.Id) != null) k.DeleteValue(AppPaths.Id, false);
        }
        catch (Exception ex) { App.LogError(ex); }
    }
#endif
}
