using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>Scan: QR codes on the screen, in an area, in a file or on the clipboard; text from an area; and creating a QR.</summary>
public sealed class ScanView : ToolView
{
    public override string Key => "scan";
    public override string Title => Loc.T("tool.scan");
    public override string IconData => Icons.Scan;

    /// <summary>A capture of the screen started just before the window opened (for "scan on open").</summary>
    public Task<Pix> PreCapture;

    Panel _modeHost;
    Control _readUi, _createUi;
    StackPanel _results;
    TextBlock _status;
    /// <summary>Counts the scans: only the newest one may show its result.</summary>
    int _run;

    /// <summary>Read / Create sits next to the title, so the body keeps all its room.</summary>
    public override Control HeaderExtras() => Ui.Segmented(new[] { Loc.T("scan.back"), Loc.T("scan.create") }, 0, ShowMode);

    public override Control Body() => _modeHost = new Panel { Children = { (_readUi = BuildRead()) } };

    internal void ShowMode(int i)
    {
        _modeHost.Children.Clear();
        _modeHost.Children.Add(i == 0 ? _readUi : _createUi ??= BuildCreate());
    }

    // ---------- read: one smart action ----------

    Control BuildRead()
    {
        // [ Select area ]  screen · clipboard · file
        var area = Ui.Button(Loc.T("scan.area"), () => _ = ScanArea(), accent: true, tip: Loc.T("scan.area.tip"), height: 30, icon: Icons.Area);
        var bar = Ui.Cols("*,Auto,Auto,Auto", area,
            SmallAction(Icons.Scan, Loc.T("scan.screen.tip"), () => _ = ScanScreen()),
            SmallAction(Icons.Clipboard, Loc.T("scan.clipboard.tip"), () => _ = ScanClipboard()),
            SmallAction(Icons.Shelf, Loc.T("scan.file.tip"), PickFile));
        bar.Margin = new Thickness(16, 12, 14, 4);

        _status = Ui.Wrapped("", 11.5, Ui.B("TextFaint"));
        _status.Margin = new Thickness(18, 4, 18, 6);
        _results = new StackPanel { Margin = new Thickness(16, 0, 14, 12) };
        SetEmpty();
        return Ui.Rows("Auto,Auto,*", bar, _status, Ui.Scroll(_results));
    }

    static Border SmallAction(string icon, string tip, Action a)
    {
        var b = Ui.Clickable(Ui.Icon(icon, 15, Ui.B("Lavender")), a, tip, 8, Ui.B("Card"), Ui.B("CardHover"), Ui.B("CardPress"));
        b.Width = 30; b.Height = 30; b.Margin = new Thickness(4, 0, 0, 0);
        b.BorderBrush = Ui.B("Line"); b.BorderThickness = new Thickness(1);
        return b;
    }

