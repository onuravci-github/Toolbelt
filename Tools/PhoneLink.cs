using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Toolbelt;

/// <summary>
/// scrcpy (Apache-2.0, github.com/Genymobile/scrcpy) shows an Android phone's screen and passes touches on; it comes with adb.
/// It is downloaded from its own release page when the user wants the screen for the first time, and checked against its checksum.
/// </summary>
public static class PhoneTools
{
    const string Name = "scrcpy-win64-v5.2", Sha256 = "f5f70ed1f7fa09577f1b6d79743623bfd52f325c5e4d3c37eec6771d8234e0fa";
    const string Source = "https://github.com/Genymobile/scrcpy/releases/download/v5.2/" + Name + ".zip";
    public const long Bytes = 11573683;

    static string Root => Path.Combine(AppPaths.Cache, "phone");
    public static string Dir => Path.Combine(Root, Name);
    public static string Adb => Path.Combine(Dir, "adb.exe");
    public static string Scrcpy => Path.Combine(Dir, "scrcpy.exe");
    /// <summary>The folder gets its name only when everything is in it.</summary>
    public static bool Ready => File.Exists(Adb) && File.Exists(Scrcpy);

    public static async Task Download(Action<double> progress, CancellationToken stop)
    {
        Directory.CreateDirectory(Root);
        string id = Guid.NewGuid().ToString("N"), zip = Path.Combine(Root, id + ".part"), tmp = Path.Combine(Root, id);
        try
        {
            using (var web = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                web.DefaultRequestHeaders.UserAgent.ParseAdd("Toolbelt");
                idle.CancelAfter(30000);
                using var r = await web.GetAsync(Source, HttpCompletionOption.ResponseHeadersRead, idle.Token);
                r.EnsureSuccessStatusCode();
                await using var from = await r.Content.ReadAsStreamAsync(idle.Token);
                await using var to = new FileStream(zip, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, true);
                var buf = new byte[1 << 16];
                long have = 0, told = 0;
                while (true)
                {
                    idle.CancelAfter(30000);
                    int n = await from.ReadAsync(buf, idle.Token);
                    if (n == 0) break;
                    if ((have += n) > Bytes) break;
                    await to.WriteAsync(buf.AsMemory(0, n), stop);
                    if (Environment.TickCount64 - told > 150) { told = Environment.TickCount64; progress(have / (double)Bytes); }
                }
            }
            await using (var f = File.OpenRead(zip))
                if (Convert.ToHexString(await SHA256.HashDataAsync(f, stop)).ToLowerInvariant() != Sha256) throw new IOException("The downloaded file is damaged.");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, tmp), stop);
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
            Directory.Move(Path.Combine(tmp, Name), Dir);
        }
        finally
        {
            try { File.Delete(zip); } catch { }
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
    }
}

/// <summary>
/// The connection to an Android phone whose "Wireless debugging" is on (or that is plugged in with USB debugging): pairs with a QR
/// code, finds the phone on the home network, shows its screen with scrcpy and copies files. Nothing is installed on the phone.
/// It uses an adb server of its own port, so Android Studio's or Unity's adb is left alone, and stops it at the end.
/// Call it from the UI thread; <see cref="Changed"/> comes on that thread too.
/// </summary>
public sealed class PhoneLink : IDisposable
{
    public enum Step { Off, Downloading, Waiting, Pairing, Allow, Showing, Failed }

    public sealed record Service(string Name, bool Pairing, string Address);
    public sealed record PhoneFile(string Path, long Size, DateTime Time) { public string Name => Path[(Path.LastIndexOf('/') + 1)..]; }

    const int Port = 47621;
    /// <summary>Where files sent to the phone go: its own Downloads folder.</summary>
    const string Inbox = "/sdcard/Download/";

