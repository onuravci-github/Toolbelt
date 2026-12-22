using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Creaps.Updates;

namespace Toolbelt;

/// <summary>
/// Updates from the same GitHub releases as the Windows app. A release that has no Mac file yet is simply not offered.
/// The new version is checked with SHA-256, swapped in after Toolbelt has closed, and opened again.
/// </summary>
public static class MacUpdate
{
    const string Repo = "onuravci-github/Toolbelt";
    static string Arch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
    /// <summary>"/Applications/Toolbelt.app", or null when not running from an app package.</summary>
    public static string Bundle { get { var b = AppContext.BaseDirectory; int i = b.IndexOf(".app/", StringComparison.Ordinal); return MacNative.Mac && i > 0 ? b[..(i + 4)] : null; } }
    public static bool CanUpdate => LoginItem.Installed && Bundle != null;
    static bool _busy;

    public static async Task Check(Settings s, bool manual, Action<string> report = null)
    {
        if (_busy || !CanUpdate || !manual && !UpdateCheck.ShouldCheckAutomatically(s.LastUpdateCheckUtc, s.CheckForUpdatesAutomatically)) return;
        _busy = true;
        try
        {
            report?.Invoke(Loc.T("update.checking"));
            using var http = Http(30);
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            s.LastUpdateCheckUtc = DateTime.UtcNow; s.Save();
            var r = Offer(doc.RootElement, AppPaths.Version, Arch);
            if (r == null) { report?.Invoke(Loc.T("update.uptodate")); return; }
            report?.Invoke(Loc.F("update.ready", AppPaths.Name, r.Version));
            if (manual || r.Version != s.SkippedVersion) UpdateNotice.Show(r, s);
        }
        catch (Exception e)
        {
            // being offline is normal for the check that runs by itself
            if (manual || e is not (HttpRequestException or OperationCanceledException)) App.LogError(e);
            report?.Invoke(Loc.T("update.failed"));
        }
        finally { _busy = false; }
    }

    public sealed record Release(string Version, string File, string ZipUrl, string ShaUrl, string Notes);