    void SetEmpty(string text = null)
    {
        _results.Children.Clear();
        var t = Ui.Wrapped(text ?? Loc.T("scan.empty"), 12, Ui.B("TextFaint"), center: true);
        t.MaxWidth = 270; t.Margin = new Thickness(0, 10, 0, 0);
        _results.Children.Add(new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 14), Children = { Ui.Icon(Icons.Qr, 34, Ui.B("Line2"), 1.4), t } });
    }

    public override void Shown()
    {
        _status.Text = Loc.T("scan.hint");
        if (PreCapture != null) _ = FromPreCapture();
    }

    async Task FromPreCapture()
    {
        Pix img = null;
        try { img = await PreCapture; } catch (Exception ex) { App.LogError(ex); }
        PreCapture = null;
        if (img != null && !Panel.IsClosed && _run == 0) await Decode(img, Loc.T("scan.status.screen"), textFallback: false, quietIfNone: true);
    }

    /// <summary>Without the Screen Recording permission macOS only gives an empty desktop: explain instead.</summary>
    bool MaySeeScreen()
    {
        if (MacNative.CanSeeScreen) return true;
        _status.Text = "";
        _results.Children.Clear();
        _results.Children.Add(Permission.Screen(AppRef));
        return false;
    }

    internal async Task ScanScreen()
    {
        if (!MaySeeScreen()) return;
        var img = await Panel.WhileHidden(MacCapture.AtCursor);
        if (img == null) { _status.Text = Loc.T("mac.screen.failed"); return; }
        await Decode(img, Loc.T("scan.status.screen"), textFallback: false);
    }

    internal async Task ScanArea()
    {
        if (!MaySeeScreen()) return;
        var img = await Panel.WhileHidden(() => ScreenPick.SelectRegion(Loc.T("scan.pick.qr")));
        if (img != null) await Decode(img, Loc.T("scan.status.area"), textFallback: true);
    }

    async Task ScanClipboard()
    {
        Pix img = null;
        try
        {
            var types = MacBoard.Types();
            if (MacBoard.HasFiles(types)) { if (MacBoard.FilePaths().FirstOrDefault(Pix.IsImage) is { } f) img = Pix.Load(f); }
            else if (MacBoard.HasImage(types)) img = Pix.Decode(MacBoard.Image());
        }
        catch (Exception ex) { App.LogError(ex); }
        if (img == null) { _status.Text = ""; SetEmpty(Loc.T("scan.noClipImage")); return; }
        await Decode(img, Loc.T("scan.status.clipboard"), textFallback: true);
    }

    async void PickFile()
    {
        if (await Panel.Ask(() => Files.PickFile(Panel, Loc.T("scan.file.tip"), Files.Images)) is { } f && !Panel.IsClosed) ScanImageFile(f);
    }

    public void ScanImageFile(string path)
    {
        var img = Pix.Load(path);
        if (img == null) { _status.Text = Loc.T("scan.badFile"); return; }
        _ = Decode(img, Path.GetFileName(path), textFallback: true);
    }

    /// <summary>QR codes first; with <paramref name="textFallback"/> an image without a code is read as text instead.</summary>
    async Task Decode(Pix img, string where, bool textFallback, bool quietIfNone = false)
    {
        int run = ++_run;
        _status.Text = Loc.T("scan.working");
        List<QrService.Result> found;
        try { found = await Task.Run(() => QrService.Decode(img.Bgra, img.Width, img.Height)); }
        catch (Exception ex) { App.LogError(ex); found = new(); }
        if (Panel.IsClosed || run != _run) return;
        if (found.Count == 0)
        {
            if (textFallback) { await Ocr(img, run); return; }
            _status.Text = quietIfNone ? Loc.T("scan.hint") : Loc.F("scan.none", where);
            SetEmpty();
            return;
        }
        _results.Children.Clear();
        _status.Text = Loc.F(found.Count == 1 ? "scan.found.one" : "scan.found", found.Count, where);
        foreach (var r in found) _results.Children.Add(ResultCard(r));
    }

    Control ResultCard(QrService.Result r)
    {
        var sp = new StackPanel();
        var tag = new Border { Background = Ui.B("AccentSoft"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 3), Child = Ui.Text(Loc.T("scan.kind." + r.Type.ToString().ToLowerInvariant()), 11.5, Ui.B("Lavender"), FontWeight.SemiBold) };
        var head = Ui.Row(8, tag, Ui.Text(r.Format, 11, Ui.B("TextFaint")));
        head.Margin = new Thickness(0, 0, 0, 8);
        sp.Children.Add(head);
        var buttons = Ui.Row(8);
        buttons.Margin = new Thickness(0, 8, 0, 0);

        if (r.Type == QrService.Kind.Wifi)
        {
            sp.Children.Add(Field(Loc.T("scan.wifi.name"), r.WifiName));
            if (r.WifiPassword.Length > 0)
            {
                sp.Children.Add(Field(Loc.T("scan.wifi.password"), r.WifiPassword));
                buttons.Children.Add(Ui.Button(Loc.T("scan.wifi.copyPassword"), () => AppRef.CopyText(r.WifiPassword), Ui.GCopy, accent: true));
            }
            buttons.Children.Add(Ui.Button(Loc.T("scan.copyRaw"), () => AppRef.CopyText(r.Raw), Ui.GCopy));
        }
        else
        {
            var txt = Ui.ReadOnly(r.Raw);
            txt.MaxHeight = 90;
            if (r.Type == QrService.Kind.Link) txt.Foreground = Ui.B("Lavender");
            sp.Children.Add(txt);
            // show where the link really goes before opening it
            if (r.Type == QrService.Kind.Link && Uri.TryCreate(r.OpenTarget, UriKind.Absolute, out var u))
            {
                var host = Ui.Text(Loc.F("scan.linkHost", u.Host), 12, Ui.B("TextDim"));
                host.Margin = new Thickness(0, 6, 0, 0);
                sp.Children.Add(host);
            }
            if (r.OpenTarget != null) buttons.Children.Add(Ui.Button(Loc.T("common.open"), () => { Files.OpenUrl(r.OpenTarget); AppRef.ClosePanel(); }, Ui.GOpen, accent: true));
            buttons.Children.Add(Ui.Button(Loc.T("common.copy"), () => AppRef.CopyText(r.Raw), Ui.GCopy, accent: r.OpenTarget == null));
        }
        sp.Children.Add(buttons);
        var card = Ui.Card(sp, 10, new Thickness(12, 10));
        card.Margin = new Thickness(0, 0, 0, 8);
        Ui.FadeIn(card);
        return card;
    }

    static Control Field(string label, string value)
    {
        var g = Ui.Cols("70,*", Ui.Text(label, 11.5, Ui.B("TextDim")), Ui.ReadOnly(value));
        g.Margin = new Thickness(0, 2);
        return g;
    }

    async Task Ocr(Pix img, int run)
    {
        _status.Text = Loc.T("scan.reading");
        string text;
        try { text = await OcrService.Read(img); }
        catch (Exception ex) { App.LogError(ex); text = null; }
        if (Panel.IsClosed || run != _run) return;
        bool noTurkish = OcrService.TurkishMissing();
        if (string.IsNullOrWhiteSpace(text))
        {
            _status.Text = "";
            SetEmpty(Loc.T(text == null ? "scan.ocr.unavailable" : "scan.ocr.none"));
            return;
        }
        // the point of reading text is to copy it: put it on the clipboard at once (it enters the history too)
        AppRef.Store.SetTextQuiet(text);
        AppRef.Store.AddExternal(text);
        _status.Text = Loc.T("scan.ocr.copied");
        Panel.Toast(Loc.T("common.copied"));
        _results.Children.Clear();
        var box = new TextBox { Text = text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 90, MaxHeight = 230, VerticalContentAlignment = VerticalAlignment.Top };
        var head = Ui.Text(Loc.T("scan.ocr.title"), 12, Ui.B("Lavender"), FontWeight.SemiBold);
        head.Margin = new Thickness(0, 0, 0, 8);
        var copy = Ui.Button(Loc.T("common.copy"), () => AppRef.CopyText(box.Text), Ui.GCopy, accent: true);
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        copy.Margin = new Thickness(0, 8, 0, 0);
        _results.Children.Add(Ui.Card(new StackPanel { Children = { head, box, copy } }, 10, new Thickness(12, 10)));
        if (!noTurkish) return;
        var note = Ui.Wrapped(Loc.T("scan.ocr.tr.missing"), 11.5, Ui.B("TextFaint"));
        note.Margin = new Thickness(2, 8, 2, 0);
        _results.Children.Add(note);
    }

    public override bool AcceptsDrop(IDataTransfer d) => !AppRef.ShelfDragging && HasFiles(d);
    public override void Dropped(IDataTransfer d) { if (DroppedFiles(d).FirstOrDefault(Pix.IsImage) is { } p) { ShowMode(0); ScanImageFile(p); } else { ShowMode(0); _status.Text = Loc.T("scan.badFile"); } }

    // ---------- create ----------

    Image _qr;
    TextBox _qrText, _ssid, _pass;
    int _createKind;
    Pix _qrPix;
    DispatcherTimer _qrTimer;

    Control BuildCreate()
    {
        // text / link: prefilled with the latest text on the clipboard
        var latest = AppRef.Store.Items.FirstOrDefault(i => i.Kind is ClipKind.Link or ClipKind.Text && i.ExpiresAt == null)?.Text ?? "";
        if (latest.Length > 1000) latest = latest[..1000];
        var (tbox, tb) = Ui.Input(latest, Loc.T("scan.create.placeholder"), 86);
        tb.AcceptsReturn = true; tb.TextWrapping = TextWrapping.Wrap; tb.VerticalContentAlignment = VerticalAlignment.Top; tb.Margin = new Thickness(10, 7); tb.MaxHeight = 150;
        _qrText = tb;
        static TextBlock Label(string s, double top = 0) { var l = Ui.Text(s, 11.5, Ui.B("TextDim")); l.Margin = new Thickness(0, top, 0, 6); return l; }
        var hint = Ui.Wrapped(Loc.T("scan.create.hint"), 11, Ui.B("TextFaint"));
        hint.Margin = new Thickness(0, 8, 0, 0);
        var textForm = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { Label(Loc.T("scan.create.label")), tbox, hint } };
        // Wi-Fi
        var (sbox, sb) = Ui.Input(""); _ssid = sb;
        var (pbox, pb) = Ui.Input(""); _pass = pb;
        var wifiForm = new StackPanel { Margin = new Thickness(0, 10, 0, 0), IsVisible = false, Children = { Label(Loc.T("scan.wifi.name")), sbox, Label(Loc.T("scan.wifi.password"), 8), pbox } };
        foreach (var b in new[] { tb, sb, pb }) b.TextChanged += (_, _) => Regenerate();
        var left = new StackPanel
        {
            Margin = new Thickness(0, 0, 12, 0),
            Children = { Ui.Segmented(new[] { Loc.T("scan.create.text"), Loc.T("scan.create.wifi") }, 0, i => { _createKind = i; textForm.IsVisible = i == 0; wifiForm.IsVisible = i == 1; Regenerate(); }), textForm, wifiForm },
        };

        _qr = new Image { Width = 124, Height = 124, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(_qr, BitmapInterpolationMode.None);
        var frame = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(6), Child = _qr, HorizontalAlignment = HorizontalAlignment.Center };
        var copy = Ui.Button(Loc.T("scan.create.copy"), CopyQr, Ui.GCopy, accent: true);
        copy.Margin = new Thickness(0, 10, 0, 0);
        var save = Ui.Button(Loc.T("scan.create.save"), SaveQr, Ui.GSave);
        save.Margin = new Thickness(0, 6, 0, 0);
        var root = Ui.Cols("*,Auto", left, new StackPanel { Width = 136, Children = { frame, copy, save } });
        root.Margin = new Thickness(16, 12);
        Regenerate();
        return root;
    }

    string Payload() => _createKind == 1 ? string.IsNullOrEmpty(_ssid.Text) ? "" : QrService.WifiPayload(_ssid.Text, _pass.Text, "WPA") : _qrText.Text?.Trim() ?? "";

    static Pix MakeQr(string text, int size) { var (px, w, h) = QrService.CreatePixels(text, size); return new Pix(px, w, h); }

    void Regenerate()
    {
        if (_qrTimer == null)
        {
            _qrTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _qrTimer.Tick += (_, _) =>
            {
                _qrTimer.Stop();
                var p = Payload();
                try { _qrPix = p.Length == 0 ? null : MakeQr(p, 360); } catch { _qrPix = null; }
                _qr.Source = _qrPix?.ToBitmap();
            };
        }
        _qrTimer.Stop();
        _qrTimer.Start();
    }

    void CopyQr() { if (_qrPix != null) Panel.Toast(Loc.T(AppRef.Store.SetImageQuiet(_qrPix) ? "common.copied" : "clip.copyFailed")); }

    async void SaveQr()
    {
        if (_qrPix == null) return;
        var payload = Payload();
        var to = await Panel.Ask(() => Files.SavePng(Panel, "QR.png"));
        try { if (to != null) File.WriteAllBytes(to, MakeQr(payload, 1024).Png()); }
        catch (Exception ex) { App.LogError(ex); Panel.Toast(Loc.T("mac.saveFailed")); }
    }

    public override void Closed() { _qrTimer?.Stop(); _qrPix = null; PreCapture = null; }
}