    readonly SynchronizationContext _ui = SynchronizationContext.Current ?? new SynchronizationContext();
    readonly CancellationTokenSource _stop = new();
    readonly string _name = "toolbelt-" + Secret(6), _password = Secret(10);
    readonly SemaphoreSlim _sending = new(1);
    readonly Dictionary<string, long> _tried = new();
    Process _screen;
    string _serial;
    bool _started;

    public Step Now { get; private set; }
    public double Progress { get; private set; }
    /// <summary>The phone's model, e.g. "Pixel 9".</summary>
    public string Model { get; private set; } = "";
    /// <summary>Width / height of the phone's screen.</summary>
    public double Ratio { get; private set; } = 9 / 20.0;
    public bool Connected => _serial != null && Now == Step.Showing;
    public event Action Changed;

    /// <summary>What the phone's "Pair device with QR code" reads. Both parts are new every time.</summary>
    public string PairCode => $"WIFI:T:ADB;S:{_name};P:{_password};;";

    static string Secret(int n) => RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyz23456789", n);

    void Go(Step s) => _ui.Post(_ => { if (_stop.IsCancellationRequested) return; Now = s; Changed?.Invoke(); }, null);

    /// <summary>Starts looking for a phone. <paramref name="place"/> gives the size and place of the screen's window (physical pixels) for its width/height ratio.</summary>
    public void Start(Func<double, (int X, int Y, int W, int H)> place)
    {
        if (_started) return;
        _started = true;
        _ = Task.Run(async () =>
        {
            try { await Run(place); }
            catch (Exception) when (_stop.IsCancellationRequested) { }
            catch (Exception ex) { App.LogError(ex); _started = false; Go(Step.Failed); }
        });
    }

    async Task Run(Func<double, (int X, int Y, int W, int H)> place)
    {
        if (!PhoneTools.Ready)
        {
            Go(Step.Downloading);
            await PhoneTools.Download(p => { Progress = p; Go(Step.Downloading); }, _stop.Token);
        }
        await Adb(20, "start-server");
        Go(Step.Waiting);
        while (true)
        {
            _stop.Token.ThrowIfCancellationRequested();
            var devices = Devices((await Adb(8, "devices")).Out);
            var ready = devices.FirstOrDefault(d => d.State == "device").Serial;
            if (ready != null) { await Show(ready, place); return; }
            if (devices.Any(d => d.State == "unauthorized")) { if (Now != Step.Allow) Go(Step.Allow); }
            else if (Now is Step.Allow) Go(Step.Waiting);
            foreach (var s in Services((await Adb(8, "mdns", "services")).Out))
            {
                if (s.Pairing)
                {
                    if (s.Name != _name || !Again(s.Address, 15000)) continue;
                    Go(Step.Pairing);
                    var r = await Adb(20, "pair", s.Address, _password);
                    if (!r.Out.Contains("Successfully paired")) { App.LogError(new IOException("adb pair: " + r.Out.Trim())); Go(Step.Waiting); }
                }
                // a phone that was never paired with this computer simply refuses
                else if (Again(s.Address, 6000)) await Adb(8, "connect", s.Address);
            }
            await Task.Delay(700, _stop.Token);
        }
    }

    bool Again(string address, int ms)
    {
        if (_tried.TryGetValue(address, out long at) && Environment.TickCount64 - at < ms) return false;
        _tried[address] = Environment.TickCount64;
        return true;
    }

