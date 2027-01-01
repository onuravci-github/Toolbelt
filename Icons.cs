namespace Toolbelt;

public static partial class Ui
{
    // the names of the small symbols: Segoe MDL2 codes on Windows, drawn as paths on a Mac (Mac\GlyphIcon.cs)
    public const string GCopy = "\uE8C8", GPin = "\uE718", GUnpin = "\uE77A", GDelete = "\uE74D", GSearch = "\uE721",
        GClose = "\uE8BB", GLink = "\uE71B", GDoc = "\uE8A5", GFolder = "\uE838", GOpen = "\uE8A7", GAdd = "\uE710",
        GRefresh = "\uE72C", GSettings = "\uE713", GPicture = "\uE8B9", GFiles = "\uE8B7", GCheck = "\uE73E",
        GPause = "\uE769", GPlay = "\uE768", GWifi = "\uE701", GSave = "\uE74E", GSelect = "\uE8B0", GScreen = "\uE7F4",
        GText = "\uE8D2", GInfo = "\uE946", GChevron = "\uE70D", GLock = "\uE72E", GDrag = "\uE759", GEdit = "\uE70F";

    /// <summary>Short relative time ("2m ago"), in the UI language.</summary>
    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 45) return Loc.T("ago.now");
        if (d.TotalMinutes < 60) return Loc.F("ago.min", (int)Math.Max(1, d.TotalMinutes));
        if (d.TotalHours < 24) return Loc.F("ago.hour", (int)d.TotalHours);
        if (d.TotalDays < 7) return Loc.F("ago.day", (int)d.TotalDays);
        return t.ToString("d MMM", Loc.Culture);
    }
}

/// <summary>Line icons on a 24×24 grid (original drawings).</summary>
public static class Icons
{
    public const string Clipboard = "M9 3.5h6v3.2H9z M8.6 5H7a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2h-1.6 M8.8 11.5h6.4 M8.8 15.3h4.4";
    public const string Scan = "M4 8.5V6a2 2 0 0 1 2-2h2.5 M15.5 4H18a2 2 0 0 1 2 2v2.5 M20 15.5V18a2 2 0 0 1-2 2h-2.5 M8.5 20H6a2 2 0 0 1-2-2v-2.5 M8.2 8.2h3v3h-3z M12.8 12.8h3v3h-3z M12.8 8.2h3 M8.2 12.8v3";
    public const string Shelf = "M4 13.2 6.3 6.2A1.8 1.8 0 0 1 8 5h8a1.8 1.8 0 0 1 1.7 1.2l2.3 7 M4 13.2V18a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4.8 M4 13.2h4.3l1.3 2.6h4.8l1.3-2.6H20";
    public const string Drop = "M12 3.6c2.9 3.4 6 6.9 6 10.6a6 6 0 0 1-12 0c0-3.7 3.1-7.2 6-10.6z M9.3 14.6a2.8 2.8 0 0 0 2.4 2.6";
    /// <summary>A microphone.</summary>
    public const string Mic = "M12 3.5a3 3 0 0 1 3 3v5a3 3 0 0 1-6 0v-5a3 3 0 0 1 3-3z M6 11.2a6 6 0 0 0 12 0 M12 17.2v3.3 M9 20.5h6";
    /// <summary>A phone with an arrow into it.</summary>
    public const string Phone = "M9 3.5h7.5a2 2 0 0 1 2 2v13a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2v-2.2 M7 7.7V5.5a2 2 0 0 1 2-2 M12 17.6h1.5 M3.5 12h8.3 M9.2 9.2l2.8 2.8-2.8 2.8";
    /// <summary>A speech bubble with two lines: ready texts.</summary>
    public const string Snippets = "M6 4.5h12a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-6.2L8 20v-3.5H6a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2z M8 8.8h8 M8 12.2h5";
    /// <summary>A memory module.</summary>
    public const string Ram = "M4.5 7h15a1.5 1.5 0 0 1 1.5 1.5V16H3V8.5A1.5 1.5 0 0 1 4.5 7z M7 10.2v2.6 M10.3 10.2v2.6 M13.7 10.2v2.6 M17 10.2v2.6 M6 16v2.5 M10 16v2.5 M14 16v2.5 M18 16v2.5";
    public const string Pipette = "M14.2 6.4l3.4 3.4 M15.9 4.7a2.4 2.4 0 0 1 3.4 3.4l-1.7 1.7-3.4-3.4z M15.1 8.6 7.3 16.4 6 19l2.6-1.3 7.8-7.8";
    public const string Text = "M5 6.5V5h14v1.5 M12 5v14 M9.5 19h5";
    public const string Area = "M4 7V5a1 1 0 0 1 1-1h2 M10 4h4 M17 4h2a1 1 0 0 1 1 1v2 M20 10v4 M20 17v2a1 1 0 0 1-1 1h-2 M14 20h-4 M7 20H5a1 1 0 0 1-1-1v-2 M4 14v-4";
    public const string Qr = "M4.5 4.5h6v6h-6z M13.5 4.5h6v6h-6z M4.5 13.5h6v6h-6z M7 7h1 M16 7h1 M7 16h1 M13.5 13.5h2.5v2.5 M19.5 13.5v1 M16 19.5h3.5v-3";
    /// <summary>Creaps Hub: four rounded tiles.</summary>
    public const string Hub = "M6.5 4.5h2.5a2 2 0 0 1 2 2v2.5a2 2 0 0 1-2 2H6.5a2 2 0 0 1-2-2V6.5a2 2 0 0 1 2-2z M15 4.5h2.5a2 2 0 0 1 2 2v2.5a2 2 0 0 1-2 2H15a2 2 0 0 1-2-2V6.5a2 2 0 0 1 2-2z M6.5 13h2.5a2 2 0 0 1 2 2v2.5a2 2 0 0 1-2 2H6.5a2 2 0 0 1-2-2V15a2 2 0 0 1 2-2z M16.25 13v6.5 M13 16.25h6.5";
    public const string Mail = "M5.5 5.5h13a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2v-9a2 2 0 0 1 2-2z M4 7l8 5.6L20 7";
    /// <summary>A cup with steam, for "Buy me a coffee".</summary>
    public const string Cup = "M5 10h11v4.2a4.8 4.8 0 0 1-4.8 4.8h-1.4A4.8 4.8 0 0 1 5 14.2z M16 11.5h1.3a2.3 2.3 0 0 1 0 4.6H16 M8.5 3.8c-.9 1 .9 1.9 0 3.2 M12 3.8c-.9 1 .9 1.9 0 3.2 M4.5 21h12";
}
