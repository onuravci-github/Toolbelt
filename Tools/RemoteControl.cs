using System.Buffers.Binary;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace Toolbelt;

/// <summary>
/// The phone uses this computer: its browser shows the screen and sends touches back (Tools\remote.html), sealed by <see cref="RemoteSeal"/>.
/// Nothing is shown and no touch counts before "Allow" was clicked on this computer; one phone at a time; ending it here
/// ends it at once. A phone that was locked for a moment comes back with a ticket it got when it was allowed.
/// Events are raised on worker threads.
/// </summary>
internal sealed class RemoteControl : IDisposable
{
    public enum Step { Off, Asking, On, Away }

    const int Longest = 1920, MaxMessage = 64 * 1024;
    internal static TimeSpan AskFor = TimeSpan.FromSeconds(60), Quiet = TimeSpan.FromSeconds(12), AwayFor = TimeSpan.FromMinutes(10);
    /// <summary>Tests: a pretend screen, mouse and keyboard.</summary>
    internal static Func<IRemoteDesk> TestDesk { get; set; }

    readonly object _gate = new();
    readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);
    readonly CancellationTokenSource _stop = new();
    byte[] _ticket;
    Connection _now;
    TaskCompletionSource<bool> _ask;
    CancellationTokenSource _away;

    public Step Now { get; private set; }
    /// <summary>"iPhone", "Android" or "" (what the browser says it is).</summary>
    public string Who { get; private set; } = "";
    /// <summary>It ended because the phone stayed away.</summary>
    public bool LeftAlone { get; private set; }
    public event Action Changed;

    /// <summary>Goes into the QR code behind the #: browsers keep that part to themselves.</summary>
    public string Code => Convert.ToHexString(_secret).ToLowerInvariant();

    /// <summary>"Allow" or "Don't allow" on this computer.</summary>
    public void Answer(bool yes) { lock (_gate) _ask?.TrySetResult(yes); }

    /// <summary>Ends it; the phone has to ask again.</summary>
    public void End()
    {
        Connection c;
        lock (_gate)
        {
            if (Now == Step.Off) return;
            (c, _now, _ticket) = (_now, null, null);
            _ask?.TrySetResult(false);
            _away?.Cancel();
            Now = Step.Off;
        }
        if (c != null) _ = c.Finish("end");
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        Changed = null;
        End();
        _stop.Cancel();
    }

    // ---------- one phone ----------

    public async Task Serve(WebSocket ws)
    {
        using var c = new Connection(ws, _stop.Token);
        try
        {
            var hello = await c.Meet(_secret);
            if (hello == null) return;
            string Field(string n) => hello.Value.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            bool known;
            byte[] given = Encoding.ASCII.GetBytes(Field("ticket"));
            Connection old = null;
            TaskCompletionSource<bool> ask = null;
            lock (_gate)
            {
                known = _ticket != null && CryptographicOperations.FixedTimeEquals(given, _ticket);
                if (known) { (old, _now) = (_now, c); _away?.Cancel(); Now = Step.On; }
                else if (Now is Step.Off or Step.Asking)
                {
                    _ask?.TrySetResult(false); // the page was opened again: the newer question counts
                    _ask = ask = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    Who = Field("who") switch { "iphone" => "iPhone", "android" => "Android", _ => "" };
                    Now = Step.Asking;
                }
            }
            old?.Drop();
            if (!known)
            {
                if (ask == null) { await c.Finish("busy"); return; }
                Changed?.Invoke();
                await c.Say(new { t = "wait" });
                var leaves = c.Listen(_ => { });
                bool yes = await Task.WhenAny(ask.Task, leaves, Task.Delay(AskFor, _stop.Token)) == ask.Task && ask.Task.Result;
                lock (_gate)
                {
                    bool mine = _ask == ask;
                    if (mine) _ask = null;
                    yes &= mine && !leaves.IsCompleted;
                    if (yes) { _ticket = Encoding.ASCII.GetBytes(Convert.ToHexString(RandomNumberGenerator.GetBytes(20))); _now = c; Now = Step.On; }
                    else if (mine) Now = Step.Off;
                }
                Changed?.Invoke();
                if (!yes) { await c.Finish("no"); return; }
                await Use(c, leaves);
            }
            else { Changed?.Invoke(); await Use(c, null); }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException or System.Net.Sockets.SocketException) { } // the phone went away
        finally
        {
            bool gone = false;
            lock (_gate)
                if (_now == c)
                {
                    (_now, Now, gone) = (null, Step.Away, true);
                    _away?.Cancel();
                    _away = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    _ = Task.Delay(AwayFor, _away.Token).ContinueWith(t => { if (!t.IsCanceled) { LeftAlone = true; End(); } }, TaskScheduler.Default);
                }
            if (gone) Changed?.Invoke();
        }
    }

    async Task Use(Connection c, Task listening)
    {
        using var desk = TestDesk?.Invoke() ?? new WindowsDesk();
        var hands = new Hands(desk, c);
        string ticket;
        lock (_gate) { if (_now != c) return; ticket = Encoding.ASCII.GetString(_ticket); }
        c.Heard = hands.Do;
        await c.Say(new { t = "ok", ticket, screens = desk.Screens.Count, screen = hands.Screen });
        var eyes = new Thread(() => hands.Watch()) { IsBackground = true, Name = "Phone: screen" };
        eyes.SetApartmentState(ApartmentState.MTA);
        eyes.Start();
        try
        {
            await (listening ?? c.Listen(_ => { }));
            if (hands.Bye) End();
        }
        finally
        {
            c.Drop();
            hands.LetGo();
            await Task.Run(() => eyes.Join(3000));
        }
    }

    // ---------- what the phone does ----------

    sealed class Hands(IRemoteDesk desk, Connection c)
    {
        static readonly Dictionary<string, ushort> Keys = new()
        {
            ["esc"] = 0x1B, ["tab"] = 0x09, ["enter"] = 0x0D, ["back"] = 0x08, ["del"] = 0x2E, ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
            ["home"] = 0x24, ["end"] = 0x23, ["pgup"] = 0x21, ["pgdn"] = 0x22, ["win"] = 0x5B, ["space"] = 0x20,
        };
        static readonly Dictionary<string, ushort> Mods = new() { ["ctrl"] = 0x11, ["alt"] = 0x12, ["shift"] = 0x10, ["win"] = 0x5B };

        readonly object _lock = new();
        readonly HashSet<int> _held = new();
        readonly Queue<long> _going = new();
        readonly AutoResetEvent _wake = new(false);
        bool _over;
        double _lag;
        volatile bool _show = true;
        volatile int _screen = Start(desk);
        public int Screen => _screen;
        public bool Bye { get; private set; }

        /// <summary>Begins with the screen the mouse is on.</summary>
        static int Start(IRemoteDesk d) { var s = d.Screens; for (int i = 0; i < s.Count; i++) if (d.Cursor is var (x, y) && Placement.Contains(s[i], x, y)) return i; return 0; }

        Int32Rect Area() { var s = desk.Screens; return s.Count == 0 ? new Int32Rect(0, 0, 1, 1) : s[Math.Clamp(_screen, 0, s.Count - 1)]; }

        public void Do(JsonElement m)
        {
            double N(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : 0;
            int I(string n, int most) => (int)Math.Clamp(N(n), -most, most);
            string S(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            bool On(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            lock (_lock)
            {
                if (_over) return;
                switch (S("t"))
                {
                    case "ack":
                        lock (_going) if (_going.TryDequeue(out long at)) _lag = _lag * 0.7 + (Environment.TickCount64 - at) * 0.3;
                        break;
                    case "show": _show = On("on"); break;
                    case "screen": _screen = Math.Clamp(I("i", 64), 0, Math.Max(0, desk.Screens.Count - 1)); break;
                    case "at":
                        var a = Area();
                        desk.Move(a.X + (int)Math.Clamp(N("x") * a.Width, 0, a.Width - 1), a.Y + (int)Math.Clamp(N("y") * a.Height, 0, a.Height - 1));
                        break;
                    case "by":
                        if (desk.Cursor is not var (cx, cy)) return;
                        desk.Move(cx + I("x", 4000), cy + I("y", 4000));
                        // the picture follows the mouse to the other screen
                        if (desk.Cursor is var (nx, ny) && desk.Screens.ToList().FindIndex(s => Placement.Contains(s, nx, ny)) is >= 0 and var on && on != _screen) { _screen = on; _ = c.Try(new { t = "screen", screen = on }); }
                        break;
                    case "down": if (I("b", 2) is >= 0 and var d && _held.Add(d)) desk.Button(d, true); break;
                    case "up": if (I("b", 2) is var u && _held.Remove(u)) desk.Button(u, false); break;
                    case "wheel": desk.Wheel(I("x", 2400), I("y", 2400)); break;
                    case "type": desk.Type(S("s")); break;
                    case "key":
                        var k = S("k");
                        ushort vk = Keys.TryGetValue(k, out var named) ? named : k.Length == 1 && char.ToUpperInvariant(k[0]) is >= 'A' and <= 'Z' or >= '0' and <= '9' ? char.ToUpperInvariant(k[0]) : (ushort)0;
                        if (vk == 0) break;
                        var mods = m.TryGetProperty("m", out var ms) && ms.ValueKind == JsonValueKind.Array ? ms.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => Mods.GetValueOrDefault(x.GetString())).Where(x => x != 0).Distinct().ToList() : new();
                        foreach (var x in mods) desk.Key(x, true);
                        for (int i = Math.Clamp(I("n", 200), 1, 200); i > 0; i--) { desk.Key(vk, true); desk.Key(vk, false); }
                        for (int i = mods.Count - 1; i >= 0; i--) desk.Key(mods[i], false);
                        break;
                    case "bye": Bye = true; c.Drop(); break;
                }
            }
            _wake.Set();
        }

        /// <summary>The phone is gone: no mouse button stays down.</summary>
        public void LetGo()
        {
            lock (_lock) { _over = true; foreach (var b in _held) desk.Button(b, false); _held.Clear(); }
            _wake.Set();
        }

        /// <summary>Sends what changed on the screen, at most two pictures ahead of the phone, so a slow Wi-Fi means fewer pictures and not old ones.</summary>
        public void Watch()
        {
            byte[] was = null;
            (int W, int H, int Screen) size = default;
            var rough = Int32Rect.Empty; // went out in low quality; sharpened when the screen rests
            (int, int)? cursor = null;
            long moved = 0, awake = 0, looked = 0;
            bool hidden = false;
            int wait = 0;
            try
            {
                while (!c.Over && !_over)
                {
                    _wake.WaitOne(wait);
                    // a touch or the phone's "got it" wakes this early, but never more than 30 pictures a second
                    if (looked + 33 - Environment.TickCount64 is > 0 and <= 33 and var rest) Thread.Sleep((int)rest);
                    long t = Environment.TickCount64;
                    if (t - awake > 30000 || awake == 0) { awake = t; desk.StayAwake(); }
                    if (!_show) { was = null; wait = 300; continue; }
                    lock (_going) if (_going.Count >= 2) { wait = 50; continue; }
                    looked = Environment.TickCount64;
                    int screen = _screen;
                    var area = Area();
                    var now = desk.Picture(area, Longest, out int w, out int h);
                    if (now == null)
                    {
                        if (!hidden) { hidden = true; Send(c.Say(new { t = "hidden", on = true })); }
                        was = null; wait = 400; continue;
                    }
                    if (hidden) { hidden = false; Send(c.Say(new { t = "hidden", on = false })); }
                    if (size != (w, h, screen)) { size = (w, h, screen); was = null; rough = Int32Rect.Empty; cursor = null; }
                    var part = RemotePicture.Changed(was, now, w, h);
                    bool slow = _lag > 170;
                    if (part.HasArea)
                    {
                        Picture(now, w, h, part, slow ? 42 : 74);
                        rough = slow ? RemotePicture.Both(rough, part) : was == null ? Int32Rect.Empty : rough;
                        moved = t; was = now; wait = 30;
                    }
                    else
                    {
                        if (rough.HasArea && t - moved > 350) { Picture(now, w, h, rough, 80); rough = Int32Rect.Empty; }
                        wait = t - moved > 3000 ? 130 : 60;
                    }
                    if (desk.Cursor is var (x, y) && (x, y) != cursor)
                    {
                        cursor = (x, y);
                        bool here = Placement.Contains(area, x, y);
                        var m = new byte[5];
                        m[0] = 3;
                        BinaryPrimitives.WriteUInt16LittleEndian(m.AsSpan(1), here ? (ushort)((x - area.X) * 65534L / area.Width) : (ushort)65535);
                        BinaryPrimitives.WriteUInt16LittleEndian(m.AsSpan(3), here ? (ushort)((y - area.Y) * 65534L / area.Height) : (ushort)65535);
                        Send(c.Send(m));
                        wait = Math.Min(wait, 30);
                    }
                }
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
            catch (Exception ex) { App.LogError(ex); }
            c.Drop();
        }

        static void Send(Task t) => t.GetAwaiter().GetResult();

        void Picture(byte[] now, int w, int h, Int32Rect part, int quality)
        {
            var jpg = RemotePicture.Jpeg(now, w, part, quality);
            var m = new byte[13 + jpg.Length];
            m[0] = 2;
            int at = 1;
            foreach (int v in new[] { w, h, part.X, part.Y, part.Width, part.Height }) { BinaryPrimitives.WriteUInt16LittleEndian(m.AsSpan(at), (ushort)v); at += 2; }
            jpg.CopyTo(m, 13);
            lock (_going) _going.Enqueue(Environment.TickCount64);
            Send(c.Send(m));
        }
    }

    // ---------- the sealed line ----------

    sealed class Connection : IDisposable
    {
        readonly WebSocket _ws;
        readonly CancellationTokenSource _end;
        readonly SemaphoreSlim _turn = new(1);
        RemoteSeal _seal;
        /// <summary>Takes the phone's messages once it is allowed.</summary>
        public volatile Action<JsonElement> Heard;

        public Connection(WebSocket ws, CancellationToken stop) { _ws = ws; _end = CancellationTokenSource.CreateLinkedTokenSource(stop); }

        public bool Over => _end.IsCancellationRequested || _ws.State != WebSocketState.Open;

        /// <summary>Both sides add something random, so old recordings are worthless; then the phone shows that it has the code.</summary>
        public async Task<JsonElement?> Meet(byte[] secret)
        {
            var mine = RandomNumberGenerator.GetBytes(RemoteSeal.Nonce);
            await _ws.SendAsync(mine, WebSocketMessageType.Binary, true, _end.Token);
            var theirs = await Receive(TimeSpan.FromSeconds(10));
            if (theirs is not { Length: RemoteSeal.Nonce }) return null;
            _seal = new RemoteSeal(secret, mine, theirs, true);
            var m = await Next(TimeSpan.FromSeconds(10));
            return m is { } j && j.TryGetProperty("t", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "hello" ? j : null;
        }

        async Task<byte[]> Receive(TimeSpan quiet)
        {
            var buf = new byte[4096];
            using var ms = new MemoryStream();
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
            wait.CancelAfter(quiet);
            while (true)
            {
                var r = await _ws.ReceiveAsync(buf.AsMemory(), wait.Token);
                if (r.MessageType != WebSocketMessageType.Binary || ms.Length + r.Count > MaxMessage) return null;
                ms.Write(buf, 0, r.Count);
                if (r.EndOfMessage) return ms.ToArray();
            }
        }

        async Task<JsonElement?> Next(TimeSpan quiet)
        {
            var b = await Receive(quiet);
            var plain = b == null ? null : _seal.Open(b);
            if (plain == null) return null;
            try { using var d = JsonDocument.Parse(plain); return d.RootElement.ValueKind == JsonValueKind.Object ? d.RootElement.Clone() : null; }
            catch (JsonException) { return null; }
        }

        /// <summary>Until the phone goes away or says nothing for a while (it says "ping" every three seconds).</summary>
        public async Task Listen(Action<JsonElement> first)
        {
            Heard ??= first;
            try { while (await Next(Quiet) is { } m) Heard(m); }
            catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
        }

        public async Task Send(byte[] plain)
        {
            await _turn.WaitAsync(_end.Token).ConfigureAwait(false);
            try { await _ws.SendAsync(_seal.Close(plain), WebSocketMessageType.Binary, true, _end.Token).ConfigureAwait(false); }
            finally { _turn.Release(); }
        }

        public Task Say(object o) => Send([1, .. JsonSerializer.SerializeToUtf8Bytes(o)]);

        public async Task Try(object o) { try { await Say(o).ConfigureAwait(false); } catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { } }

        /// <summary>A last word to the phone, then the line is closed.</summary>
        public async Task Finish(string why)
        {
            var said = Try(new { t = why });
            await Task.WhenAny(said, Task.Delay(1500)).ConfigureAwait(false);
            try { if (_ws.State == WebSocketState.Open) await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, _end.Token).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch { }
            Drop();
        }

        public void Drop() { try { _end.Cancel(); } catch (ObjectDisposedException) { } }

        public void Dispose() { Drop(); _ws.Dispose(); }
    }
}