    async Task Show(string serial, Func<double, (int X, int Y, int W, int H)> place)
    {
        _serial = serial;
        Model = (await Shell("getprop ro.product.model")).Trim();
        Ratio = ScreenRatio(await Shell("wm size")) ?? Ratio;
        var (x, y, w, h) = place(Ratio);
        var psi = Info(PhoneTools.Scrcpy, "-s", serial, "--window-title=Toolbelt", "--window-borderless", "--always-on-top", "--no-audio",
            $"--window-x={x}", $"--window-y={y}", $"--window-width={w}", $"--window-height={h}");
        var said = new StringBuilder();
        var p = new Process { StartInfo = psi };
        void Hear(string l) { if (l != null) lock (said) if (said.Length < 8000) said.AppendLine(l); }
        p.OutputDataReceived += (_, e) => Hear(e.Data);
        p.ErrorDataReceived += (_, e) => Hear(e.Data);
        p.Start();
        _screen = p;
        if (_stop.IsCancellationRequested) { Kill(p); return; } // the window was closed at this very moment
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        Go(Step.Showing);
        await p.WaitForExitAsync(_stop.Token);
        int code = p.ExitCode;
        _screen = null;
        _serial = null;
        _started = false;
        p.Dispose();
        // 0 = its window was closed, 2 = the phone went away
        if (code is not (0 or 2)) { string t; lock (said) t = said.ToString(); App.LogError(new IOException("scrcpy: " + t.Trim())); }
        Go(code is 0 or 2 ? Step.Off : Step.Failed);
    }

    /// <summary>The window of the phone's screen, once there is one.</summary>
    public IntPtr Window
    {
        get { try { var p = _screen; if (p == null) return IntPtr.Zero; p.Refresh(); return p.MainWindowHandle; } catch (InvalidOperationException) { return IntPtr.Zero; } }
    }

    /// <summary>4 = back, 3 = home, 187 = recent apps.</summary>
    public async void Key(int code) { try { if (Connected) await Shell("input keyevent " + code); } catch (Exception ex) { Quiet(ex); } }

    // ---------- files ----------

    /// <summary>Puts a file into the phone's Downloads. Nothing there is overwritten.</summary>
    public async Task<bool> Send(string path)
    {
        try
        {
            await _sending.WaitAsync(_stop.Token);
            try
            {
                if (!Connected) return false;
                var there = (await Shell("ls -1a " + Quote(Inbox))).Split('\n').Select(l => l.Trim('\r')).ToHashSet(StringComparer.OrdinalIgnoreCase);
                string name = Path.GetFileName(path), stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
                for (int i = 2; there.Contains(name); i++) name = $"{stem} ({i}){ext}";
                return (await Adb(0, "-s", _serial, "push", path, Inbox + name)).Code == 0;
            }
            finally { _sending.Release(); }
        }
        catch (Exception ex) { Quiet(ex); return false; }
    }

    /// <summary>The newest photos, videos and downloads on the phone.</summary>
    public async Task<List<PhoneFile>> Newest(int count)
    {
        try
        {
            if (!Connected) return new();
            var o = await Shell("find /sdcard/DCIM /sdcard/Pictures /sdcard/Movies /sdcard/Download -type f -mtime -30 ! -path '*/.*' -exec stat -c '%Y|%s|%n' {} + 2>/dev/null");
            return ParseFiles(o).OrderByDescending(f => f.Time).Take(count).ToList();
        }
        catch (Exception ex) { Quiet(ex); return new(); }
    }

