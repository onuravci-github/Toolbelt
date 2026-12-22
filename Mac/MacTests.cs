#if LOCAL_TESTS
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace Toolbelt;

/// <summary>
/// Self-tests of the Mac version (built only with -p:SelfTest=true, never into a release); they run on Windows (preview) and on a
/// Mac, without a screen. The real clipboard, screen and settings are never used: the clipboard is a private one, the screens are
/// drawn pictures, and CREAPS_DATA_DIR must point to an empty test folder.
///   --selftest          history, privacy rules, QR, colours, placement, updates
///   --nativetest        the Mac's own calls: each group in a process of its own, ended when it takes too long
///   --shots=folder      opens every screen with sample data, uses it, and saves pictures
/// </summary>
static class MacTests
{
    static int _fail, _ok;
    static void Say(string s) { Console.WriteLine(s); Console.Out.Flush(); _alive = Environment.TickCount64; }
    static void Check(string name, bool ok, object info = null) { if (ok) _ok++; else _fail++; Say((ok ? "PASS  " : "FAIL  ") + name + (info == null ? "" : "  [" + info + "]")); }

    // ---------- nothing may wait for ever ----------

    static long _alive; static string _step = "start"; static bool _info;
    /// <summary>Said before each group: if a system call ends the process or never comes back, the log shows which.</summary>
    static void Step(string s) { _step = s; Say("----  " + s); }

    /// <summary>Ends the process when nothing was said for a while (a blocked thread can't be stopped any other way).</summary>
    static void Watch(int seconds)
    {
        _alive = Environment.TickCount64;
        new Thread(() =>
        {
            while (Environment.TickCount64 - Interlocked.Read(ref _alive) < seconds * 1000) Thread.Sleep(200);
            Console.WriteLine($"{(_info ? "WAY " : "FAIL")}  {_step} took too long (nothing for {seconds} s)"); Console.Out.Flush();
            MacNative.ExitNow(1);
        }) { IsBackground = true }.Start();
    }

    public static bool TryRun(string[] args, out int code)
    {
        code = 0;
        string V(string k) => args.FirstOrDefault(a => a.StartsWith(k))?[k.Length..];
        string shots = V("--shots="), group = V("--native=");
        if (!args.Contains("--selftest") && !args.Contains("--nativetest") && shots == null && group == null) return false;
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (!AppPaths.IsOverride) { Console.WriteLine("Set CREAPS_DATA_DIR to a test folder first."); code = 2; return true; }
        if (Directory.Exists(AppPaths.Data) && Directory.EnumerateFileSystemEntries(AppPaths.Data).Any(f => Path.GetFileName(f) != "error.log")) { Console.WriteLine("The test folder must be empty: " + AppPaths.Data); code = 2; return true; }
        Directory.CreateDirectory(AppPaths.Data);
        if (args.Contains("--nativetest")) code = NativeGroups();
        else
        {
            if (group != null && !Groups.ContainsKey(group)) { Say("No such group: " + group); code = 2; return true; }
            _info = group?.StartsWith("info: ") == true; Watch(group != null ? Groups[group].Seconds : 20);
            MacNative.Quiet = shots != null;
            Step("private pasteboard"); MacBoard.UsePrivate();
            if (!MacBoard.IsPrivate) { Say("FAIL  no private pasteboard; the real one is not used for tests"); MacNative.ExitNow(1); }
            Step("Avalonia without a screen");
            AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().WithAppFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            Step(group ?? "logic");
            try { if (group != null) Groups[group].Run(); else if (shots == null) Logic(); else Shots(shots); }
            catch (Exception x) { Check("no exception", false, x); }
            foreach (var k in Loc.Missing) Check("text exists: " + k, false);
            var log = Path.Combine(AppPaths.Data, "error.log");
            Check("nothing in the error log", !File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : null);
            code = _fail == 0 ? 0 : 1;
        }
        Say($"{_ok} passed, {_fail} failed");
        if (MacNative.Mac) MacNative.ExitNow(code); // not the usual way out: it waits for system calls that are still running
        return true;
    }

    const int TooLong = int.MinValue;

