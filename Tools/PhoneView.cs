using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Toolbelt;

/// <summary>Phone: a QR code opens a page on the phone; files and text go both ways over the home network (<see cref="PhoneServer"/>).
/// An Android phone's screen can be shown next to it and used with the mouse (<see cref="PhoneLink"/>), and the page can use this
/// computer from the phone (<see cref="RemoteControl"/>).</summary>
public sealed class PhoneView : ToolView
{
    public override string Key => "phone";
    public override string Title => Loc.T("tool.phone");
    public override string IconData => Icons.Phone;
    /// <summary>The page lives as long as the window: clicking elsewhere must not cut a transfer.</summary>
    public override bool StaysOpen => true;

    PhoneServer _server;
    List<IPAddress> _addresses = new();
    int _address;
    PhoneLink _link;
    RemoteControl _remote;
    RemotePill _pill;
    PhoneLink.Step _painted;
    DispatcherTimer _follow;
    (Int32Rect Panel, Int32Rect Phone) _placed;
    TextBlock _percent;
    StackPanel _top, _out, _in, _there;
    TextBlock _status;
    Border _textButton;
    readonly HashSet<string> _taken = new();
    /// <summary>Files on their way straight to the connected phone: null = going, true = there, false = failed.</summary>
    readonly Dictionary<string, bool?> _sent = new();
    readonly Dictionary<PhoneServer.Incoming, (TextBlock Side, Border Bar, Border Row)> _coming = new();

