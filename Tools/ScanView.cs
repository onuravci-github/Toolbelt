using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Toolbelt;

/// <summary>Scan: QR codes on the screen, in an area, in a file or on the clipboard; text from an area (OCR); and creating a QR.</summary>
public sealed class ScanView : ToolView
{
    public override string Key => "scan";
    public override string Title => Loc.T("tool.scan");
    public override string IconData => Icons.Scan;

    /// <summary>A capture of the screen taken just before the window opened (for "scan on open").</summary>
    public BitmapSource PreCapture;

    Grid _modeHost;
    UIElement _readUi, _createUi;
    StackPanel _results;
    TextBlock _status;
    int _busy;

    static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".jfif" };

    Border _seg;

    /// <summary>Read / Create sits next to the title, so the body keeps all its room.</summary>
    public override UIElement HeaderExtras()
    {
        _seg = Ui.Segmented(new[] { Loc.T("scan.back"), Loc.T("scan.create") }, 0, i => ShowMode(i));
        return _seg;
    }

    public override UIElement Body()
    {
        _modeHost = new Grid();
        _readUi = BuildRead();
        _modeHost.Children.Add(_readUi);
        return _modeHost;
    }

    void ShowMode(int i)
    {
        _modeHost.Children.Clear();
        if (i == 0) _modeHost.Children.Add(_readUi);
        else _modeHost.Children.Add(_createUi ??= BuildCreate());
    }

    // ---------- read: one smart action ----------

    UIElement BuildRead()
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());

        // [ Select area ]  screen · clipboard · file
        var bar = new DockPanel { Margin = new Thickness(16, 12, 14, 4), LastChildFill = true };
        var small = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
        small.Children.Add(SmallAction(Icons.Scan, Loc.T("scan.screen.tip"), () => _ = ScanScreen()));
        small.Children.Add(SmallAction(Icons.Clipboard, Loc.T("scan.clipboard.tip"), () => _ = ScanClipboard()));
        small.Children.Add(SmallAction(Icons.Shelf, Loc.T("scan.file.tip"), PickFile));
        DockPanel.SetDock(small, Dock.Right);
        bar.Children.Add(small);
        var area = Ui.Button(Loc.T("scan.area"), () => _ = ScanArea(), null, accent: true, tip: Loc.T("scan.area.tip"), height: 30);
        ((StackPanel)area.Child).Children.Insert(0, new Border { Child = Ui.Icon(Icons.Area, 14, Brushes.White, 2), Margin = new Thickness(0, 0, 7, 0) });
        bar.Children.Add(area);
        g.Children.Add(bar);

        _status = Ui.Text("", 11.5, Ui.B("TextFaint"));
        _status.Margin = new Thickness(18, 4, 18, 6);
        _status.TextWrapping = TextWrapping.Wrap;
        Grid.SetRow(_status, 1);
        g.Children.Add(_status);

        _results = new StackPanel { Margin = new Thickness(16, 0, 10, 12) };
        var sv = new ScrollViewer { Content = _results, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0) };
        Grid.SetRow(sv, 2);
        g.Children.Add(sv);
        SetEmpty();
        return g;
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
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 14) };
        sp.Children.Add(Ui.Icon(Icons.Qr, 34, Ui.B("Line2"), 1.4));
        sp.Children.Add(new TextBlock
        {
            Text = text ?? Loc.T("scan.empty"), FontFamily = Ui.Font, FontSize = 12, Foreground = Ui.B("TextFaint"),
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 270, Margin = new Thickness(0, 10, 0, 0),
        });
        _results.Children.Add(sp);
    }

    public override void Shown()
    {
        if (PreCapture != null)
        {
            var img = PreCapture;
            PreCapture = null;
            _ = Decode(img, Loc.T("scan.status.screen"), textFallback: false, quietIfNone: true);
        }
        else _status.Text = Loc.T("scan.hint");
    }

    async Task ScanScreen()
    {
        var img = await Panel.WhileHidden(() => Task.FromResult(ScreenPick.CaptureMonitorAtCursor()));
        await Decode(img, Loc.T("scan.status.screen"), textFallback: false);
    }

    async Task ScanArea()
    {
        var r = await Panel.WhileHidden(() => ScreenPick.SelectRegion(Loc.T("scan.pick.qr")));
        if (r == null) return;
        await Decode(r.Image, Loc.T("scan.status.area"), textFallback: true);
    }

    async Task ScanClipboard()
    {
        BitmapSource img = null;
        try
        {
            if (Clipboard.ContainsImage()) { img = Clipboard.GetImage(); img?.Freeze(); }
            else if (Clipboard.ContainsFileDropList())
            {
                var f = Clipboard.GetFileDropList().Cast<string>().FirstOrDefault(IsImageFile);
                if (f != null) img = LoadFile(f);
            }
        }
        catch (Exception ex) { App.LogError(ex); }
        if (img == null) { _status.Text = ""; SetEmpty(Loc.T("scan.noClipImage")); return; }
        await Decode(img, Loc.T("scan.status.clipboard"), textFallback: true);
    }

    void PickFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("scan.filter") + "|*" + string.Join(";*", ImageExt) };
        Panel.KeepOpen++;
        bool ok;
        try { ok = dlg.ShowDialog(Panel) == true; }
        finally { Panel.KeepOpen--; }
        if (ok) ScanImageFile(dlg.FileName);
    }

    public void ScanImageFile(string path)
    {
        var img = LoadFile(path);
        if (img == null) { _status.Text = Loc.T("scan.badFile"); return; }
        _ = Decode(img, Path.GetFileName(path), textFallback: true);
    }

    static bool IsImageFile(string f) => ImageExt.Contains(Path.GetExtension(f).ToLowerInvariant());

    static BitmapSource LoadFile(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var d = BitmapDecoder.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var f = d.Frames[0];
            f.Freeze();
            return f;
        }
        catch { return null; }
    }

    /// <summary>QR codes first; with <paramref name="textFallback"/> an image without a code is read as text instead.</summary>
    async Task Decode(BitmapSource img, string where, bool textFallback, bool quietIfNone = false)
    {
        _busy++;
        _status.Text = Loc.T("scan.working");
        List<QrService.Result> found;
        try { found = await Task.Run(() => QrService.Decode(img)); }
        catch (Exception ex) { App.LogError(ex); found = new(); }
        finally { _busy--; }
        if (Panel == null || !Panel.IsLoaded) return;
        if (found.Count == 0)
        {
            if (textFallback) { await Ocr(img); return; }
            _status.Text = quietIfNone ? Loc.T("scan.hint") : Loc.F("scan.none", where);
            SetEmpty();
            return;
        }
        _results.Children.Clear();
        _status.Text = Loc.F(found.Count == 1 ? "scan.found.one" : "scan.found", found.Count, where);
        foreach (var r in found)
        {
            var card = ResultCard(r);
            _results.Children.Add(card);
            Ui.FadeIn(card);
        }
    }

    UIElement ResultCard(QrService.Result r)
    {
        var sp = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        string kind = Loc.T("scan.kind." + r.Type.ToString().ToLowerInvariant());
        var tag = new Border { Background = Ui.B("AccentSoft"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 3), Child = Ui.Text(kind, 11.5, Ui.B("Lavender"), FontWeights.SemiBold) };
        head.Children.Add(tag);
        var fmt = Ui.Text(r.Format, 11, Ui.B("TextFaint"));
        fmt.Margin = new Thickness(8, 0, 0, 0);
        head.Children.Add(fmt);
        sp.Children.Add(head);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Btn(Border b) { b.Margin = new Thickness(0, 0, 8, 0); buttons.Children.Add(b); }

        if (r.Type == QrService.Kind.Wifi)
        {
            sp.Children.Add(Field(Loc.T("scan.wifi.name"), r.WifiName));
            if (r.WifiPassword.Length > 0) sp.Children.Add(Field(Loc.T("scan.wifi.password"), r.WifiPassword));
            if (r.WifiPassword.Length > 0) Btn(Ui.Button(Loc.T("scan.wifi.copyPassword"), () => AppRef.CopyText(r.WifiPassword), Ui.GCopy, accent: true));
            Btn(Ui.Button(Loc.T("scan.copyRaw"), () => AppRef.CopyText(r.Raw), Ui.GCopy));
        }
        else
        {
            var txt = new TextBox
            {
                Text = r.Raw, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 13, MaxHeight = 90,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            if (r.Type == QrService.Kind.Link) txt.Foreground = Ui.B("Lavender");
            sp.Children.Add(txt);
            if (r.Type == QrService.Kind.Link)
            {
                // show where the link really goes before opening it
                if (Uri.TryCreate(r.OpenTarget, UriKind.Absolute, out var u))
                {
                    var host = Ui.Text(Loc.F("scan.linkHost", u.Host), 12, Ui.B("TextDim"));
                    host.Margin = new Thickness(0, 6, 0, 0);
                    sp.Children.Add(host);
                }
            }
            if (r.OpenTarget != null) Btn(Ui.Button(Loc.T("common.open"), () => { Notice.Open(r.OpenTarget); AppRef.ClosePanel(); }, Ui.GOpen, accent: true));
            Btn(Ui.Button(Loc.T("common.copy"), () => AppRef.CopyText(r.Raw), Ui.GCopy, accent: r.OpenTarget == null));
        }
        sp.Children.Add(buttons);
        var card = Ui.Card(sp, 10, new Thickness(12, 10, 12, 10));
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }

    static UIElement Field(string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(Ui.Text(label, 11.5, Ui.B("TextDim")));
        var v = new TextBox { Text = value, IsReadOnly = true, FontSize = 13 };
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        return g;
    }

    async Task Ocr(BitmapSource img)
    {
        _status.Text = Loc.T("scan.reading");
        string text;
        try { text = await OcrService.Read(img); }
        catch (Exception ex) { App.LogError(ex); text = null; }
        if (Panel == null || !Panel.IsLoaded) return;
        _results.Children.Clear();
        bool trMissing = OcrService.TurkishMissing();
        if (text == null) { _status.Text = Loc.T("scan.ocr.unavailable"); SetEmpty(Loc.T("scan.ocr.unavailable")); if (trMissing) _results.Children.Add(TurkishNote()); return; }
        if (text.Trim().Length == 0) { _status.Text = Loc.T("scan.ocr.none"); SetEmpty(Loc.T("scan.ocr.none")); if (trMissing) _results.Children.Add(TurkishNote()); return; }
        // the point of reading text is to copy it: put it on the clipboard at once (it enters the history too)
        try { Clipboard.SetText(text); } catch { }
        _status.Text = Loc.T("scan.ocr.copied");
        Panel.Toast(Loc.T("common.copied"));
        var box = new TextBox
        {
            Text = text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, FontSize = 13, MinHeight = 90, MaxHeight = 230,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
        };
        var head = Ui.Text(Loc.T("scan.ocr.title"), 12, Ui.B("Lavender"), FontWeights.SemiBold);
        head.Margin = new Thickness(0, 0, 0, 8);
        var copy = Ui.Button(Loc.T("common.copy"), () => AppRef.CopyText(box.Text), Ui.GCopy, accent: true);
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        copy.Margin = new Thickness(0, 8, 0, 0);
        var card = Ui.Card(new StackPanel { Children = { head, box, copy } }, 10, new Thickness(12, 10, 12, 10));
        _results.Children.Add(card);
        Ui.FadeIn(card);
        if (trMissing) _results.Children.Add(TurkishNote());
    }

    /// <summary>
    /// Under the text, when Turkish is wanted but Windows has no Turkish recognizer (ç ğ ı İ ö ş ü come out wrong):
    /// a calm note with "Install", which adds Windows' Turkish OCR pack (one UAC prompt).
    /// </summary>
    UIElement TurkishNote()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Glyph(Ui.GInfo, 13, Ui.B("Lavender"));
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 9, 0);
        g.Children.Add(icon);
        var msg = new TextBlock { Text = Loc.T("scan.ocr.tr.missing"), FontFamily = Ui.Font, FontSize = 11.5, Foreground = Ui.B("TextDim"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(msg, 1);
        g.Children.Add(msg);
        Border install = null;
        install = Ui.Button(Loc.T("scan.ocr.tr.install"), async () =>
        {
            install.Visibility = Visibility.Collapsed;
            msg.Text = Loc.T("scan.ocr.tr.installing");
            var panel = Panel;
            panel.KeepOpen++; // the UAC prompt takes the focus: the window must not close
            int r;
            try { r = await Task.Run(OcrService.InstallTurkish); }
            finally { panel.KeepOpen--; }
            if (!panel.IsLoaded) return;
            if (r == 2) { msg.Text = Loc.T("scan.ocr.tr.missing"); install.Visibility = Visibility.Visible; return; }
            msg.Text = Loc.T(r != 0 ? "scan.ocr.tr.failed" : OcrService.TurkishMissing() ? "scan.ocr.tr.restart" : "scan.ocr.tr.done");
            msg.Foreground = r != 0 ? Ui.B("Danger") : Ui.B("Ok");
        }, null, height: 26);
        install.Margin = new Thickness(10, 0, 0, 0);
        install.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(install, 2);
        g.Children.Add(install);
        var note = new Border
        {
            Child = g, Background = Ui.B("Bg0"), BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 8, 8, 8), Margin = new Thickness(0, 8, 0, 8),
        };
        Ui.FadeIn(note);
        return note;
    }

    public override bool AcceptsDrop(IDataObject d) =>
        d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] f && f.Any(IsImageFile)
        || d.GetDataPresent(DataFormats.Bitmap);

    public override void Dropped(IDataObject d)
    {
        if (d.GetData(DataFormats.FileDrop) is string[] f && f.FirstOrDefault(IsImageFile) is string p) { ShowMode(0); ScanImageFile(p); }
        else if (d.GetData(DataFormats.Bitmap) is BitmapSource b) { ShowMode(0); _ = Decode(b, Loc.T("scan.status.dropped"), textFallback: true); }
    }

    // ---------- create ----------

    Image _qr;
    TextBox _qrText, _ssid, _pass;
    int _createKind;
    BitmapSource _qrBmp;
    DispatcherTimer _qrTimer;
    StackPanel _textForm, _wifiForm;

    UIElement BuildCreate()
    {
        var root = new Grid { Margin = new Thickness(16, 0, 16, 12) };
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(Ui.Segmented(new[] { Loc.T("scan.create.text"), Loc.T("scan.create.wifi") }, 0, i =>
        {
            _createKind = i;
            _textForm.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            _wifiForm.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
            Regenerate();
        }));

        // text / link: prefilled with the latest text on the clipboard
        var latest = AppRef.Store.Items.FirstOrDefault(i => i.Kind is ClipKind.Link or ClipKind.Text && i.ExpiresAt == null)?.Text ?? "";
        if (latest.Length > 1000) latest = latest[..1000];
        _textForm = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var lbl = Ui.Text(Loc.T("scan.create.label"), 11.5, Ui.B("TextDim"));
        lbl.Margin = new Thickness(0, 0, 0, 6);
        _textForm.Children.Add(lbl);
        var (tbox, tb) = Ui.Input(latest, Loc.T("scan.create.placeholder"), 86);
        tb.AcceptsReturn = true; tb.TextWrapping = TextWrapping.Wrap; tb.VerticalContentAlignment = VerticalAlignment.Top;
        tb.Margin = new Thickness(10, 7, 10, 7);
        tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        tb.MaxHeight = 150;
        _qrText = tb;
        tb.TextChanged += (_, _) => Regenerate();
        _textForm.Children.Add(tbox);
        var hint = new TextBlock { Text = Loc.T("scan.create.hint"), FontFamily = Ui.Font, FontSize = 11, Foreground = Ui.B("TextFaint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        _textForm.Children.Add(hint);
        left.Children.Add(_textForm);

        // Wi-Fi
        _wifiForm = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        var l1 = Ui.Text(Loc.T("scan.wifi.name"), 11.5, Ui.B("TextDim")); l1.Margin = new Thickness(0, 0, 0, 6);
        var (sbox, sb) = Ui.Input("", "");
        _ssid = sb; sb.TextChanged += (_, _) => Regenerate();
        var l2 = Ui.Text(Loc.T("scan.wifi.password"), 11.5, Ui.B("TextDim")); l2.Margin = new Thickness(0, 8, 0, 5);
        var (pbox, pb) = Ui.Input("", "");
        _pass = pb; pb.TextChanged += (_, _) => Regenerate();
        _wifiForm.Children.Add(l1); _wifiForm.Children.Add(sbox); _wifiForm.Children.Add(l2); _wifiForm.Children.Add(pbox);
        left.Children.Add(_wifiForm);
        root.Children.Add(left);

        // preview
        var right = new StackPanel { Width = 136 };
        _qr = new Image { Width = 124, Height = 124, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(_qr, BitmapScalingMode.NearestNeighbor);
        var frame = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(6), Child = _qr, HorizontalAlignment = HorizontalAlignment.Center };
        right.Children.Add(frame);
        var copy = Ui.Button(Loc.T("scan.create.copy"), CopyQr, Ui.GCopy, accent: true);
        copy.Margin = new Thickness(0, 10, 0, 0);
        var save = Ui.Button(Loc.T("scan.create.save"), SaveQr, Ui.GSave);
        save.Margin = new Thickness(0, 6, 0, 0);
        right.Children.Add(copy);
        right.Children.Add(save);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);

        Regenerate();
        return root;
    }

    string Payload() => _createKind == 1
        ? (_ssid.Text.Length == 0 ? "" : QrService.WifiPayload(_ssid.Text, _pass.Text, "WPA"))
        : _qrText.Text.Trim();

    void Regenerate()
    {
        _qrTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) =>
        {
            _qrTimer.Stop();
            var p = Payload();
            try { _qrBmp = p.Length == 0 ? null : QrService.Create(p, 360); }
            catch { _qrBmp = null; }
            _qr.Source = _qrBmp;
            _qr.Opacity = _qrBmp == null ? 0 : 1;
        }, Panel.Dispatcher);
        _qrTimer.Stop();
        _qrTimer.Start();
    }

    void CopyQr()
    {
        if (_qrBmp == null) return;
        AppRef.Store.SetImageQuiet(_qrBmp);
        Panel.Toast(Loc.T("common.copied"));
    }

    void SaveQr()
    {
        if (_qrBmp == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "QR.png", Filter = "PNG|*.png" };
        Panel.KeepOpen++;
        try
        {
            if (dlg.ShowDialog(Panel) != true) return;
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(QrService.Create(Payload(), 1024)));
            using var fs = File.Create(dlg.FileName);
            enc.Save(fs);
        }
        catch (Exception ex) { App.LogError(ex); }
        finally { Panel.KeepOpen--; }
    }

    public override void Closed() { _qrTimer?.Stop(); _qrBmp = null; PreCapture = null; }
}
