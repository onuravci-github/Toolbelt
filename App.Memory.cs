using System.ComponentModel;

namespace Toolbelt;

/// <summary>"Clean RAM" on the dock: no window, one click cleans and a small notice says what it brought.</summary>
public partial class App
{
    bool _cleaning;

    async void CleanMemory()
    {
        if (_cleaning) return;
        _cleaning = true;
        Dock.Flash("memory");
        Notice.Say(Icons.Ram, Loc.T("memory.working"), MemoryCleaner.HelperRunning ? "" : Loc.T("memory.permission"), 120);
        try
        {
            var r = await MemoryCleaner.Clean(S.MemoryParts);
            var (title, text) = MemoryText(r);
            Notice.Say(Icons.Ram, title, text, 7);
        }
        catch (MemoryCleaner.PermissionRefused) { Notice.Say(Icons.Ram, Loc.T("memory.refused"), Loc.T("memory.refused.desc"), 7); }
        catch (Exception ex)
        {
            LogError(ex);
            Notice.Say(Icons.Ram, Loc.T("memory.failed"), ex is Win32Exception ? ex.Message : "", 7);
        }
        finally { _cleaning = false; }
    }

    internal static (string Title, string Text) MemoryText(MemoryResult r) => (
        r.Freed < 50L << 20 ? Loc.T("memory.nothing") : Loc.F("memory.freed", Size(r.Freed)),
        Loc.F("memory.used", Size(r.Before.Used), Size(r.After.Used)) + "\n" + Loc.F("memory.cache", Size(r.Before.Cache), Size(r.After.Cache)));

    static string Size(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.0", Loc.Culture) + " GB"
        : (bytes >> 20) + " MB";
}