    /// <summary>Runs this program again for one group. Its lines are passed on; after the limit it is ended and the next one follows.</summary>
    static (int exit, string output) Run(string group, int seconds)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath, new[] { "--native=" + group }) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        psi.Environment["CREAPS_DATA_DIR"] = Path.Combine(AppPaths.Data, group.Replace(' ', '-').Replace(":", ""));
        var o = new System.Text.StringBuilder(); void Line(string l) { if (l != null) lock (o) o.AppendLine(l); }
        using var p = System.Diagnostics.Process.Start(psi);
        p.OutputDataReceived += (_, e) => Line(e.Data); p.ErrorDataReceived += (_, e) => Line(e.Data); p.BeginOutputReadLine(); p.BeginErrorReadLine();
        bool done = p.WaitForExit(seconds * 1000); if (!done) { p.Kill(true); p.WaitForExit(3000); } else p.WaitForExit(2000);
        Thread.Sleep(100); lock (o) return (done ? p.ExitCode : TooLong, o.ToString().TrimEnd());
    }

    static int NativeGroups()
    {
        if (!MacNative.Mac) Say("Not a Mac: only the groups for every system.");
        foreach (var (name, g) in Groups.Where(g => g.Key != "never ends" && MacNative.Mac))
        {
            Say("====  " + name);
            var (exit, output) = Run(name, g.Seconds + 15); Say(output);
            if (name.StartsWith("info: ")) Say("      only information"); else if (exit == 0) _ok++; else { _fail++; Say(exit == TooLong ? $"FAIL  {name} took too long" : $"FAIL  {name} (exit code {exit})"); }
        }
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>Runs the app's real message loop (timers included) for a while, or until the condition holds.</summary>
    static void Pump(double seconds, Func<bool> until = null)
    {
        var frame = new DispatcherFrame(); var end = DateTime.Now.AddSeconds(seconds);
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Normal, (_, _) => { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); if (DateTime.Now > end || until?.Invoke() == true) frame.Continue = false; });
        t.Start(); Dispatcher.UIThread.PushFrame(frame); t.Stop();
    }

    static T Wait<T>(Task<T> t, double seconds = 18) { Pump(seconds, () => t.IsCompleted); return t.IsCompleted ? t.Result : default; }

    // ---------- pictures made here ----------

    static Pix Draw(int w, int h, Action<SKCanvas> paint)
    {
        using var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(b)) paint(c);
        return new Pix(b.Bytes, w, h);
    }
    static SKPaint Ink(uint rgb) => new() { Color = new SKColor(rgb | 0xFF000000), IsAntialias = true };
    static SKPaint Fade(int w, int h, params uint[] c) => new() { Shader = SKShader.CreateLinearGradient(new(0, 0), new(w, h), c.Select(x => new SKColor(x | 0xFF000000)).ToArray(), SKShaderTileMode.Clamp) };

    static Pix Bands(int w, int h, (uint color, double share)[] bands) => Draw(w, h, c => { float x = 0; foreach (var (col, s) in bands) { c.DrawRect(x, 0, (float)(w * s) + 1, h, new SKPaint { Color = new SKColor(col | 0xFF000000) }); x += (float)(w * s); } });
    static Pix Noise(int w, int h) { var r = new Random(7); var px = new byte[w * h * 4]; r.NextBytes(px); for (int i = 3; i < px.Length; i += 4) px[i] = 255; return new Pix(px, w, h); }
    static Pix Qr(string text, int size) { var (p, w, h) = QrService.CreatePixels(text, size); return new Pix(p, w, h); }
    static List<QrService.Result> Read(Pix p) => QrService.Decode(p.Bgra, p.Width, p.Height);

    /// <summary>A busy pretend desktop with a QR code on it.</summary>
    static Pix Desktop(int w, int h, string qr)
    {
        var code = qr == null ? null : Qr(qr, h / 3);
        return Draw(w, h, c =>
        {
            c.DrawRect(0, 0, w, h, Fade(w, h, 0x1E1E3C, 0x7850C8));
            var r = new Random(3);
            for (int i = 0; i < 40; i++) c.DrawRect(r.Next(w), r.Next(h), r.Next(20, 300), r.Next(10, 120), Ink((uint)r.Next(1 << 24)));
            if (code == null) return;
            using var img = SKImage.FromPixelCopy(new SKImageInfo(code.Width, code.Height, SKColorType.Bgra8888), code.Bgra);
            c.DrawImage(img, w * 0.6f, h * 0.4f);
        });
    }

    static Pix Landscape(int w, int h) => Draw(w, h, c =>
    {
        c.DrawRect(0, 0, w, h, Fade(0, h, 0x463CAA, 0xE678AA, 0xFFBE8C, 0xFFBE8C));
        c.DrawCircle(w * 0.7f, h * 0.52f, h * 0.1f, Ink(0xFFE2A0));
        void Hills(uint color, params float[] ys) { using var b = new SKPath(); b.MoveTo(0, h); for (int i = 0; i < ys.Length; i++) b.LineTo(w * i / (float)(ys.Length - 1), h * ys[i]); b.LineTo(w, h); b.Close(); c.DrawPath(b, Ink(color)); }
        Hills(0x3A2C78, 0.62f, 0.35f, 0.58f, 0.3f, 0.6f, 0.45f); Hills(0x1C2046, 0.75f, 0.6f, 0.78f, 0.65f);
        c.DrawRect(0, h * 0.86f, w, h * 0.14f, Ink(0x3C6EA0));
    });
    static Pix Flower(int w, int h) => Draw(w, h, c =>
    {
        c.DrawRect(0, 0, w, h, Fade(w, h, 0x8CC85A, 0x1E5028));
        for (int i = 0; i < 12; i++) { c.Save(); c.RotateDegrees(i * 30, w / 2f, h / 2f); c.DrawOval(w / 2f, h * 0.3f, w * 0.07f, h * 0.2f, Ink(0xF05AA0)); c.Restore(); }
        c.DrawCircle(w / 2f, h / 2f, w * 0.07f, Ink(0xFAC83C));
    });
    static Pix Waves(int w, int h) => Draw(w, h, c =>
    {
        c.DrawRect(0, 0, w, h, Fade(w, h, 0x28146E, 0x6E3CE6));
        for (int i = 0; i < 4; i++) c.DrawOval(w * (0.2f + i * 0.25f), h * 1.1f, w * 0.35f, h * (0.8f - i * 0.12f), new SKPaint { Color = new SKColor(170, 130, 255, 70), IsAntialias = true });
    });
    static Pix TextImage(params string[] lines) => Draw(1000, 60 + lines.Length * 50, c =>
    {
        c.Clear(SKColors.White); using var f = new SKFont(SKTypeface.FromFamilyName("Helvetica") ?? SKTypeface.Default, 28); for (int i = 0; i < lines.Length; i++) c.DrawText(lines[i], 30, 60 + i * 50, SKTextAlign.Left, f, Ink(0));
    });

    // ---------- logic ----------

    static void Logic()
    {
        var app = App.Current;
        // a new user's settings on a Mac
        var fresh = Settings.Load();
        Check("first run, shortcut ⌃⌥Q", fresh.IsFirstRun && fresh.HotkeyMods == (Keys.Control | Keys.Option) && Keys.Name(fresh.HotkeyMods, fresh.HotkeyKey, fresh.HotkeyLetter) == "⌃⌥Q");
        fresh.Save(); Check("saved settings are not a first run", !Settings.Load().IsFirstRun);
        var s = new Settings { Retention = Retention.Week, HistoryLimit = 50 }; app.UseSettings(s);

        Check("card (Luhn) detected", Sensitive.Looks("4111 1111 1111 1111")); Check("bad card not detected", !Sensitive.Looks("4111 1111 1111 1112"));
        Check("IBAN detected", Sensitive.Looks("TR33 0006 1005 1978 6457 8413 26")); Check("password detected", Sensitive.Looks("Xk9#mP2$vL7q"));
        Check("normal text not detected", !Sensitive.Looks("Merhaba dunya") && !Sensitive.Looks("https://creaps.com/a?b=C1") && !Sensitive.Looks("user_name_2024"));

        foreach (var text in new[] { "https://creaps.com", "Merhaba Dünya! ğüşiöç", QrService.WifiPayload("Ev Ağı", "p@ss;word", "WPA") })
        { var r = Read(Qr(text, 300)); Check("QR round trip: " + text, r.Count == 1 && r[0].Raw == text, r.Count > 0 ? r[0].Raw : "none"); }
        var wifi = Read(Qr(QrService.WifiPayload("Ev Ağı", "p@ss;word", "WPA"), 300))[0]; Check("Wi-Fi fields", wifi.Type == QrService.Kind.Wifi && wifi.WifiName == "Ev Ağı" && wifi.WifiPassword == "p@ss;word");
        Check("QR on a busy screen", Read(Desktop(1920, 1080, "https://small.example/qr")).Any(r => r.Raw == "https://small.example/qr")); Check("no QR in a plain picture", Read(Desktop(800, 600, null)).Count == 0);

        var bands = new (uint, double)[] { (0x141628, .45), (0x8B6CFF, .25), (0xFFFFFF, .15), (0xFF5C7A, .10), (0x3DDC97, .05) };
        var pal = Palette.Extract(Bands(1000, 400, bands).Bgra, 1000, 400);
        Check("palette: 5 colours, right shares, largest first", pal.Count == 5 && bands.Select((b, i) => Math.Abs(pal[i].Share - b.Item2) < .02 && ColorText.Hex(pal[i].Color) == "#" + b.Item1.ToString("X6")).All(x => x), string.Join(" ", pal.Select(p => ColorText.Hex(p.Color) + $"={p.Share:0.00}")));
        Check("palette: at most 10", Palette.Extract(Noise(800, 500).Bgra, 800, 500).Count == 10);
        var pp = Pix.Decode(ColorView.PalettePng(pal)); Check("palette picture", pp.Width == 800 && pp.Height == 220 && pp.Bgra[0] == 0x28 && pp.Bgra[2] == 0x14);
        Check("colour texts", ColorText.Rgb(Color.FromRgb(139, 108, 255)) == "rgb(139, 108, 255)" && ColorText.Hsl(Color.FromRgb(139, 108, 255)) == "hsl(253, 100%, 71%)" && ColorText.TryParse("#8b6cff", out var pc) && pc == Color.FromRgb(139, 108, 255), ColorText.Hsl(Color.FromRgb(139, 108, 255)));

        // images: PNG keeps every pixel, transparency included
        var im = Noise(64, 40); im.Bgra[3] = 0; im.Bgra[7] = 128; im.Bgra[0] = im.Bgra[1] = im.Bgra[2] = 0; var back = Pix.Decode(im.Png());
        Check("PNG round trip", back.Width == 64 && Enumerable.Range(0, im.Bgra.Length).All(i => Math.Abs(im.Bgra[i] - back.Bgra[i]) <= 1)); Check("not an image", Pix.Decode(new byte[] { 1, 2, 3 }) == null);
        // 3×2 pixels, numbered; each orientation read back by hand from the EXIF definition
        var six = new Pix(Enumerable.Range(1, 6).SelectMany(i => new byte[] { (byte)i, 0, 0, 255 }).ToArray(), 3, 2); string Order(int e) { var u = six.Upright(e); return u.Width + ":" + string.Concat(Enumerable.Range(0, 6).Select(i => u.Bgra[i * 4])); }
        Check("photos are turned upright", new[] { "3:123456", "3:321654", "3:654321", "3:456123", "2:142536", "2:415263", "2:635241", "2:362514" }.Select((x, i) => Order(i + 1) == x).All(x => x), string.Join(" ", Enumerable.Range(1, 8).Select(Order)));
        var crop = im.Crop(60, 30, 50, 50); Check("crop stays inside", crop.Width == 4 && crop.Height == 10 && crop.Bgra[0] == im.Bgra[(30 * 64 + 60) * 4]);

        Step("history"); Store(s);
        Step("pasteboard"); Clipboard(s);
        Step("places"); Places();

        Check("words in reading order", OcrService.Arrange(new[] { ("1.", 10.0, 0.0, 12.0, 14.0), ("2.", 10.0, 30.0, 12.0, 14.0), ("README", 40.0, 1.0, 60.0, 14.0), ("file", 104.0, 0.0, 30.0, 14.0), ("docs", 40.0, 31.0, 40.0, 14.0) }) == "1. README file\n2. docs");
        Check("Turkish is read first when wanted", OcrService.Choose("", true, new[] { "en-US", "tr-TR" }) == "tr-TR" && OcrService.Choose("", false, new[] { "en-US", "tr-TR" }) == null && OcrService.Choose("", true, new[] { "en-US" }) == null && OcrService.Choose("en-US", true, new[] { "en-US", "tr-TR" }) == "en-US");

        Updates();
        Check("shortcut names", Keys.Name(Keys.Command | Keys.Shift, 49) == "⇧⌘Space" && Keys.Name(0, 96) == "F5" && Keys.Code(PhysicalKey.Q) == 12 && Keys.IsFunctionKey(122) && !Keys.IsFunctionKey(3), Keys.Name(Keys.Command | Keys.Shift, 49));
        foreach (var f in typeof(Ui).GetFields().Where(f => f.IsLiteral && f.Name.StartsWith('G') && f.Name is not ("GText" or "GDrag" or "GWifi"))) Check("symbol drawn: " + f.Name, GlyphIcon.Known((string)f.GetRawConstantValue()));
        var en = Loc.All("en").Keys.ToHashSet(); var tr = Loc.All("tr").Keys.ToHashSet(); Check("EN and TR have the same texts", en.SetEquals(tr), string.Join(",", en.Except(tr).Concat(tr.Except(en))));
        foreach (var l in new[] { "en", "tr" }) { var win = Loc.All(l).Where(t => (t.Value.Contains("Windows") || t.Value.Contains("Alt+")) && !t.Key.StartsWith("scan.ocr.tr.")).Select(t => t.Key).ToList(); Check("no Windows words: " + l, win.Count == 0, string.Join(",", win)); }
        Workers();
        Icons();
        var (exit, said) = Run("never ends", 15); Check("a test that hangs is ended and named", exit is not (0 or TooLong) && said.Contains("FAIL  never ends took too long"), exit);
    }

    static void Store(Settings s)
    {
        var st = new ClipboardStore(s);
        st.AddText(ClipKind.Text, "hello", null, "test"); st.AddText(ClipKind.Link, "https://creaps.com", null, "test"); st.AddText(ClipKind.Text, "hello", null, "test");
        Check("history: a repeated copy moves to the top", st.Items.Count == 2 && st.Items[0].Text == "hello");
        st.AddText(ClipKind.Text, "Xk9#mP2$vL7q", null, "test"); Check("history: a password gets a minute", st.Items[0].ExpiresAt != null);
        st.Items[0].ExpiresAt = DateTime.Now.AddSeconds(-1); st.ApplyRetention(); Check("history: then it is gone", st.Items.All(i => i.Text != "Xk9#mP2$vL7q"));
        s.Sensitive = SensitiveMode.DontSave; st.AddText(ClipKind.Text, "Xk9#mP2$vL7q", null, "test"); Check("history: or never kept", st.Items.All(i => i.Text != "Xk9#mP2$vL7q")); s.Sensitive = SensitiveMode.ExpireSoon;
        st.TogglePin(st.Items.First(i => i.Kind == ClipKind.Link)); foreach (var i in st.Items) i.Time = DateTime.Now.AddDays(-8); st.ApplyRetention(); Check("history: old items go, pinned stay", st.Items.Count == 1 && st.Items[0].Pinned);
        for (int i = 0; i < 80; i++) st.AddText(ClipKind.Text, "item " + i, null, "test"); Check("history: limit", st.Items.Count(i => !i.Pinned) == 50 && st.Items.Count(i => i.Pinned) == 1);
        st.AddImage(Landscape(1600, 900), "test"); var img = st.Items[0]; var th = Pix.Load(img.ThumbPath);
        Check("history: image and thumbnail on disk", img.Kind == ClipKind.Image && ClipboardStore.LoadFull(img) is { Width: 1600, Height: 900 } && th.Width == 400, th?.Width);
        s.Retention = Retention.Session; st.OnExit(); Check("history: cleared at shutdown", st.Items.Count == 1 && st.Items[0].Pinned); Check("history: read again", new ClipboardStore(s).Items.Count == 1);
        st.Clear(true); Check("history: no image files left", Directory.GetFiles(ClipboardStore.ImageDir).Length == 0); s.Retention = Retention.Week;
    }

    /// <summary>The whole way from a copy in another app to the history, on the private clipboard.</summary>
    static void Clipboard(Settings s)
    {
        var st = new ClipboardStore(s); st.Watch(); st.Clear(true);
        int Copy(string text = null, List<string> files = null, byte[] image = null, params string[] marks) { int n = st.Items.Count; MacBoard.Put(text, files, image, marks); st.Poll(); Pump(marks.Length > 0 || !s.SaveHistory || st.IsPaused || !s.KeepImages ? 0.6 : 5, () => st.Items.Count != n); return st.Items.Count - n; }
        Check("copy: text", Copy("Merhaba İstanbul 👋") == 1 && st.Items[0].Kind == ClipKind.Text && st.Items[0].Text == "Merhaba İstanbul 👋", st.Items.FirstOrDefault()?.Text);
        Check("copy: link", Copy("https://creaps.com/a") == 1 && st.Items[0].Kind == ClipKind.Link);
        var png = Landscape(300, 200).Png(); Check("copy: image", Copy(image: png) == 1 && st.Items[0].Kind == ClipKind.Image && st.Items[0].Width == 300 && File.ReadAllBytes(st.Items[0].ImagePath).Length > 100);
        Check("copy: a web picture with its address is a picture", Copy("https://x.example/a.png", image: Flower(100, 80).Png()) == 1 && st.Items[0].Kind == ClipKind.Image);
        Check("copy: table cells with a picture are text", Copy("12\t34", image: Flower(90, 80).Png()) == 1 && st.Items[0].Kind == ClipKind.Text);
        var f = Path.Combine(AppPaths.Data, "Bütçe 2026 (son).txt"); File.WriteAllText(f, "x"); var apart = f.Normalize(System.Text.NormalizationForm.FormD); Check("one spelling for one file", apart != f && Files.Clean(apart) == f && Files.Clean(f) == f && Files.Clean(AppPaths.Data + "/") == AppPaths.Data && Files.Clean("/") == "/");
        Check("copy: files", Copy(files: new() { f, AppPaths.Data }) == 1 && st.Items[0].Kind == ClipKind.Files && st.Items[0].Files.Count == 2 && Path.GetFileName(st.Items[0].Files[0]) == Path.GetFileName(f), string.Join(" | ", st.Items[0].Files ?? new()));
        foreach (var m in new[] { "org.nspasteboard.ConcealedType", "org.nspasteboard.TransientType", "org.nspasteboard.AutoGeneratedType", "com.agilebits.onepassword" }) Check("not kept: " + m, Copy("secret from a password manager", marks: m) == 0);
        s.SaveHistory = false; Check("not kept: history off", Copy("off") == 0); s.SaveHistory = true;
        st.Pause(TimeSpan.FromMinutes(10)); Check("not kept: paused", Copy("paused") == 0); st.Pause(TimeSpan.Zero);
        s.KeepImages = false; Check("not kept: images off", Copy(image: Waves(120, 90).Png()) == 0); s.KeepImages = true;
        int count = st.Items.Count;
        foreach (var it in st.Items.ToList()) { bool ok = st.CopyToClipboard(it); st.Poll(); Pump(0.3); var types = MacBoard.Types(); Check("put back: " + it.Kind, ok && st.Items.Count == count && st.Items[0] == it && it.Kind switch { ClipKind.Image => Pix.Decode(MacBoard.Image()).Width == it.Width, ClipKind.Files => MacBoard.FilePaths().Count == 2, _ => MacBoard.Text() == it.Text }, string.Join(",", types)); }
        s.SaveHistory = false; st.AddExternal("read from the screen"); s.SaveHistory = true; st.Pause(TimeSpan.FromMinutes(1)); st.AddExternal("read from the screen"); st.Pause(TimeSpan.Zero); Check("read text is not kept while the history is off or paused", st.Items.Count == count);
        st.SetTextQuiet("#8B6CFF"); st.Poll(); Pump(0.3); Check("own copies are not new items", st.Items.Count == count && MacBoard.Text() == "#8B6CFF");
        st.Clear(true);
    }

    /// <summary>System calls that hang: everybody gets an answer in time, and it works again as soon as it can.</summary>
    static void Workers()
    {
        var one = new Worker("test", 200, spares: 0); Check("a call that hangs: the caller goes on", one.Now(() => { Thread.Sleep(900); return 1; }, 7, 250) == 7 && !one.Healthy && one.Now(() => 2, 8) == 8); Pump(1.2); Check("and later calls work again", one.Now(() => 3, 9) == 3 && one.Healthy);
        using var go = new ManualResetEventSlim(); var w = new Worker("test 2", 200); int Hang() { go.Wait(); return 1; }
        Check("a lost thread is replaced", w.Now(Hang, 7, 250) == 7 && w.Now(() => 2, 8) == 2 && w.Healthy); Check("calls from its own thread don't wait for it", w.Now(() => w.Now(() => 5, 6), 7) == 5);
        for (int i = 0; i < 3; i++) w.Now(Hang, 7, 250);
        var t = System.Diagnostics.Stopwatch.StartNew(); bool all = Enumerable.Range(0, 50).All(_ => w.Now(() => 2, 8) == 8); Check("three times, then the substitute comes at once", all && t.ElapsedMilliseconds < 400 && Worker.AnyRunning, t.ElapsedMilliseconds + " ms for 50");
        go.Set(); Pump(0.3); Check("they came back: all is well", w.Now(() => 4, 9) == 4 && w.Healthy && !Worker.AnyRunning);
    }

    /// <summary>An app of two files whose icon has a small red and a large violet picture.</summary>
    static string FakeApp(string icon)
    {
        static byte[] Part(string type, byte[] png) => System.Text.Encoding.ASCII.GetBytes(type).Concat(Big(png.Length + 8)).Concat(png).ToArray(); static byte[] Big(int n) => BitConverter.GetBytes(n).Reverse().ToArray();
        var app = Path.Combine(AppPaths.Data, "Örnek " + icon + ".app"); var res = Path.Combine(app, "Contents", "Resources"); Directory.CreateDirectory(res);
        File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"), $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><plist version=\"1.0\"><dict><key>CFBundleIdentifier</key><string>test.toolbelt</string><key>CFBundleIconFile</key><string>{icon}</string></dict></plist>");
        var parts = Part("ic07", Bands(128, 128, new (uint, double)[] { (0xFF0000, 1) }).Png()).Concat(Part("ic09", Bands(512, 512, new (uint, double)[] { (0x8B6CFF, 1) }).Png())).ToArray(); File.WriteAllBytes(Path.Combine(res, icon + ".icns"), "icns"u8.ToArray().Concat(Big(parts.Length + 8)).Concat(parts).ToArray());
        return app;
    }
    static bool Violet(Pix p) => p != null && p.Bgra[2] == 0x8B && p.Bgra[1] == 0x6C;

    /// <summary>The Finder's icon service never answers: an app keeps its icon, everything else its drawn one, and nobody waits long.</summary>
    static void Icons()
    {
        var app = FakeApp("AppIcon"); var small = AppIconFile.Read(app, 96); var large = AppIconFile.Read(app, 256);
        Check("an app's own icon file, in the best size", small is { Width: 96 } && small.Bgra[2] == 255 && small.Bgra[1] == 0 && large is { Width: 256 } && Violet(large), $"{small?.Width} {large?.Width}");
        Check("a broken icon file is no error", AppIconFile.Png("icns\0\0\0\x20ic07\x7F\0\0\0"u8, 96).Length == 0 && AppIconFile.Png("x"u8, 96).Length == 0 && AppIconFile.Read(AppPaths.Data, 96) == null);
        var photo = Path.Combine(AppPaths.Data, "önizleme.png"); File.WriteAllBytes(photo, Landscape(800, 500).Png()); Check("a picture file is its own preview", Wait(MacThumbs.Preview(photo, 100)) is { Width: 200, Height: 125 });
        using var go = new ManualResetEventSlim(); MacThumbs.TestFinder = _ => { go.Wait(); return null; };
        var file = Path.Combine(AppPaths.Data, "a.xyz"); File.WriteAllText(file, "x"); var t = System.Diagnostics.Stopwatch.StartNew(); Pix p = Wait(MacThumbs.Icon(file)); Check("no icon service: the drawn icon after 4 s", p == null && t.ElapsedMilliseconds is > 3500 and < 5500, t.ElapsedMilliseconds);
        t.Restart(); p = Wait(MacThumbs.Icon(app)); Check("an app shows its own icon, at once", p is { Width: 96 } && t.ElapsedMilliseconds < 1000, t.ElapsedMilliseconds);
        go.Set(); MacThumbs.TestFinder = _ => large; Pump(0.3); Check("the service is back: Finder icons again", Violet(Wait(MacThumbs.Icon(file)))); MacThumbs.TestFinder = null;
    }

    static void Places()
    {
        var w = new PixelRect(0, 25, 1440, 800); // below the menu bar, above the Dock
        foreach (var e in Enum.GetValues<DockEdge>())
        {
            int dw = e == DockEdge.Bottom ? 235 : 70, dh = e == DockEdge.Bottom ? 70 : 235; var (x, y) = Placement.Dock(e, 0.5, w, dw, dh, 10, 1); var dock = new PixelRect(x, y, dw, dh); var rail = new PixelRect(x + 10, y + 10, dw - 20, dh - 20);
            Check("dock on the edge: " + e, e switch { DockEdge.Left => rail.X == 6, DockEdge.Right => rail.Right == w.Right - 6, _ => rail.Bottom == w.Bottom - 6 } && rail.Y >= w.Y, rail);
            Check("dock dropped there stays there: " + e, Placement.Snap(dock, w).Edge == e);
            var (px, py) = Placement.Panel(e, rail, (int)PanelWindow.W + 32, (int)PanelWindow.H + 32, w, 16, 1); var p = new PixelRect(px + 16, py + 16, (int)PanelWindow.W, (int)PanelWindow.H);
            Check("tool window beside it, on the screen: " + e, p.Intersect(rail).Width <= 0 || p.Intersect(rail).Height <= 0 ? w.Contains(p.TopLeft) && p.Right <= w.Right && p.Bottom <= w.Bottom : false, p);
        }
        var second = new PixelRect(-1920, -300, 1920, 1055); var (sx, sy) = Placement.Dock(DockEdge.Left, 1, second, 70, 235, 10, 1); Check("dock on a second screen", sx + 10 == -1914 && sy + 225 <= second.Bottom + 10, $"{sx},{sy}");
        var strip = Placement.DropStrip(DockEdge.Right, w, 1); Check("drop strip", strip == new PixelRect(1300, 25, 140, 800), strip);
    }

    static void Updates()
    {
        MacUpdate.Release Offer(string tag, string repo, params string[] files) => MacUpdate.Offer(JsonDocument.Parse(JsonSerializer.Serialize(new { tag_name = tag, body = "New.\n\n## Türkçe\nYeni.", assets = files.Select(f => new { name = f, browser_download_url = $"https://github.com/{repo}/releases/download/{tag}/{f}" }) })).RootElement, "0.0.5", "arm64");
        const string R = "onuravci-github/Toolbelt"; var both = new[] { "Toolbelt-0.0.6-Setup.exe", "Toolbelt-0.0.6-Mac-arm64.zip", "Toolbelt-0.0.6-Mac-arm64.zip.sha256" };
        var o = Offer("v0.0.6", R, both); Check("update offered, notes in the right language", o?.Version == "0.0.6" && o.Notes == (Loc.IsTr ? "Yeni." : "New."), o?.Notes);
        Check("update: Windows-only release is not offered", Offer("v0.0.6", R, both[0]) == null); Check("update: without a checksum not offered", Offer("v0.0.6", R, both[0], both[1]) == null);
        Check("update: same version not offered", Offer("v0.0.5", R, "Toolbelt-0.0.5-Mac-arm64.zip", "Toolbelt-0.0.5-Mac-arm64.zip.sha256") == null); Check("update: other repository refused", Offer("v0.0.6", "someone/Toolbelt", both) == null);
    }

    /// <summary>The system calls, on a real Mac only: name ("info: …" can't fail), seconds without a sign of life, what to do.</summary>
    const string Calculator = "/System/Applications/Calculator.app";
    static readonly Dictionary<string, (int Seconds, Action Run)> Groups = new()
    {
        ["languages, pointer"] = (20, () =>
        {
            Check("Mac: screens", MacNative.Languages().Count > 0, string.Join(",", MacNative.Languages())); Check("Mac: pointer", MacNative.CursorPos() is var c && c.X > -20000, c);
        }),
        ["keyboard layout, helper process"] = (20, () =>
        {
            Check("Mac: the letter Q has a key", Keys.Find("q", 99) != 99 && Keys.Letter((ushort)Keys.Find("q", 99)) == "q", Keys.Find("q", 99)); Check("Mac: helper starts in its own session", Helper()); Check("Mac: folder rights", MacNative.CanWrite(AppPaths.Data) && !MacNative.CanWrite("/System"));
        }),
        ["permissions, front app"] = (20, () =>
        {
            Say($"      permissions here: paste {MacNative.CanPaste}, screen {MacNative.CanSeeScreen}, clipboard {MacBoard.Access}; front app {MacNative.FrontApp()}");
        }),
        ["running apps"] = (20, () =>
        {
            Check("Mac: running apps", MacNative.RunningApps().All(a => a.Name.Length > 0 && a.Pid > 0), string.Join(", ", MacNative.RunningApps().Select(a => a.Name)));
        }),
        ["shortcut"] = (20, () =>
        {
            Check("Mac: keyboard layout", Keys.CodeOf('v', true) != null, Keys.CodeOf('v', true)); Say($"      ⌘Space (macOS's own) refused: {!Hotkey.Register(Keys.Command, 49, () => { })}"); Check("Mac: shortcut can be registered and freed", Hotkey.Register(Keys.Control | Keys.Option | Keys.Shift | Keys.Command, 80, () => { })); Hotkey.Clear();
        }),
        // what macOS's own services do on this machine: for the log only. GitHub's Macs never answer for icons
        ["info: ways to a picture"] = (45, () =>
        {
            var plain = Path.Combine(AppPaths.Data, "düz yazı.txt"); File.WriteAllText(plain, "x");
            void Way(string name, Func<Pix> get) { Step(name); var t = System.Diagnostics.Stopwatch.StartNew(); var job = Task.Run(get); Pump(6, () => job.IsCompleted); Say($"WAY   {name}: {(!job.IsCompleted ? "no answer" : job.Exception != null ? job.Exception.InnerException.Message : job.Result == null ? "nothing" : job.Result.Width + "×" + job.Result.Height + (job.Result.Bgra.Any(b => b != 0) ? "" : " empty"))} in {t.ElapsedMilliseconds} ms"); }
            Way("Quick Look preview of a text", () => MacThumbs.FromQuickLook(plain, 100, 4).Result);
            foreach (var f in new[] { Calculator, plain, AppPaths.Data }) { Way("Finder icon of " + Path.GetFileName(f), () => MacThumbs.FromFinder(f, 48)); Way("Quick Look icon of " + Path.GetFileName(f), () => MacThumbs.FromQuickLook(f, 48, 1).Result); }
        }),
        ["own pictures"] = (20, () =>
        {
            var app = FakeApp("Özel simge"); Check("Mac: name of an app's icon", MacNative.InfoText(app, "CFBundleIconFile") == "Özel simge" && MacNative.InfoText(app, "nothing") == null && MacNative.InfoText(AppPaths.Data, "CFBundleIconFile") == null, MacNative.InfoText(app, "CFBundleIconFile"));
            Check("Mac: an app's icon from its own files", Violet(AppIconFile.Read(app, 256))); var calc = AppIconFile.Read(Calculator, 96); Say($"      Calculator's own file: {AppIconFile.Find(Calculator)}, {calc?.Width}×{calc?.Height}");
            var file = Path.Combine(AppPaths.Data, "resim önizleme.jpg"); File.WriteAllBytes(file, Landscape(800, 500).Jpeg(90)); var p = MacImage.DecodeFile(file, 200); Check("Mac: a photo made small while it is read", p is { Width: 200, Height: 125 } && p.Bgra.Any(b => b is not (0 or 255)), $"{p?.Width}×{p?.Height}"); Check("Mac: not a picture", MacImage.DecodeFile(Path.Combine(app, "Contents", "Info.plist"), 200) == null && MacImage.DecodeFile(file + "x", 200) == null);
            Check("Mac: a file on this disk is not in iCloud", !MacNative.IsCloudOnly(file) && !MacNative.IsCloudOnly(file + "x"));
        }),
        // the promise: an icon or the drawn one, in time, whatever the services do
        ["file icons"] = (45, () =>
        {
            var plain = Path.Combine(AppPaths.Data, "düz yazı.txt"); File.WriteAllText(plain, "x"); var none = Path.Combine(AppPaths.Data, "yok.bin"); File.WriteAllText(none, "x");
            foreach (var f in new[] { Calculator, plain, AppPaths.Data, Path.Combine(AppPaths.Data, "not there.pdf"), Calculator })
            {
                var drawn = Ui.Glyph(Ui.GDoc); var host = (Panel)Ui.FileIcon(f, 36, drawn); var t = System.Diagnostics.Stopwatch.StartNew(); var p = Wait(MacThumbs.Icon(f), 25); Pump(0.3); bool real = host.Children is [Image { Source: not null }];
                Check("Mac: icon or drawn icon in time: " + Path.GetFileName(f), t.ElapsedMilliseconds < 24000 && (real || host.Children.Contains(drawn)) && (p == null || p.Width >= 32 && p.Bgra.Any(b => b != 0)), $"{(real ? "icon" : "drawn")}, {t.ElapsedMilliseconds} ms");
            }
            var clock = System.Diagnostics.Stopwatch.StartNew(); Wait(MacThumbs.Preview(none, 100), 25); Check("Mac: no preview is no problem", clock.ElapsedMilliseconds < 24000, clock.ElapsedMilliseconds);
        }),
        ["TIFF"] = (20, () =>
        {
            var tiff = ObjC.Bytes(ObjC.Call(ObjC.Call("NSBitmapImageRep", "imageRepWithData:", ObjC.Data(Bands(200, 80, new (uint, double)[] { (0x8B6CFF, 1) }).Png())), "TIFFRepresentation")); var t = Pix.Decode(tiff); Check("Mac: TIFF, exact colour", t is { Width: 200 } && t.Bgra[2] == 0x8B && t.Bgra[1] == 0x6C && t.Bgra[0] == 0xFF, t == null ? null : $"{t.Bgra[2]:X2}{t.Bgra[1]:X2}{t.Bgra[0]:X2}");
        }),
        ["Vision languages"] = (30, () =>
        {
            var langs = Wait(OcrService.LoadLanguages()); Check("Mac: text recognition languages", langs.Contains("en-US"), string.Join(",", langs));
        }),
        ["Vision reads English"] = (45, () => { var en = Wait(OcrService.Read(TextImage("1.  Clipboard history", "2.  Scan a QR code", "3.  Shelf for files"), "en-US"), 42); Check("Mac: reads English, lines in order", en?.Split('\n') is { Length: 3 } l && l[0].Contains("Clipboard") && l[2].Contains("Shelf"), en?.Replace("\n", " | ")); }),
        ["Vision reads Turkish"] = (45, () => { if (!Wait(OcrService.LoadLanguages()).Any(x => x.StartsWith("tr"))) { Say("      this macOS can't read Turkish"); return; } var tr = Wait(OcrService.Read(TextImage("Işık şimdi yağmurlu gün, İstanbul'da öğle çiçek."), "tr-TR"), 42); Check("Mac: reads Turkish letters", new[] { "Işık", "şimdi", "yağmurlu", "İstanbul", "öğle", "çiçek" }.All(x => tr?.Contains(x) == true), tr); }),
        ["screen capture"] = (35, () =>
        {
            ObjC.Call("NSApplication", "sharedApplication"); /* a plain command has no window server connection yet */ if (Environment.GetEnvironmentVariable("TOOLBELT_TEST_SCREEN") == "1" && MacNative.CanSeeScreen) { var shots = Wait(MacCapture.All(), 30); Check("Mac: screen pictures", shots is { Count: > 0 } && shots.All(x => x.Image.Width >= x.Bounds.Width && x.Image.Bgra.Any(b => b is not (0 or 255))), string.Join(", ", shots?.Select(x => $"{x.Bounds} {x.Image.Width}×{x.Image.Height}") ?? Array.Empty<string>())); }
            else Say("      screen capture not tested here");
        }),
        ["never ends"] = (2, () => Thread.Sleep(Timeout.Infinite)),
    };

    static bool Helper()
    {
        var f = Path.Combine(AppPaths.Data, "helper ı.txt"); MacNative.SpawnDetached("/bin/sh", "-c", "ps -o pid=,pgid= -p $$ > \"$1.x\"; mv \"$1.x\" \"$1\"", "test", f); Pump(5, () => File.Exists(f));
        var ids = File.Exists(f) ? File.ReadAllText(f).Split((char[])null, StringSplitOptions.RemoveEmptyEntries) : new[] { "1", "2" }; return ids.Length == 2 && ids[0] == ids[1];
    }

    // ---------- every screen ----------

    static string Save(Pix p, params string[] name) { var f = Path.Combine(new[] { AppPaths.Data }.Concat(name).ToArray()); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, p.Png()); return f; }

    static void Seed(App app)
    {
        bool tr = Loc.IsTr; var st = app.Store;
        st.AddImage(Waves(1600, 900), "Safari"); st.AddImage(Flower(1200, 800), tr ? "Fotoğraflar" : "Photos"); st.AddImage(Landscape(1920, 1080), "Safari");
        var f = Path.Combine(AppPaths.Data, "files", "logo-final.svg"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, "<svg/>"); st.AddText(ClipKind.Files, f, new() { f }, "Finder");
        st.AddText(ClipKind.Text, tr ? "Toplantı yarın 14:00'te, ikinci kattaki salonda." : "Meeting moved to tomorrow 2 PM, room 2B.", null, "Mail"); st.AddText(ClipKind.Text, "Xk9#mP2$vL7q", null, "Safari");
        st.AddText(ClipKind.Text, tr ? "Daha iyi bir yarın tasarla." : "Design a better tomorrow.", null, tr ? "Notlar" : "Notes"); st.AddText(ClipKind.Link, "https://creaps.com", null, "Safari");
        foreach (var it in st.Items.Where(i => i.Kind == ClipKind.Image).Take(2).ToList()) st.TogglePin(it);
        var ago = new[] { 2, 3, 6, 25, 70, 200, 600, 1500 }; for (int i = 0; i < st.Items.Count; i++) st.Items[i].Time = DateTime.Now.AddMinutes(-ago[Math.Min(i, ago.Length - 1)]);
        app.S.RecentColors = new() { "#8B6CFF", "#FF5C7A", "#3DDC97", "#FFC94A", "#5E9BFF", "#C9BBFF" };
    }

    static List<string> ShelfFiles()
    {
        string T(string n) { var f = Path.Combine(AppPaths.Data, "files", n); File.WriteAllText(f, "sample"); return f; }
        return new() { Save(Landscape(800, 500), "files", Loc.IsTr ? "dağlar.png" : "mountains.png"), Save(Flower(600, 600), "files", Loc.IsTr ? "çiçek.png" : "flower.png"), T("Invoice-2026-12.pdf"), T(Loc.IsTr ? "Proje notları.docx" : "Project notes.docx"), T("budget.xlsx"), Save(Waves(800, 500), "files", "cover-art.png"), T("setup.dmg") };
    }

    static void Shots(string dir)
    {
        Directory.CreateDirectory(dir);
        var app = App.Current; app.UseSettings(new Settings { ScanOnOpen = true, SaveHistory = true });
        MacNative.TestPermission = true; OcrService.TestLanguages = new() { "en-US", "tr-TR", "de-DE", "fr-FR" }; OcrService.TestText = Loc.IsTr ? "Işık şimdi yağmurlu gün;\nİstanbul'da öğle." : "Design a better tomorrow.\nRoom 2B, 2 PM."; MacNative.TestCursor = (700, 420);
        MacCapture.Fake = () => new() { new MacCapture.Shot(new PixelRect(0, 0, 1280, 800), Desktop(2560, 1600, "https://creaps.com")) };
        app.StartCore(showDock: false, system: false);
        app.SetupMenuBar(); var menu = app.TrayMenu;
        var low = new[] { "Bg0", "Bg1", "Card", "CardHover" }.Select(b => Contrast(Ui.B("TextFaint"), Ui.B(b))).Min(); Check("faint text can be read on every surface", low >= 4.5, low.ToString("0.0"));
        Check("interface font", FontManager.Current.TryGetGlyphTypeface(new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), out var gt) && gt.FamilyName.StartsWith("Inter") && gt.Weight == FontWeight.SemiBold, gt?.FamilyName + " " + gt?.Weight);
        var items = menu.Items.OfType<NativeMenuItem>().ToList(); Check("menu bar: shortcuts in their own column, Quit last", items[0].Gesture is { Key: Key.Q, KeyModifiers: KeyModifiers.Control | KeyModifiers.Alt } && items[0].Header == Loc.T("tray.show") && items.Any(i => i.Header == Loc.T("mac.settings") && i.Gesture?.Key == Key.OemComma) && items[^1].Header == Loc.T("tray.quit"), items[0].Header + " " + items[0].Gesture);
        Check("dock hidden at the start", !app.Dock.IsVisible); Seed(app);
        app.OnHotkey(); Pump(0.5); Check("shortcut shows the dock", app.Dock.IsVisible); app.OnHotkey(); Check("shortcut hides the dock", !app.Dock.IsVisible); app.OnHotkey(); Pump(0.5);
        Press(app.Dock, Key.Escape, PhysicalKey.Escape); Check("Esc hides the dock", !app.Dock.IsVisible); app.OnHotkey(); Pump(0.3);

        void Shot(string name, params Window[] windows) { Step("picture " + name); Pump(0.5); Sizes(name, windows.Length > 0 ? windows : new Window[] { app.Dock, app.Panel }); Check("picture " + name, Compose(Path.Combine(dir, name + ".png"), windows.Length > 0 ? windows : new Window[] { app.Dock, app.Panel })); }
        PanelWindow Tool(string k) { if (app.Panel?.View.Key != k) app.OpenTool(k); Pump(0.4); return app.Panel; }

        Press(app.Dock, Key.D1, PhysicalKey.Digit1); Pump(0.4); Check("key 1 opens the clipboard", app.Panel?.View.Key == "clipboard" && app.Dock.IsVisible); Shot("1-clipboard");
        var p = app.Panel; double tall = p.Height; int top = p.Position.Y; p.KeyTextInput("creaps.com"); Pump(0.4); Check("search finds one item, the window gets shorter and stays put", Rows(p) == 1 && p.Height < tall && p.Position.Y == top, $"{Rows(p)} rows, {tall} → {p.Height}, {top} → {p.Position.Y}"); Shot("1b-search");
        Press(p, Key.Enter, PhysicalKey.Enter); Pump(0.2); Check("Return copies the found item", MacBoard.Text() == "https://creaps.com");
        ((ClipboardView)p.View).ShowPreview(app.Store.Items.First(i => i.Kind == ClipKind.Image)); Shot("1c-preview"); Press(p, Key.Left, PhysicalKey.ArrowLeft, Ui.Cmd == KeyModifiers.Meta ? RawInputModifiers.Meta : RawInputModifiers.Control); Check("⌘← goes back to the list", app.Panel == p && !((ClipboardView)p.View).Previewing); ((ClipboardView)p.View).ShowPreview(app.Store.Items.First(i => i.Kind == ClipKind.Image)); Pump(0.2); Press(p, Key.Escape, PhysicalKey.Escape); Check("Esc closes the preview first", app.Panel == p); Press(p, Key.Escape, PhysicalKey.Escape); Check("then the window; the dock stays", app.Panel == null && app.Dock.IsVisible);
        MacNative.TestPermission = false; Tool("clipboard"); Shot("1d-clipboard-permission"); app.ClosePanel(); Tool("scan"); _ = ((ScanView)app.Panel.View).ScanArea(); Shot("2d-scan-permission"); Check("without the permission nothing is captured", ScreenPick.Open.Count == 0); app.ClosePanel(); Tool("settings"); Shot("5e-settings-permission"); app.ClosePanel(); MacNative.TestPermission = true;

        p = Tool("scan"); Pump(2, () => Has(p, "https://creaps.com")); Check("scan reads the screen when it opens", Has(p, "https://creaps.com")); Shot("2-scan");
        var scan = (ScanView)p.View; _ = scan.ScanArea(); Pump(1, () => ScreenPick.Open.Count > 0); var o = ScreenPick.Open.FirstOrDefault(); Check("area picker covers the screen", o != null && o.Bounds.Width == 1280, o?.Bounds);
        o.MouseMove(new(100, 100)); o.MouseDown(new(740, 300), MouseButton.Left); o.MouseMove(new(1080, 620)); Shot("2b-area", o); o.MouseUp(new(1080, 620), MouseButton.Left); Pump(3, () => Has(p, "https://creaps.com") && ScreenPick.Open.Count == 0); Check("area with a QR code is read", Has(p, "https://creaps.com") && ScreenPick.Open.Count == 0);
        _ = scan.ScanArea(); Pump(1, () => ScreenPick.Open.Count > 0); ScreenPick.Open[0].MouseDown(new(20, 20), MouseButton.Left); ScreenPick.Open[0].MouseMove(new(300, 120)); ScreenPick.Open[0].MouseUp(new(300, 120), MouseButton.Left); Pump(3, () => Has(p, OcrService.TestText)); Check("area without a code is read as text and copied", Has(p, OcrService.TestText) && MacBoard.Text() == OcrService.TestText && app.Store.Items[0].Text == OcrService.TestText); Shot("2c-text");
        _ = scan.ScanArea(); Pump(1, () => ScreenPick.Open.Count > 0); Press(ScreenPick.Open[0], Key.Escape, PhysicalKey.Escape); Pump(0.3); Check("Esc cancels the picker, not the window", ScreenPick.Open.Count == 0 && app.Panel == p);
        scan.ShowMode(1); Pump(0.5); Shot("2e-create"); app.ClosePanel();

        p = Tool("shelf"); Shot("3a-shelf-empty"); var files = ShelfFiles(); Drop(p, files); app.AddToShelf(files.Select(x => x.Normalize(System.Text.NormalizationForm.FormD))); Check("files dropped on the window, none twice", app.Shelf.Count == 7, app.Shelf.Count); var drawn = Ui.Glyph(Ui.GDoc); var holder = (Panel)Ui.FileIcon(Path.Combine(AppPaths.Data, "no icon.xyz"), 36, drawn); Check("without a Finder icon the drawn one stays", holder.Children.Contains(drawn)); Pump(1); Click(p, Loc.IsTr ? "çiçek.png" : "flower.png"); Click(p, "budget.xlsx", RawInputModifiers.Shift); Shot("3-shelf"); Check("⇧ selects a range", Has(p, Loc.F("shelf.summary.sel", 4, 7)), Loc.F("shelf.summary.sel", 4, 7));
        Press(p, Key.Back, PhysicalKey.Backspace); Pump(0.2); Check("⌫ removes them from the shelf only", app.Shelf.Count == 3 && files.All(File.Exists), app.Shelf.Count);
        var more = Enumerable.Range(1, 14).Select(i => { var f = Path.Combine(AppPaths.Data, "files", $"note-{i:00}.txt"); File.WriteAllText(f, "x"); return f; }).ToList(); Drop(app.Dock, more); Pump(0.3); Check("files dropped on the dock", app.Shelf.Count == 17, app.Shelf.Count); Shot("3b-shelf-many"); app.ClosePanel();
        var cat = new DropCatcher(); var mon = MacNative.Monitors(app.Dock)[0]; cat.Arm(Placement.DropStrip(app.S.Edge, mon.Work, 1), app.S.Edge, 1); cat.ShowZone(app.Dock.RailRect(), app.Dock.ButtonRect("shelf"), app.S.Edge, 1); Shot("3c-drop-target", cat.TabForTest, app.Dock); cat.Disarm();

        p = Tool("color"); Drop(p, new() { Save(Landscape(1200, 700), "files", "landscape.png") }); Pump(1.5); Shot("4-colour");
        var pick = ((ColorView)p.View).Pick(); Pump(1, () => ScreenPick.Open.Count > 0); o = ScreenPick.Open[0]; o.MouseMove(new(420, 300)); Pump(0.2); Shot("4b-magnifier", o); o.MouseDown(new(420, 300), MouseButton.Left); o.MouseUp(new(420, 300), MouseButton.Left); Pump(1, () => pick.IsCompleted);
        var shot = MacCapture.Fake()[0].Image; int at = (600 * shot.Width + 840) * 4; var want = $"#{shot.Bgra[at + 2]:X2}{shot.Bgra[at + 1]:X2}{shot.Bgra[at]:X2}"; Check("picked colour is the pixel's, and copied", MacBoard.Text() == want && app.S.RecentColors[0] == want, MacBoard.Text() + " / " + want); app.ClosePanel();

        Tool("scan"); Press(app.Panel, Key.OemComma, PhysicalKey.Comma, Ui.Cmd == KeyModifiers.Meta ? RawInputModifiers.Meta : RawInputModifiers.Control); Check("⌘, opens the settings", app.Panel?.View.Key == "settings");
        for (int i = 0; i < 4; i++) { SettingsView.NextTab = i; app.ClosePanel(); Tool("settings"); Shot("5" + "abcd"[i] + "-settings"); }
        app.ClosePanel(); p = Tool("settings"); Click(p, app.HotkeyName); Press(p, Key.K, PhysicalKey.K); Check("shortcut needs ⌃, ⌥ or ⌘", Has(p, Loc.T("settings.hotkey.needMod"))); Press(p, Key.K, PhysicalKey.K, RawInputModifiers.Meta | RawInputModifiers.Shift); Check("new shortcut taken", app.HotkeyName == "⇧⌘K" && Has(p, "⇧⌘K")); app.ClosePanel();

        foreach (var e in new[] { DockEdge.Left, DockEdge.Bottom }) { app.Dock.SetEdge(e); Tool("color"); Shot("6-dock-" + e.ToString().ToLowerInvariant()); var d = app.Dock.RailRect(); var r = app.Panel.ScreenRect; Check("tool window beside the dock: " + e, e == DockEdge.Left ? r.X >= d.Right - 16 : r.Bottom <= d.Y + 16, $"{d} {r}"); app.ClosePanel(); }
        app.Dock.SetEdge(DockEdge.Right);
        var at0 = app.Dock.Position; app.Dock.MouseDown(new(13, 60), MouseButton.Left); app.Dock.MouseMove(new(13, 10)); app.Dock.MouseUp(new(13, 10), MouseButton.Left); Check("dock can be dragged along the edge", app.Dock.Position.Y < at0.Y && app.Dock.Position.X == at0.X, $"{at0} → {app.Dock.Position}");

        Notice.Show(Read(Qr("https://creaps.com/kampanya", 300))[0]); Shot("7-qr-notice", CornerCard.Current);
        CornerCard.Current.Close();
        UpdateNotice.Show(new MacUpdate.Release("0.0.6", "x", "", "", Loc.IsTr ? "Mac sürümü geldi.\n- Raf Finder ile çalışıyor\n- Daha hızlı pano" : "The Mac version is here.\n- The shelf works with Finder\n- Faster clipboard"), app.S); Shot("8-update", CornerCard.Current); var upd = CornerCard.Current; Notice.Show(Read(Qr("https://creaps.com/a", 300))[0]); Pump(0.2); Check("a QR card doesn't push the update card away", upd.IsVisible && CornerCard.Current != upd && CornerCard.Current.Position.Y < upd.Position.Y); CornerCard.Current.Close();
        var elog = Path.Combine(AppPaths.Data, "error.log"); var before = File.Exists(elog) ? File.ReadAllText(elog) : null; var su = new Settings { Updating = "99.0.0" }; MacUpdate.AtStart(su); Check("a failed update is said once and skipped", su.Updating == "" && su.SkippedVersion == "99.0.0"); Shot("8b-update-failed", CornerCard.Current); CornerCard.Current.Close(); if (before == null) File.Delete(elog); else File.WriteAllText(elog, before); // only the expected line
        var other = Loc.IsTr ? "en" : "tr"; if (Environment.GetEnvironmentVariable("CREAPS_LANG") == null) { app.S.Language = other; app.LanguageChanged(); Check("language changes at once", Loc.Lang == other && app.Panel.View.Key == "settings"); Check("the menu bar keeps its one menu, in the new language", app.TrayMenu == menu && menu.Items.OfType<NativeMenuItem>().Last().Header == Loc.T("tray.quit")); app.ClosePanel(); }
        foreach (var k in new[] { "clipboard", "scan", "shelf", "color", "settings" }) { var weak = Open(app, k); for (int i = 0; i < 6 && weak.IsAlive; i++) { Pump(0.3); GC.Collect(); GC.WaitForPendingFinalizers(); } Check("closed window is freed: " + k, !weak.IsAlive); }
        using var go = new ManualResetEventSlim(); MacThumbs.TestFinder = _ => { go.Wait(); return null; }; var kept = Open(app, "shelf"); Pump(0.3); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Check("the closed shelf is freed although its icons never came", !kept.IsAlive); go.Set(); MacThumbs.TestFinder = null;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference Open(App app, string key) { app.OpenTool(key); Pump(0.4); var w = new WeakReference(app.Panel); app.ClosePanel(); return w; }

    static void Press(Window w, Key k, PhysicalKey p, RawInputModifiers m = RawInputModifiers.None) { w.KeyPress(k, m, p, null); Pump(0.1); }
    static IEnumerable<string> Texts(Window w) => w.GetVisualDescendants().Where(v => v.IsEffectivelyVisible).Select(v => v switch { TextBox b => b.Text, TextBlock t => t.Text, _ => null }).Where(t => t != null);
    static bool Has(Window w, string text) => Texts(w).Any(t => t == text);
    static int Rows(Window w) => w.GetVisualDescendants().OfType<Border>().Count(b => b.IsEffectivelyVisible && b.ContextMenu != null);
    static void Click(Window w, string text, RawInputModifiers m = RawInputModifiers.None)
    {
        var t = w.GetVisualDescendants().OfType<TextBlock>().First(x => x.Text == text && x.IsEffectivelyVisible); var p = t.TranslatePoint(new(t.Bounds.Width / 2, t.Bounds.Height / 2), w).Value;
        w.MouseMove(p, m); w.MouseDown(p, MouseButton.Left, m); w.MouseUp(p, MouseButton.Left, m); Pump(0.1);
    }
    static void Drop(Window w, List<string> files)
    {
        var d = new DataTransfer(); foreach (var f in files) d.Add(DataTransferItem.CreateFile(Wait(w.StorageProvider.TryGetFileFromPathAsync(f)))); var at = new Point(w.Width / 2, w.Height / 2);
        foreach (var e in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop }) w.DragDrop(at, e, d, DragDropEffects.Copy); Pump(0.2);
    }

    /// <summary>The rules for a Mac (_Brand/MAC-UI.md): no text below 11, everything clickable at least 28 x 28, nothing cut off at the side.</summary>
    static void Sizes(string name, Window[] windows)
    {
        var seen = windows.SelectMany(w => w.GetVisualDescendants()).Where(v => v.IsEffectivelyVisible).ToList();
        var tiny = seen.OfType<TextBlock>().Where(t => t.FontSize < 11 && t.Text?.Length > 0).Select(t => $"{t.Text} ({t.FontSize})").ToList(); Check("texts large enough: " + name, tiny.Count == 0, tiny.Count == 0 ? null : string.Join(" | ", tiny));
        var small = seen.OfType<Control>().Where(c => c.Classes.Contains("click") && (c.Bounds.Width < 28 || c.Bounds.Height < 28)).Select(c => $"{c.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text ?? ToolTip.GetTip(c)} {c.Bounds.Width:0}x{c.Bounds.Height:0}").ToList(); Check("buttons large enough: " + name, small.Count == 0, small.Count == 0 ? null : string.Join(" | ", small));
        // texts in a clickable element (buttons, tabs) must not end in "…"; list rows and tiles may
        var cut = seen.OfType<TextBlock>().Where(t => t.TextLayout.TextLines.Any(l => l.HasCollapsed) && t.FindAncestorOfType<ScrollViewer>() == null).Select(t => t.Text).ToList(); if (cut.Count > 0) Say("      cut: " + string.Join(" | ", cut));
        // every button and card stays inside its window's frame
        var out_ = windows.OfType<PanelWindow>().SelectMany(w => w.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Classes.Contains("click")).Where(c => c.TranslatePoint(default, w) is { } o && (o.X < PanelWindow.Pad || o.X + c.Bounds.Width > w.Width - PanelWindow.Pad)).Select(c => c.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text ?? ToolTip.GetTip(c) as string)).ToList(); Check("nothing past the edge: " + name, out_.Count == 0, out_.Count == 0 ? null : string.Join(" | ", out_));
    }

    static double Light(IBrush b) { var c = ((ISolidColorBrush)b).Color; static double F(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B); }
    static double Contrast(IBrush a, IBrush b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    /// <summary>The windows as they stand on the screen, over a plain desktop colour.</summary>
    static bool Compose(string file, Window[] windows)
    {
        var frames = windows.OrderBy(w => w is DockWindow).Select(w => (w, img: Pix.Decode(Bytes(w)))).ToList(); if (frames.Any(f => f.img == null)) return false;
        int x0 = windows.Min(w => w.Position.X) - 12, y0 = windows.Min(w => w.Position.Y) - 12, x1 = windows.Max(w => w.Position.X + (int)w.Width) + 12, y1 = windows.Max(w => w.Position.Y + (int)w.Height) + 12;
        var o = Draw(x1 - x0, y1 - y0, c =>
        {
            c.DrawRect(0, 0, x1 - x0, y1 - y0, Fade(x1 - x0, y1 - y0, 0x241660, 0x4A28B4, 0x1C1246));
            foreach (var (w, img) in frames) { using var i = SKImage.FromPixelCopy(new SKImageInfo(img.Width, img.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul), img.Bgra); c.DrawImage(i, w.Position.X - x0, w.Position.Y - y0); }
        });
        File.WriteAllBytes(file, o.Png()); return true;
    }

    static byte[] Bytes(Window w)
    {
        using var b = w.CaptureRenderedFrame(); if (b == null) return null; using var ms = new MemoryStream();
#pragma warning disable CS0618
        b.Save(ms);
#pragma warning restore CS0618
        return ms.ToArray();
    }
}
#endif
