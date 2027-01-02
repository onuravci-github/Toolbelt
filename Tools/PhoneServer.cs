using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Toolbelt;

/// <summary>
/// A tiny web page for the phone, only on the home network and only while the Phone tool is open. The phone scans a QR code and
/// uses its own browser: it sends files and text to this computer and downloads what was put out for it. The address holds a
/// secret that is new every time; without it the server answers nothing. Nothing goes over the internet.
/// Shared by the Windows and the Mac app.
/// </summary>
public sealed class PhoneServer : IDisposable
{
    public sealed record Offer(string Id, string Path, string Name, long Size);

    /// <summary>A file coming from the phone. <see cref="Path"/> is set when it is complete.</summary>
    public sealed class Incoming
    {
        public string Name, Path;
        public long Size, Done;
        public bool Failed;
    }

    const int PreferredPort = 47620, MaxText = 1 << 20, MaxHead = 16 * 1024;

    readonly string _folder;
    readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant();
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _room = new(24);
    readonly List<Offer> _offers = new();
    static readonly object _names = new();
    TcpListener _listener;
    string _text = "";

    public int Port { get; private set; }

    // raised on worker threads
    /// <summary>The page was opened on a phone.</summary>
    public event Action Opened;
    /// <summary>A file began, moved on, was finished or failed.</summary>
    public event Action<Incoming> FileChanged;
    public event Action<string> TextReceived;
    /// <summary>The phone finished downloading one of the files.</summary>
    public event Action<Offer> Taken;

    public PhoneServer(string folder) => _folder = folder;

    public void Start(IPAddress on = null)
    {
        on ??= IPAddress.Any;
        try { (_listener = new TcpListener(on, PreferredPort) { ExclusiveAddressUse = true }).Start(); }
        catch (SocketException) { (_listener = new TcpListener(on, 0)).Start(); } // the usual port is taken: any free one
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Accept();
    }

    /// <summary>Tests: only this computer itself is listened to, so no firewall question comes up.</summary>
    internal static IPAddress TestAddress { get; set; }

    public string Url(IPAddress address) => $"http://{address}:{Port}/{_token}/" + (Remote == null ? "" : "#" + RemoteCode);

    /// <summary>Windows: takes over the socket of the page from which the phone uses this computer (null = there is no such page).</summary>
    internal Func<System.Net.WebSockets.WebSocket, Task> Remote { get; init; }
    /// <summary>Its secret, for the address in the QR code only; a browser never sends what is behind the #.</summary>
    internal string RemoteCode { get; init; }