    /// <summary>A newer release with a Mac file and its checksum, both from our own repository; otherwise null.</summary>
    internal static Release Offer(JsonElement json, string current, string arch)
    {
        var v = json.GetProperty("tag_name").GetString().TrimStart('v');
        var name = $"Toolbelt-{v}-Mac-{arch}.zip";
        string Url(string n) => json.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == n).Select(a => a.GetProperty("browser_download_url").GetString()).FirstOrDefault();
        string zip = Url(name), sha = Url(name + ".sha256");
        if (zip == null || sha == null || !UpdateCheck.BelongsToRepo(zip, Repo) || !UpdateCheck.BelongsToRepo(sha, Repo) || UpdateCheck.CompareVersions(v, current) <= 0) return null;
        return new Release(v, name, zip, sha, Notes(json.TryGetProperty("body", out var b) ? b.GetString() : ""));
    }

    static string Notes(string body)
    {
        body = (body ?? "").Replace("\r\n", "\n"); int i = body.IndexOf("## Türkçe", StringComparison.Ordinal);
        return i < 0 ? body.Trim() : Loc.IsTr ? body[(i + 9)..].Trim() : body[..i].Trim();
    }

    static HttpClient Http(int seconds)
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(seconds) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Creaps-Toolbelt/" + AppPaths.Version);
        return h;
    }

    /// <summary>A standard user can't replace an app an administrator installed.</summary>
    public static bool CanReplace => Bundle is { } b && MacNative.CanWrite(b) && MacNative.CanWrite(Path.GetDirectoryName(b));
    public const string Page = "https://github.com/" + Repo + "/releases/latest";
    /// <summary>What the update helper had to say.</summary>
    static string Log => Path.Combine(Settings.Dir, "update.log");

    // $1 Toolbelt's process, $2 the installed app, $3 the new app, $4 the download folder, $5 the log. Paths are arguments, never part of this text.
    // The copy is made next to the old version first, so the change itself is two renames; if anything fails, the old version stays or comes back.
    const string Swap = """
        (: >"$5") 2>/dev/null && exec >"$5" 2>&1
        n=0
        while kill -0 "$1" 2>/dev/null; do
          n=$((n+1)); if [ $n -gt 300 ]; then echo "Toolbelt did not close"; rm -rf "$4"; exit 1; fi
          sleep 0.2
        done
        rm -rf "$2.new" "$2.old"
        if [ -e "$2.new" ] || [ -e "$2.old" ]; then echo "files of an earlier update are in the way"
        elif /usr/bin/ditto "$3" "$2.new" && mv "$2" "$2.old"; then
          if mv "$2.new" "$2"; then rm -rf "$2.old"; else mv "$2.old" "$2"; fi
        fi
        rm -rf "$2.new" "$4"
        /usr/bin/open "$2" || { sleep 2; /usr/bin/open "$2"; }
        """;

    /// <summary>Downloads, checks and unpacks the new version, then hands over to the helper and quits.</summary>
    public static async Task Install(Release r, Settings s)
    {
        var dir = Directory.CreateTempSubdirectory("toolbelt-update-").FullName;
        try
        {
            var fresh = await Task.Run(() => Download(r, dir));
            s.Updating = r.Version; s.Save();
            MacNative.SpawnDetached("/bin/sh", "-c", Swap.Replace("\r", ""), "toolbelt-update", Environment.ProcessId.ToString(), Bundle, fresh, dir, Log);
        }
        catch { s.Updating = ""; s.Save(); try { Directory.Delete(dir, true); } catch { } throw; }
        App.Quit();
    }

    static async Task<string> Download(Release r, string dir)
    {
        using var http = Http(30);
        var zip = Path.Combine(dir, r.File);
        // HttpClient's own limit ends when the headers arrive. This one starts again with every piece: slow is fine, silent is not
        var quiet = TimeSpan.FromSeconds(60);
        using var stalled = new CancellationTokenSource(quiet);
        await using (var from = await http.GetStreamAsync(r.ZipUrl, stalled.Token))
        await using (var to = File.Create(zip))
        {
            var buffer = new byte[1 << 16]; int n;
            while ((n = await from.ReadAsync(buffer, stalled.Token)) > 0) { await to.WriteAsync(buffer.AsMemory(0, n)); stalled.CancelAfter(quiet); }
        }
        var want = UpdateCheck.ExpectedHash(await http.GetStringAsync(r.ShaUrl), r.File);
        if (want == null || !string.Equals(want, UpdateCheck.HexSha256(zip), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("SHA-256 mismatch");
        var unzip = new ProcessStartInfo("/usr/bin/ditto") { UseShellExecute = false };
        foreach (var a in new[] { "-x", "-k", zip, dir }) unzip.ArgumentList.Add(a);
        using (var p = Process.Start(unzip)) { await p.WaitForExitAsync(); if (p.ExitCode != 0) throw new InvalidDataException("Bad update package"); }
        var fresh = Path.Combine(dir, "Toolbelt.app");
        if (!File.Exists(Path.Combine(fresh, "Contents/MacOS/Toolbelt"))) throw new InvalidDataException("Bad update package");
        return fresh;
    }

    /// <summary>Did the last update arrive? If not, it is said once and not offered by itself again: it would only fail the same way.</summary>
    public static void AtStart(Settings s)
    {
        if (string.IsNullOrEmpty(s.Updating)) return;
        bool failed = UpdateCheck.CompareVersions(AppPaths.Version, s.Updating) < 0;
        var r = new Release(s.Updating, "", "", "", "");
        if (failed)
        {
            s.SkippedVersion = s.Updating;
            string why = ""; try { why = File.ReadAllText(Log).Trim(); } catch { }
            App.LogError(new Exception($"Update to {s.Updating} failed. {why}"));
        }
        s.Updating = ""; s.Save();
        if (failed) UpdateNotice.Show(r, s, failed: true);
    }
}

/// <summary>"Toolbelt 0.0.6 is ready": what's new, Update / Later / Skip this version. Never takes focus.</summary>
public sealed class UpdateNotice : CornerCard
{
    public static void Show(MacUpdate.Release r, Settings s, bool failed = false) => new UpdateNotice(r, s, failed).Appear();

    UpdateNotice(MacUpdate.Release r, Settings s, bool failed) : base(new Panel(), 370)
    {
        var tile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = Ui.B("AccentSoft"), Child = Ui.Glyph(Ui.GDownload, 19, Ui.B("Lavender")) };
        var titles = new StackPanel { Children = { Ui.Text(Loc.T("update.eyebrow"), 12, Ui.B("Lavender"), FontWeight.Bold), Ui.Text(failed ? $"{AppPaths.Name} {r.Version}" : Loc.F("update.ready", AppPaths.Name, r.Version), 15, weight: FontWeight.SemiBold) } };
        var sp = new StackPanel { Children = { Ui.Row(10, tile, titles) } };
        if (r.Notes.Length > 0)
        {
            var head = Ui.Text(Loc.T("update.whatsnew"), 12, Ui.B("TextDim"), FontWeight.SemiBold);
            head.Margin = new Thickness(0, 8, 0, 0);
            var notes = Ui.Scroll(Ui.Wrapped(r.Notes, 13, Ui.B("TextDim")));
            notes.MaxHeight = 120; notes.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(head);
            sp.Children.Add(notes);
        }
        bool can = !failed && (MacUpdate.CanReplace || !MacNative.Mac);
        var status = Ui.Wrapped(Loc.T(failed ? "mac.update.failed" : can ? "mac.update.text" : "mac.update.norights"), 12, Ui.B(failed ? "Danger" : "TextFaint"));
        status.Margin = new Thickness(0, 8, 0, 10);
        sp.Children.Add(status);
        var page = Ui.Button(Loc.T("mac.update.page"), () => { Files.OpenUrl(MacUpdate.Page); Close(); }, Ui.GOpen, accent: !can);
        StackPanel buttons = null;
        var update = Ui.Button(Loc.T("update.update"), async () =>
        {
            buttons.IsVisible = false;
            status.Text = Loc.T("mac.update.working");
            try { await MacUpdate.Install(r, s); }
            catch (Exception e)
            {
                App.LogError(e);
                status.Text = Loc.T("mac.update.failed"); status.Foreground = Ui.B("Danger");
                buttons.Children[^1] = page; buttons.IsVisible = true;
            }
        }, accent: true);
        // the main button at the right, as in every Mac dialog
        buttons = Ui.Row(8, Ui.Button(Loc.T(failed ? "common.close" : "update.later"), Close), can ? update : page);
        if (!failed) buttons.Children.Insert(0, Ui.Button(Loc.T("update.skip"), () => { s.SkippedVersion = r.Version; s.Save(); Close(); }));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        sp.Children.Add(buttons);
        ((Border)Content).Child = sp;
    }
}
