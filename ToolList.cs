namespace Toolbelt;

/// <summary>The dock's tools, in their fixed order, and which of them the user wants to see. Shared by the Windows and the Mac app.</summary>
public static class ToolList
{
    public static readonly (string Key, string Icon, string Name)[] All =
    {
        ("clipboard", Icons.Clipboard, "tool.clipboard"),
        ("scan", Icons.Scan, "tool.scan"),
        ("shelf", Icons.Shelf, "tool.shelf"),
        ("color", Icons.Drop, "tool.color"),
        ("snippets", Icons.Snippets, "tool.snippets"),
        ("phone", Icons.Phone, "tool.phone"),
        ("dictate", Icons.Mic, "tool.dictate"),
#if !MAC
        // an action, not a window; macOS looks after its memory itself and has no such call
        ("memory", Icons.Ram, "tool.memory"),
#endif
    };

    public static bool IsShown(Settings s, string key) => !s.HiddenTools.Contains(key);

    /// <summary>The tools on the dock. Their place in this list is their number key, so hiding one leaves no gap.</summary>
    public static List<(string Key, string Icon, string Name)> Shown(Settings s) => All.Where(t => IsShown(s, t.Key)).ToList();

    /// <summary>The tool of a number key (1 = the first one on the dock), or null.</summary>
    public static string AtNumber(Settings s, int number)
    {
        var l = Shown(s);
        return s.DockKeys && number >= 1 && number <= l.Count ? l[number - 1].Key : null;
    }

    /// <summary>Shows or hides a tool. The last one can't be hidden: false, and nothing changes.</summary>
    public static bool Show(Settings s, string key, bool on)
    {
        if (on) s.HiddenTools.RemoveAll(k => k == key);
        else if (IsShown(s, key))
        {
            if (Shown(s).Count <= 1) return false;
            s.HiddenTools.Add(key);
        }
        return true;
    }

    /// <summary>The tool the shortcut opens directly: the last used one, if it is still on the dock.</summary>
    public static string Last(Settings s) => All.Any(t => t.Key == s.LastTool) && IsShown(s, s.LastTool) ? s.LastTool : Shown(s)[0].Key;
}
