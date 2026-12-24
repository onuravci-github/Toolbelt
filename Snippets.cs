using System.Text.Json;

namespace Toolbelt;

/// <summary>A ready text (address, IBAN, a usual reply): a short name and what gets pasted.</summary>
public sealed class Snippet
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>
/// The user's ready texts, in the user's order, stored in snippets.json next to the settings. They are chosen from a list;
/// nothing listens to the keyboard. Shared by the Windows and the Mac app.
/// </summary>
public sealed class SnippetStore
{
    static string FilePath => Path.Combine(AppPaths.Data, "snippets.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public readonly List<Snippet> Items = new();

    /// <summary>What was being typed when the window was closed; the form opens with it again.</summary>
    public Snippet Draft;

    public SnippetStore()
    {
        if (!File.Exists(FilePath)) return;
        try
        {
            var list = JsonSerializer.Deserialize<List<Snippet>>(File.ReadAllText(FilePath), Json);
            if (list != null) Items.AddRange(list.Where(s => !string.IsNullOrEmpty(s?.Text)));
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            // the next save must not wipe out texts that only can't be read right now
            try { File.Copy(FilePath, FilePath + ".unreadable", true); } catch (Exception x) { App.LogError(x); }
        }
    }

    bool Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Items, Json));
            File.Move(tmp, FilePath, true);
            return true;
        }
        catch (Exception ex) { App.LogError(ex); return false; }
    }

    /// <summary>Adds a text, or changes the one with this id. Without a name the start of the text is the name.</summary>
    public bool Put(string id, string title, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        title = (title ?? "").Trim();
        if (title.Length == 0) title = FirstLine(text, 40);
        var s = Items.FirstOrDefault(i => i.Id == id);
        if (s == null) Items.Add(s = new Snippet());
        s.Title = title;
        s.Text = text;
        return Save();
    }

    public void Remove(string id) { if (Items.RemoveAll(i => i.Id == id) > 0) Save(); }

    public void Move(Snippet s, int by)
    {
        int from = Items.IndexOf(s), to = Math.Clamp(from + by, 0, Items.Count - 1);
        if (from < 0 || from == to) return;
        Items.RemoveAt(from);
        Items.Insert(to, s);
        Save();
    }

    /// <summary>Names that contain the words come first, then texts that do.</summary>
    public List<Snippet> Find(string query)
    {
        var q = Fold(query ?? "").Trim();
        if (q.Length == 0) return Items.ToList();
        return Items.Where(i => Fold(i.Title).Contains(q)).Concat(Items.Where(i => !Fold(i.Title).Contains(q) && Fold(i.Text).Contains(q))).ToList();
    }

    /// <summary>Lower case without accents, so "is" finds "İş" and "odeme" finds "Ödeme".</summary>
    internal static string Fold(string s)
    {
        var o = new System.Text.StringBuilder(s.Length);
        foreach (var c in s.Normalize(System.Text.NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                o.Append(c is 'ı' or 'I' ? 'i' : char.ToLowerInvariant(c));
        return o.ToString();
    }

    public static string FirstLine(string text, int max)
    {
        var t = text.Trim();
        int nl = t.IndexOfAny(new[] { '\r', '\n' });
        if (nl >= 0) t = t[..nl].TrimEnd();
        return t.Length > max ? t[..max].TrimEnd() + "…" : t;
    }

    /// <summary>The text on one line, for the list.</summary>
    public static string OneLine(string text)
    {
        var t = string.Join("  ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return t.Length > 200 ? t[..200] : t;
    }
}