    /// <summary>Copies a file from the phone into the folder; <paramref name="told"/> comes on a worker thread.</summary>
    public async Task Fetch(PhoneFile f, string folder, Action<PhoneServer.Incoming> told)
    {
        var inc = new PhoneServer.Incoming { Name = PhoneServer.CleanName(f.Name), Size = f.Size };
        var part = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".part");
        told(inc);
        try
        {
            Directory.CreateDirectory(folder);
            var copy = Adb(0, "-s", _serial, "pull", f.Path, part);
            while (await Task.WhenAny(copy, Task.Delay(200)) != copy)
            {
                var now = new FileInfo(part);
                if (now.Exists) { inc.Done = now.Length; told(inc); }
            }
            if ((await copy).Code != 0) throw new IOException("adb pull: " + copy.Result.Out.Trim());
            inc.Path = PhoneServer.Keep(part, folder, inc.Name);
            inc.Name = Path.GetFileName(inc.Path);
        }
        catch (Exception ex)
        {
            Quiet(ex);
            inc.Failed = true;
            try { File.Delete(part); } catch { }
        }
        told(inc);
    }

    // ---------- adb ----------

    static ProcessStartInfo Info(string exe, params string[] args)
    {
        var i = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = PhoneTools.Dir,
        };
        foreach (var a in args) i.ArgumentList.Add(a);
        i.Environment["ANDROID_ADB_SERVER_PORT"] = Port.ToString(CultureInfo.InvariantCulture);
        i.Environment["ADB"] = PhoneTools.Adb;
        return i;
    }

    /// <summary>Runs adb and returns what it said. 0 seconds = as long as it takes.</summary>
    async Task<(int Code, string Out)> Adb(int seconds, params string[] args)
    {
        using var p = new Process { StartInfo = Info(PhoneTools.Adb, args) };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        if (seconds > 0) stop.CancelAfter(seconds * 1000);
        var said = new StringBuilder();
        // line by line: the server that adb starts keeps the pipes open, so waiting for their end would never finish
        void Hear(string l) { if (l != null) lock (said) said.Append(l).Append('\n'); }
        var ended = new TaskCompletionSource();
        p.OutputDataReceived += (_, e) => { if (e.Data == null) ended.TrySetResult(); else Hear(e.Data); };
        p.ErrorDataReceived += (_, e) => Hear(e.Data);
        p.EnableRaisingEvents = true;
        var exit = new TaskCompletionSource();
        p.Exited += (_, _) => exit.TrySetResult();
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try { await exit.Task.WaitAsync(stop.Token); }
        catch (OperationCanceledException)
        {
            Kill(p);
            _stop.Token.ThrowIfCancellationRequested();
            return (-1, "timeout");
        }
        await Task.WhenAny(ended.Task, Task.Delay(args[0] == "start-server" ? 50 : 1000)); // the last lines
        lock (said) return (p.ExitCode, said.ToString());
    }

    async Task<string> Shell(string command) => (await Adb(15, "-s", _serial, "shell", command)).Out;

    static void Kill(Process p) { try { p.Kill(); } catch { } }
    void Quiet(Exception ex) { if (!_stop.IsCancellationRequested) App.LogError(ex); }

    // ---------- reading what adb says ----------

    internal static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    /// <summary>"192.168.1.7:41234  device" lines; emulators on this computer are left out.</summary>
    internal static List<(string Serial, string State)> Devices(string o) => o.Split('\n').Select(l => l.TrimEnd('\r').Split('\t'))
        .Where(p => p.Length == 2 && !p[0].StartsWith("emulator-")).Select(p => (p[0], p[1].Trim())).ToList();

    internal static List<Service> Services(string o) => Regex.Matches(o, @"^(.+?)\s+_adb-tls-(pairing|connect)\._tcp\.?\s+(\S+:\d+)\s*$", RegexOptions.Multiline)
        .Select(m => new Service(m.Groups[1].Value, m.Groups[2].Value == "pairing", m.Groups[3].Value)).ToList();

    /// <summary>"Physical size: 1080x2400", maybe followed by "Override size: …", which counts then.</summary>
    internal static double? ScreenRatio(string o)
    {
        var m = Regex.Matches(o, @"size:\s*(\d+)x(\d+)").LastOrDefault();
        return m != null && double.Parse(m.Groups[2].Value) is > 0 and var h && double.Parse(m.Groups[1].Value) is > 0 and var w ? w / h : null;
    }

    internal static IEnumerable<PhoneFile> ParseFiles(string o)
    {
        foreach (var l in o.Split('\n'))
            if (l.TrimEnd('\r').Split('|', 3) is [var time, var size, var path] && long.TryParse(time, out long t) && long.TryParse(size, out long n) && path.StartsWith('/'))
                yield return new PhoneFile(path, n, DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime);
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        var p = _screen;
        if (p != null) Kill(p);
        if (!PhoneTools.Ready) return;
        // our own adb server goes too
        try { using var _ = Process.Start(Info(PhoneTools.Adb, "kill-server")); } catch (Exception ex) { App.LogError(ex); }
    }
}
