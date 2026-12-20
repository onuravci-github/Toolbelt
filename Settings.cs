using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Toolbelt;

public enum DockEdge { Right, Left, Bottom }

/// <summary>User settings, stored in %APPDATA%\Creaps\Toolbelt\settings.json.</summary>
public sealed class Settings
{
    public static string Dir => AppPaths.Data;
    static string FilePath => Path.Combine(Dir, "settings.json");

    /// <summary>"" = follow Windows, "en", "tr".</summary>
    public string Language { get; set; } = "";
    /// <summary>Global hotkey: modifiers (MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8) and virtual key. Default Alt+Q.</summary>
    public uint HotkeyMods { get; set; } = 1;
    public uint HotkeyKey { get; set; } = 0x51;
    public DockEdge Edge { get; set; } = DockEdge.Right;
    /// <summary>Position along the edge, 0..1 (0.5 = centred).</summary>
    public double EdgeOffset { get; set; } = 0.5;
    /// <summary>A point on the dock's monitor (physical pixels); 0,0 = the primary monitor.</summary>
    public int AnchorX { get; set; }
    public int AnchorY { get; set; }
    /// <summary>The dock stays on screen; off (default): it appears only with the hotkey.</summary>
    public bool DockAlwaysVisible { get; set; }
    /// <summary>A tool window closes when you click somewhere else (always on; tests turn it off).</summary>
    [JsonIgnore] public bool CloseOnClickAway { get; set; } = true;
    /// <summary>The hotkey opens the last used tool directly (otherwise only the dock).</summary>
    public bool HotkeyOpensLastTool { get; set; }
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
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
        }
        catch { }
        return new Settings { IsFirstRun = true };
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
}