    public override UIElement Body()
    {
        var sp = new StackPanel { Margin = new Thickness(16, 14, 14, 14) };
        _top = new StackPanel();
        sp.Children.Add(_top);

        sp.Children.Add(Section(Loc.T("phone.to")));
        var add = new WrapPanel();
        void Add(Border b) { b.Margin = new Thickness(0, 0, 6, 6); add.Children.Add(b); }
        Add(Ui.Button(Loc.T("phone.pick"), Pick, Ui.GAdd));
        if (AppRef.Shelf.Any(File.Exists)) Add(Ui.Button(Loc.T("phone.shelf"), () => Offer(AppRef.Shelf), Ui.GFiles));
        Add(_textButton = Ui.Button(Loc.T("phone.clipText"), OfferText, Ui.GCopy));
        sp.Children.Add(add);
        _out = new StackPanel();
        sp.Children.Add(_out);

        sp.Children.Add(Section(Loc.T("phone.from")));
        _in = new StackPanel();
        sp.Children.Add(_in);
        _there = new StackPanel();
        sp.Children.Add(_there);
        Start();
        PaintOut();
        PaintNone();
        return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0), Focusable = false };
    }

    static TextBlock Section(string t) { var b = Ui.Text(t, 12, Ui.B("Lavender"), FontWeights.SemiBold); b.Margin = new Thickness(0, 14, 0, 7); return b; }
    static TextBlock Small(string t, string brush = "TextDim") => new() { Text = t, FontFamily = Ui.Font, FontSize = 11.5, Foreground = Ui.B(brush), TextWrapping = TextWrapping.Wrap };

    public override UIElement Footer()
    {
        var d = new DockPanel { LastChildFill = true };
        var folder = Ui.Button(Loc.T("phone.folder"), () => { try { Directory.CreateDirectory(Files.PhoneFolder); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Files.PhoneFolder}\"") { UseShellExecute = true }); } catch (Exception ex) { App.LogError(ex); } }, Ui.GFolder, height: 26);
        DockPanel.SetDock(folder, Dock.Right);
        d.Children.Add(folder);
        d.Children.Add(Ui.Text(Loc.T("phone.while"), 11.5, Ui.B("TextFaint")));
        return d;
    }

    // ---------- the page ----------

    void Start()
    {
        _addresses = PhoneServer.TestAddress != null ? new() { PhoneServer.TestAddress } : PhoneServer.Addresses();
        if (_addresses.Count > 0 && _server == null)
        {
            var remote = new RemoteControl();
            remote.Changed += () => On(() => { if (_remote == remote) RemoteChanged(); });
            var s = new PhoneServer(Files.PhoneFolder) { Remote = remote.Serve, RemoteCode = remote.Code };
            s.Opened += () => On(() => { _status.Text = Loc.T("phone.connected"); _status.Foreground = Ui.B("Ok"); });
            s.FileChanged += f => On(() => Coming(f));
            s.Taken += o => On(() => { _taken.Add(o.Id); PaintOut(); });
            s.TextReceived += t => On(() => TextCame(t));
            try { s.Start(PhoneServer.TestAddress != null ? IPAddress.Loopback : null); (_server, _remote) = (s, remote); }
            catch (Exception ex) { App.LogError(ex); s.Dispose(); remote.Dispose(); }
        }
        PaintTop();
    }

    void On(Action a) => AppRef.Dispatcher.BeginInvoke(() => { if (_server != null) a(); });

    void PaintTop()
    {
        _top.Children.Clear();
        if (_remote?.Now == RemoteControl.Step.Asking) { PaintAsk(); return; }
        if (_link != null && _link.Now is not (PhoneLink.Step.Off or PhoneLink.Step.Failed)) { PaintLink(); return; }
        if (_server == null)
        {
            _top.Children.Add(Small(Loc.T("phone.noNetwork"), "Text"));
            var again = Ui.Button(Loc.T("phone.again"), Start, Ui.GRefresh);
            again.HorizontalAlignment = HorizontalAlignment.Left;
            again.Margin = new Thickness(0, 8, 0, 0);
            _top.Children.Add(again);
            return;
        }
        var url = _server.Url(_addresses[_address]);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var qr = new Image { Source = QrService.Create(url, 280), Width = 140, Height = 140 };
        RenderOptions.SetBitmapScalingMode(qr, BitmapScalingMode.HighQuality);
        g.Children.Add(new Border { Child = qr, Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(5), VerticalAlignment = VerticalAlignment.Top });
        var right = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var big = Ui.Text(Loc.T("phone.scan"), 14, Ui.B("Text"), FontWeights.SemiBold);
        big.TextWrapping = TextWrapping.Wrap;
        right.Children.Add(big);
        var how = Small(Loc.T("phone.how"));
        how.Margin = new Thickness(0, 5, 0, 9);
        right.Children.Add(how);
        var also = Small(Loc.T("remote.also"), "Lavender");
        also.Margin = new Thickness(0, 0, 0, 9);
        right.Children.Add(also);
        var copy = Ui.Button(Loc.T("phone.copyLink"), () => AppRef.CopyText(url), Ui.GLink, height: 26);
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        right.Children.Add(copy);
        if (_addresses.Count > 1)
        {
            // several networks: the right one is the one the phone is in
            var which = Ui.Dropdown(_addresses.Select(a => a.ToString()).ToArray(), _address, i => { _address = i; PaintTop(); }, 120);
            which.HorizontalAlignment = HorizontalAlignment.Left;
            which.Margin = new Thickness(0, 6, 0, 0);
            which.ToolTip = Loc.T("phone.network");
            right.Children.Add(which);
        }
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        _top.Children.Add(g);
        var was = _status;
        _status = Small(was?.Text ?? Loc.T("phone.help"), "TextFaint");
        if (was != null) _status.Foreground = was.Foreground;
        _status.Margin = new Thickness(0, 10, 0, 0);
        _top.Children.Add(_status);
        PaintOffer();
    }

    // ---------- this computer on the phone ----------

    /// <summary>The phone wants to use this computer: nothing happens before "Allow".</summary>
    void PaintAsk()
    {
        var sp = new StackPanel();
        var head = Ui.Text(Loc.F("remote.ask", Who), 14, Ui.B("Text"), FontWeights.SemiBold);
        head.TextWrapping = TextWrapping.Wrap;
        sp.Children.Add(head);
        var about = Small(Loc.T("remote.ask.about"));
        about.Margin = new Thickness(0, 4, 0, 11);
        sp.Children.Add(about);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Button(Loc.T("remote.allow"), () => _remote?.Answer(true), Ui.GCheck, accent: true, height: 32));
        var no = Ui.Button(Loc.T("remote.deny"), () => _remote?.Answer(false), height: 32);
        no.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(no);
        sp.Children.Add(row);
        _top.Children.Add(Ui.Card(sp, padding: new Thickness(14, 12, 14, 13)));
    }

    string Who => _remote?.Who is { Length: > 0 } w ? w : Loc.T("remote.phone");

    /// <summary>While the phone uses the computer this window makes room, and a small bar says so and can end it.</summary>
    void RemoteChanged()
    {
        var now = _remote.Now;
        if (now is RemoteControl.Step.On or RemoteControl.Step.Away)
        {
            if (_pill == null)
            {
                _pill = new RemotePill();
                _pill.Ended += () => _remote?.End();
                Panel.Hide();
                AppRef.Dock.HideDock();
            }
            _pill.Paint(Loc.F(now == RemoteControl.Step.On ? "remote.on" : "remote.away", Who), now == RemoteControl.Step.On);
            if (!_pill.IsVisible) _pill.Show();
            return;
        }
        if (_pill != null)
        {
            _pill.Close();
            _pill = null;
            if (_remote.LeftAlone) { AppRef.ClosePanel(); return; } // nobody came back: nothing pops up, the page is closed too
            AppRef.Dock.ShowDock(false);
            Panel.Show();
        }
        PaintTop();
    }

    // ---------- the phone's screen ----------

    /// <summary>The way in to the screen, under the page's QR code.</summary>
    void PaintOffer()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Ui.Text(Loc.T("phone.screen"), 12.5, Ui.B("Text"), FontWeights.SemiBold));
        bool failed = _link?.Now == PhoneLink.Step.Failed;
        var about = Small(Loc.T(failed ? "phone.screen.failed" : _link != null ? "phone.screen.ended" : "phone.screen.about"), failed ? "Danger" : "TextDim");
        about.Margin = new Thickness(0, 2, 0, 0);
        words.Children.Add(about);
        g.Children.Add(words);
        var open = Ui.Button(Loc.T(failed ? "phone.again" : "phone.screen.open"), OpenScreen, Ui.GScreen, accent: true);
        open.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(open, 1);
        g.Children.Add(open);
        var card = Ui.Card(g, padding: new Thickness(12, 9, 10, 10));
        card.Margin = new Thickness(0, 12, 0, 0);
        _top.Children.Add(card);
    }

    void OpenScreen()
    {
        CloseScreen();
        var l = _link = new PhoneLink();
        l.Changed += () => { if (_link == l) LinkChanged(); };
        l.Start(ratio => AppRef.Dispatcher.Invoke(() =>
        {
            var (card, mon) = Around();
            var (w, h) = Placement.PhoneSize(ratio, card, mon.Work, mon.Scale);
            var (x, y) = Placement.Beside(AppRef.S.Edge, card, w, h, mon.Work, mon.Scale);
            return (x, y, w, h);
        }));
        _painted = l.Now;
    }

    void CloseScreen()
    {
        _follow?.Stop();
        _follow = null;
        var l = _link;
        _link = null;
        l?.Dispose();
        _there?.Children.Clear();
    }

    /// <summary>The tool window without its shadow, and its monitor (physical pixels).</summary>
    (Int32Rect Card, Native.Monitor Mon) Around()
    {
        var mon = Native.MonitorOf(new System.Windows.Interop.WindowInteropHelper(Panel).Handle);
        var r = Native.WindowRect(Panel);
        int p = (int)Math.Round(PanelWindow.Pad * mon.Scale);
        return (new Int32Rect(r.X + p, r.Y + p, Math.Max(0, r.Width - 2 * p), Math.Max(0, r.Height - 2 * p)), mon);
    }

    void LinkChanged()
    {
        if (_link.Now == PhoneLink.Step.Downloading && _painted == PhoneLink.Step.Downloading && _percent != null)
        {
            _percent.Text = Loc.F("phone.link.loading", (int)(_link.Progress * 100));
            return;
        }
        _painted = _link.Now;
        PaintTop();
        if (_link.Now == PhoneLink.Step.Showing)
        {
            _placed = default;
            _follow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _follow.Tick += (_, _) => Follow();
            _follow.Start();
            PaintThere();
            foreach (var o in _server?.Offers ?? new()) if (!_taken.Contains(o.Id)) SendNow(o);
        }
        else { _follow?.Stop(); _follow = null; _there.Children.Clear(); }
        PaintOut();
    }

    /// <summary>Keeps the phone's screen beside this window: this one may move or grow, and the phone may be turned.</summary>
    void Follow()
    {
        var h = _link?.Window ?? IntPtr.Zero;
        if (h == IntPtr.Zero || Panel == null) return;
        var (card, mon) = Around();
        var phone = Native.WindowRect(h);
        if (phone.Width <= 0 || (card, phone) == _placed) return;
        var (x, y) = Placement.Beside(AppRef.S.Edge, card, phone.Width, phone.Height, mon.Work, mon.Scale);
        if (x != phone.X || y != phone.Y) Native.MoveOther(h, x, y);
        _placed = (card, new Int32Rect(x, y, phone.Width, phone.Height));
    }

    void PaintLink()
    {
        _percent = null;
        if (_link.Now == PhoneLink.Step.Showing) { PaintConnected(); return; }
        void Cancel(Panel to)
        {
            var b = Ui.Button(Loc.T("phone.link.back"), () => { CloseScreen(); PaintTop(); PaintOut(); }, height: 26);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Margin = new Thickness(0, 10, 0, 0);
            to.Children.Add(b);
        }
        if (_link.Now is PhoneLink.Step.Downloading or PhoneLink.Step.Pairing or PhoneLink.Step.Allow)
        {
            var t = Small(_link.Now switch
            {
                PhoneLink.Step.Downloading => Loc.F("phone.link.loading", (int)(_link.Progress * 100)),
                PhoneLink.Step.Pairing => Loc.T("phone.link.pairing"),
                _ => Loc.T("phone.link.allow"),
            }, "Text");
            if (_link.Now == PhoneLink.Step.Downloading) _percent = t;
            _top.Children.Add(t);
            Cancel(_top);
            return;
        }
        // the steps on the phone, with the code its "Pair device with QR code" reads
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var qr = new Image { Source = QrService.Create(_link.PairCode, 280), Width = 140, Height = 140 };
        RenderOptions.SetBitmapScalingMode(qr, BitmapScalingMode.HighQuality);
        g.Children.Add(new Border { Child = qr, Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(5), VerticalAlignment = VerticalAlignment.Top });
        var right = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        for (int i = 1; i <= 3; i++)
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            var no = Ui.Text(i.ToString(), 12.5, Ui.B("Lavender"), FontWeights.SemiBold);
            no.VerticalAlignment = VerticalAlignment.Top;
            no.Width = 16;
            line.Children.Add(no);
            line.Children.Add(Small(Loc.T("phone.link.step" + i), "Text"));
            right.Children.Add(line);
        }
        Cancel(right);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        _top.Children.Add(g);
        var hint = Small(Loc.T("phone.link.hint"), "TextFaint");
        hint.Margin = new Thickness(0, 10, 0, 0);
        _top.Children.Add(hint);
    }

    void PaintConnected()
    {
        var name = Ui.Text(Loc.F("phone.link.on", _link.Model == "" ? "Android" : _link.Model), 14, Ui.B("Text"), FontWeights.SemiBold);
        _top.Children.Add(name);
        var how = Small(Loc.T("phone.link.how"));
        how.Margin = new Thickness(0, 4, 0, 9);
        _top.Children.Add(how);
        var keys = new WrapPanel();
        void Add(string text, Action a) { var b = Ui.Button(Loc.T(text), a); b.Margin = new Thickness(0, 0, 6, 6); keys.Children.Add(b); }
        Add("phone.key.back", () => _link?.Key(4));
        Add("phone.key.home", () => _link?.Key(3));
        Add("phone.key.recent", () => _link?.Key(187));
        Add("phone.screen.close", () => { CloseScreen(); PaintTop(); PaintOut(); });
        _top.Children.Add(keys);
    }

    /// <summary>The phone's newest files; a click copies one here.</summary>
    async void PaintThere()
    {
        var l = _link;
        var files = await l.Newest(6);
        if (_link != l || !l.Connected) return;
        _there.Children.Clear();
        var head = new DockPanel { Margin = new Thickness(0, 10, 0, 5) };
        var again = Ui.IconButton(Ui.GRefresh, Loc.T("phone.there.refresh"), PaintThere, 24, 11);
        DockPanel.SetDock(again, Dock.Right);
        head.Children.Add(again);
        head.Children.Add(Small(Loc.T(files.Count > 0 ? "phone.there" : "phone.there.none")));
        _there.Children.Add(head);
        foreach (var f in files)
        {
            var (row, _) = Row(f.Path.StartsWith("/sdcard/Download/") ? Ui.GDoc : Ui.GPicture, f.Name, Small(Ui.Ago(f.Time), "TextFaint"), () => _ = l.Fetch(f, Files.PhoneFolder, i => On(() => Coming(i))), null);
            row.ToolTip = Loc.T("phone.there.get");
            _there.Children.Add(row);
        }
    }

    async void SendNow(PhoneServer.Offer o)
    {
        if (_sent.TryGetValue(o.Id, out var was) && was != false) return;
        _sent[o.Id] = null;
        PaintOut();
        _sent[o.Id] = await _link.Send(o.Path);
        PaintOut();
    }

    // ---------- to the phone ----------

    void Pick()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
        Panel.KeepOpen++;
        try { if (dlg.ShowDialog(Panel) == true) Offer(dlg.FileNames); }
        finally { Panel.KeepOpen--; }
    }

    void Offer(IEnumerable<string> paths)
    {
        if (_server == null) return;
        var l = paths.ToList();
        int n = _server.Add(l);
        PaintOut();
        if (_link?.Connected == true) foreach (var o in _server.Offers) if (!_taken.Contains(o.Id)) SendNow(o);
        if (n == 0 && l.Any(Directory.Exists)) Panel.Toast(Loc.T("phone.noFolders"));
    }

    void OfferText()
    {
        if (_server == null) return;
        if (_server.Text != "") { _server.Text = ""; PaintOut(); return; }
        string t = null;
        try { if (Clipboard.ContainsText()) t = Clipboard.GetText(); } catch (Exception ex) { App.LogError(ex); }
        if (string.IsNullOrWhiteSpace(t)) { Panel.Toast(Loc.T("phone.clipEmpty")); return; }
        _server.Text = t;
        PaintOut();
    }

    void PaintOut()
    {
        if (_out == null) return;
        _out.Children.Clear();
        if (_server == null) return;
        // with the screen open, copied text is shared anyway (and the page's code is not on show)
        _textButton.Visibility = _server.Text == "" && _link?.Connected != true ? Visibility.Visible : Visibility.Collapsed;
        if (_server.Text != "") _out.Children.Add(Row(Ui.GText, SnippetStore.OneLine(_server.Text), Small(""), null, OfferText).Row);
        foreach (var o in _server.Offers)
        {
            bool taken = _taken.Contains(o.Id), direct = _sent.TryGetValue(o.Id, out var there);
            var side = taken ? Small(Loc.T("phone.taken"), "Ok") : !direct ? Small(PhoneServer.Size(o.Size), "TextFaint")
                : there == null ? Small(Loc.T("phone.sending")) : there == true ? Small(Loc.T("phone.sent"), "Ok") : Small(Loc.T("phone.failed"), "Danger");
            _out.Children.Add(Row(Ui.GDoc, o.Name, side, null, () => { _server?.Remove(o); PaintOut(); }).Row);
        }
        if (_out.Children.Count == 0) _out.Children.Add(Small(Loc.T("phone.drop"), "TextFaint"));
    }

    // ---------- from the phone ----------

    void PaintNone() { if (_in.Children.Count == 0) _in.Children.Add(Small(Loc.T("phone.nothing"), "TextFaint")); }

    void Coming(PhoneServer.Incoming f)
    {
        if (!_coming.TryGetValue(f, out var r))
        {
            if (_coming.Count == 0) _in.Children.Clear();
            var side = Small("", "TextDim");
            var (row, bar) = Row(Ui.GDoc, f.Name, side, () => { if (f.Path != null) Files.Reveal(f.Path); }, null);
            _coming[f] = r = (side, bar, row);
            _in.Children.Insert(0, row);
        }
        double part = f.Size > 0 ? Math.Min(1, f.Done / (double)f.Size) : 1;
        r.Bar.RenderTransform = new ScaleTransform(f.Path != null || f.Failed ? 0 : part, 1);
        r.Side.Text = f.Failed ? Loc.T("phone.failed") : f.Path != null ? PhoneServer.Size(f.Size) : $"{(int)(part * 100)}%";
        r.Side.Foreground = Ui.B(f.Failed ? "Danger" : f.Path != null ? "Ok" : "TextDim");
        if (f.Path != null) r.Row.ToolTip = Loc.T("shelf.reveal");
    }

    void TextCame(string text)
    {
        bool ok = AppRef.Store.SetTextQuiet(text);
        AppRef.Store.AddExternal(text);
        Panel?.Toast(Loc.T(ok ? "phone.textCame" : "clip.copyFailed"));
    }

    /// <summary>One line of a list: symbol, name, something on the right, an optional × and a thin progress line.</summary>
    static (Border Row, Border Bar) Row(string glyph, string name, TextBlock side, Action click, Action remove)
    {
        var g = new Grid { Height = 34 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Ui.Glyph(glyph, 13));
        var t = Ui.Text(name, 12.5);
        t.ToolTip = name;
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        side.VerticalAlignment = VerticalAlignment.Center;
        side.Margin = new Thickness(8, 0, remove == null ? 10 : 4, 0);
        Grid.SetColumn(side, 2);
        g.Children.Add(side);
        if (remove != null)
        {
            var x = Ui.IconButton(Ui.GClose, Loc.T("phone.remove"), remove, 24, 9);
            x.Margin = new Thickness(0, 0, 4, 0);
            Grid.SetColumn(x, 3);
            g.Children.Add(x);
        }
        var bar = new Border { Height = 2, Background = Ui.B("Accent"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 0), RenderTransform = new ScaleTransform(0, 1) };
        Grid.SetColumnSpan(bar, 4);
        g.Children.Add(bar);
        var row = new Border { Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 4) };
        if (click != null)
        {
            row.Cursor = Cursors.Hand;
            row.MouseEnter += (_, _) => row.Background = Ui.B("CardHover");
            row.MouseLeave += (_, _) => row.Background = Ui.B("Card");
            row.MouseLeftButtonUp += (_, e) => { if (!e.Handled) click(); };
        }
        return (row, bar);
    }

    public override bool AcceptsDrop(IDataObject d) => _server != null && d.GetDataPresent(DataFormats.FileDrop);
    public override void Dropped(IDataObject d) { if (d.GetData(DataFormats.FileDrop) is string[] f) Offer(f); }

    public override void Closed()
    {
        CloseScreen();
        _pill?.Close();
        _pill = null;
        _remote?.Dispose();
        _remote = null;
        _server?.Dispose();
        _server = null;
        _coming.Clear();
    }
}