    /// <summary>This computer's addresses on the home network, the likeliest first (Wi-Fi or cable with a router; no VPN or virtual cards).</summary>
    public static List<IPAddress> Addresses()
    {
        var o = new List<(int Rank, IPAddress Ip)>();
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp) continue;
                var p = n.GetIPProperties();
                bool router = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                var name = (n.Name + " " + n.Description).ToLowerInvariant();
                bool made = new[] { "virtual", "vmware", "hyper-v", "vethernet", "vpn", "tap-", "wireguard", "tailscale", "zerotier", "bluetooth", "docker", "utun", "bridge" }.Any(name.Contains);
                foreach (var a in p.UnicastAddresses.Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a)))
                    o.Add(((router ? 0 : 4) + (made ? 2 : 0) + (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1), a));
            }
        }
        catch (Exception ex) { App.LogError(ex); }
        return o.OrderBy(a => a.Rank).Select(a => a.Ip).Distinct().ToList();
    }

    static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31;
    }

    // ---------- what the phone can take ----------

    public List<Offer> Offers { get { lock (_offers) return _offers.ToList(); } }

    /// <summary>Puts files out for the phone; folders and files already there are left out. Returns how many were added.</summary>
    public int Add(IEnumerable<string> paths)
    {
        int n = 0;
        foreach (var p in paths)
        {
            try
            {
                var f = new FileInfo(p);
                if (!f.Exists) continue;
                lock (_offers)
                {
                    if (_offers.Any(o => string.Equals(o.Path, f.FullName, StringComparison.OrdinalIgnoreCase))) continue;
                    _offers.Add(new Offer(Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(), f.FullName, f.Name, f.Length));
                }
                n++;
            }
            catch (Exception ex) { App.LogError(ex); }
        }
        return n;
    }

    public void Remove(Offer o) { lock (_offers) _offers.RemoveAll(x => x.Id == o.Id); }

    /// <summary>Text shown on the phone's page, ready to copy ("" = none).</summary>
    public string Text { get => _text; set => _text = value ?? ""; }

    // ---------- the server ----------

    async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false); }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (SocketException) { await Task.Delay(100).ConfigureAwait(false); continue; }
            _ = Task.Run(() => Serve(c));
        }
    }

    sealed class Request
    {
        public string Method, Path;
        public readonly Dictionary<string, string> Query = new(), Headers = new(StringComparer.OrdinalIgnoreCase);
        public long Length;
        public byte[] Rest; // body bytes that came with the head
    }

    async Task Serve(TcpClient c)
    {
        using var _ = c;
        if (!await _room.WaitAsync(0)) return;
        try
        {
            c.NoDelay = true;
            using var s = c.GetStream();
            Request r;
            using (var head = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                head.CancelAfter(10000);
                r = await ReadHead(s, head.Token);
            }
            if (r == null) return;
            var parts = r.Path.Split('/', 3); // "", token, rest
            if (parts.Length < 2 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(parts[1]), Encoding.UTF8.GetBytes(_token))) { await Reply(s, 404, "text/plain", "Not found"); return; }
            if (parts.Length == 2) { await Reply(s, 301, "text/plain", "", $"Location: /{_token}/\r\n"); return; }
            var route = parts[2];
            if (r.Method == "GET" && route == "") { Opened?.Invoke(); await Reply(s, 200, "text/html; charset=utf-8", Page("phone").Replace("<!--remote-->", Remote == null ? "" : Fill("<h2>{{remote.page.head}}</h2>\n<a class=\"big\" id=\"remote\" href=\"pc\">{{remote.page.open}}</a>"))); }
            else if (r.Method == "GET" && route == "pc" && Remote != null) { Opened?.Invoke(); await Reply(s, 200, "text/html; charset=utf-8", Page("remote"), csp: $"default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src blob:; connect-src ws://{c.Client.LocalEndPoint}"); }
            else if (r.Method == "GET" && route == "pc/line" && Remote != null) await Line(s, r);
            else if (r.Method == "GET" && route == "list") await Reply(s, 200, "application/json", JsonSerializer.Serialize(new { files = Offers.Select(o => new { id = o.Id, name = o.Name, size = o.Size }), text = _text }));
            else if (r.Method == "GET" && route.StartsWith("f/")) await Send(s, route[2..].Split('/')[0]);
            else if (r.Method == "POST" && route == "up") await Receive(s, r);
            else if (r.Method == "POST" && route == "text") await ReceiveText(s, r);
            else await Reply(s, 404, "text/plain", "Not found");
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { } // the phone went away, or the tool was closed
        catch (Exception ex) { App.LogError(ex); }
        finally { _room.Release(); }
    }

    static async Task<Request> ReadHead(NetworkStream s, CancellationToken stop)
    {
        var buf = new byte[MaxHead];
        int n = 0, end;
        while ((end = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (n == buf.Length) return null;
            int got = await s.ReadAsync(buf.AsMemory(n), stop);
            if (got == 0) return null;
            n += got;
        }
        var lines = Encoding.Latin1.GetString(buf, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3) return null;
        var r = new Request { Method = first[0], Rest = buf[(end + 4)..n] };
        foreach (var l in lines.Skip(1)) if (l.IndexOf(':') is var i and > 0) r.Headers[l[..i].Trim()] = l[(i + 1)..].Trim();
        var target = first[1];
        int q = target.IndexOf('?');
        r.Path = Uri.UnescapeDataString(q < 0 ? target : target[..q]);
        if (q >= 0) foreach (var p in target[(q + 1)..].Split('&')) if (p.Split('=', 2) is [var k, var v]) r.Query[k] = Uri.UnescapeDataString(v);
        r.Length = r.Headers.TryGetValue("Content-Length", out var len) && long.TryParse(len, out long x) && x >= 0 ? x : -1;
        return r;
    }

    static readonly Dictionary<int, string> Reasons = new() { [200] = "OK", [301] = "Moved Permanently", [400] = "Bad Request", [404] = "Not Found", [411] = "Length Required", [413] = "Content Too Large", [500] = "Internal Server Error", [507] = "Insufficient Storage" };

    static string Head(int code, string type, long length, string more, string csp = null) => $"HTTP/1.1 {code} {Reasons[code]}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\nConnection: close\r\nCache-Control: no-store\r\n"
        + "Referrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: " + (csp ?? "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'") + "\r\n" + more + "\r\n";

    async Task Reply(NetworkStream s, int code, string type, string body, string more = "", string csp = null)
    {
        var b = Encoding.UTF8.GetBytes(body);
        await s.WriteAsync(Encoding.ASCII.GetBytes(Head(code, type, b.Length, more, csp)), _stop.Token);
        await s.WriteAsync(b, _stop.Token);
    }

    /// <summary>The page's own line to this computer (a WebSocket, RFC 6455).</summary>
    async Task Line(NetworkStream s, Request r)
    {
        var key = r.Headers.GetValueOrDefault("Sec-WebSocket-Key");
        if (string.IsNullOrEmpty(key) || !string.Equals(r.Headers.GetValueOrDefault("Upgrade"), "websocket", StringComparison.OrdinalIgnoreCase)) { await Reply(s, 400, "text/plain", ""); return; }
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), _stop.Token);
        await Remote(System.Net.WebSockets.WebSocket.CreateFromStream(s, new System.Net.WebSockets.WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.Zero }));
    }

    async Task Send(NetworkStream s, string id)
    {
        var o = Offers.FirstOrDefault(x => x.Id == id);
        if (o == null || !File.Exists(o.Path)) { await Reply(s, 404, "text/plain", "Not found"); return; }
        await using var f = new FileStream(o.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, true);
        await s.WriteAsync(Encoding.ASCII.GetBytes(Head(200, "application/octet-stream", f.Length, $"Content-Disposition: attachment; filename*=UTF-8''{Uri.EscapeDataString(o.Name)}\r\n")), _stop.Token);
        long left = f.Length;
        var buf = new byte[1 << 16];
        while (left > 0)
        {
            int n = await f.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, left)), _stop.Token);
            if (n == 0) return; // it got shorter meanwhile: the phone sees a broken download, not a wrong file
            await s.WriteAsync(buf.AsMemory(0, n), _stop.Token);
            left -= n;
        }
        Taken?.Invoke(o);
    }

    /// <summary>Reads the body and waits at most half a minute for each next piece.</summary>
    async Task Body(NetworkStream s, Request r, Func<ReadOnlyMemory<byte>, Task> write)
    {
        long left = r.Length;
        int first = (int)Math.Min(left, r.Rest.Length);
        if (first > 0) { await write(r.Rest.AsMemory(0, first)); left -= first; }
        var buf = new byte[1 << 16];
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        while (left > 0)
        {
            wait.CancelAfter(30000);
            int n = await s.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, left)), wait.Token);
            if (n == 0) throw new IOException("The phone stopped sending.");
            await write(buf.AsMemory(0, n));
            left -= n;
        }
    }

    async Task Receive(NetworkStream s, Request r)
    {
        if (r.Length < 0) { await Reply(s, 411, "text/plain", ""); return; }
        var inc = new Incoming { Name = CleanName(r.Query.GetValueOrDefault("name")), Size = r.Length };
        Directory.CreateDirectory(_folder);
        try { if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_folder))!).AvailableFreeSpace < r.Length + (50L << 20)) { await Reply(s, 507, "text/plain", ""); return; } } catch (Exception ex) when (ex is not OperationCanceledException) { }
        var part = Path.Combine(_folder, "." + Guid.NewGuid().ToString("N") + ".part");
        FileChanged?.Invoke(inc);
        try
        {
            long told = Environment.TickCount64;
            await using (var f = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, true))
                await Body(s, r, async b =>
                {
                    await f.WriteAsync(b, _stop.Token);
                    inc.Done += b.Length;
                    if (Environment.TickCount64 - told > 150) { told = Environment.TickCount64; FileChanged?.Invoke(inc); }
                });
            inc.Path = Keep(part, _folder, inc.Name);
            inc.Name = Path.GetFileName(inc.Path);
            FileChanged?.Invoke(inc);
            await Reply(s, 200, "application/json", "{}");
        }
        catch
        {
            if (inc.Path == null)
            {
                try { File.Delete(part); } catch { }
                inc.Failed = true;
                FileChanged?.Invoke(inc);
            }
            throw;
        }
    }

    async Task ReceiveText(NetworkStream s, Request r)
    {
        if (r.Length < 0) { await Reply(s, 411, "text/plain", ""); return; }
        if (r.Length > MaxText) { await Reply(s, 413, "text/plain", ""); return; }
        using var ms = new MemoryStream();
        await Body(s, r, b => { ms.Write(b.Span); return Task.CompletedTask; });
        var t = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        if (!string.IsNullOrWhiteSpace(t)) TextReceived?.Invoke(t);
        await Reply(s, 200, "application/json", "{}");
    }

    /// <summary>Only a file name that every system accepts: no folders, no device names, no hidden files.</summary>
    internal static string CleanName(string name)
    {
        name = (name ?? "").Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..].Normalize(NormalizationForm.FormC);
        var o = new StringBuilder();
        foreach (var c in name) o.Append(char.IsControl(c) || "<>:\"|?*".Contains(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' ? '_' : c);
        var t = o.ToString().Trim().TrimStart('.').TrimEnd('.', ' ');
        if (t.Length == 0) return "file";
        var stem = Path.GetFileNameWithoutExtension(t);
        var ext = Path.GetExtension(t);
        if (System.Text.RegularExpressions.Regex.IsMatch(stem.Split('.')[0].Trim(), "^(con|prn|aux|nul|com[0-9]|lpt[0-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) stem = "_" + stem;
        if (ext.Length > 20) { stem += ext; ext = ""; }
        return (stem.Length > 120 ? stem[..120].TrimEnd() : stem) + ext;
    }

    /// <summary>A complete file gets its real name in the folder; returns where it is now.</summary>
    internal static string Keep(string part, string folder, string name)
    {
        lock (_names)
        {
            var to = Free(Path.Combine(folder, name));
            File.Move(part, to);
            return to;
        }
    }

    /// <summary>"photo.jpg", then "photo (2).jpg"… Nothing is ever overwritten.</summary>
    static string Free(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        var stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
        for (int i = 2; ; i++) { var p = $"{stem} ({i}){Path.GetExtension(path)}"; if (!File.Exists(p) && !Directory.Exists(p)) return p; }
    }

    static string Page(string name)
    {
        using var r = new StreamReader(typeof(PhoneServer).Assembly.GetManifestResourceStream($"Toolbelt.{name}.html")!);
        return Fill(r.ReadToEnd());
    }

    static string Fill(string html)
    {
        // {{key}} = a text in the app's language, safe inside HTML and inside a quoted script text
        return System.Text.RegularExpressions.Regex.Replace(html, @"\{\{([\w.]+)\}\}", m => m.Groups[1].Value == "lang" ? Loc.Lang : Loc.T(m.Groups[1].Value).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"));
    }

    public static string Size(long n) => n < 1024 ? n + " B" : n < 1 << 20 ? $"{n / 1024.0:0} KB" : n < 1 << 30 ? $"{n / 1048576.0:0.#} MB" : $"{n / 1073741824.0:0.##} GB";

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        try { _listener?.Stop(); } catch { }
    }
}
