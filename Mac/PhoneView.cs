using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>Phone: a QR code opens a page on the phone; files and text go both ways over the home network (<see cref="PhoneServer"/>).</summary>
public sealed class PhoneView : ToolView
{
    public override string Key => "phone";
    public override string Title => Loc.T("tool.phone");
    public override string IconData => Icons.Phone;
    /// <summary>The page lives as long as the window: clicking elsewhere must not cut a transfer.</summary>
    public override bool StaysOpen => true;

    PhoneServer _server;
    internal string Url => _server?.Url(_addresses[_address]);
    List<IPAddress> _addresses = new();
    int _address;
    StackPanel _top, _out, _in;
    TextBlock _status;
    Border _textButton;
    readonly HashSet<string> _taken = new();
    readonly Dictionary<PhoneServer.Incoming, (TextBlock Side, Border Bar, Border Row)> _coming = new();

    public override Control Body()
    {
        var sp = new StackPanel { Margin = new Thickness(16, 14, 18, 14) };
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
        Start();
        PaintOut();
        if (_in.Children.Count == 0) _in.Children.Add(Small(Loc.T("phone.nothing"), "TextFaint"));
        return Ui.Scroll(sp);
    }

    static TextBlock Section(string t) { var b = Ui.Text(t, 13, Ui.B("Lavender"), FontWeight.SemiBold); b.Margin = new Thickness(0, 14, 0, 7); return b; }
    static TextBlock Small(string t, string brush = "TextDim") => Ui.Wrapped(t, 12, Ui.B(brush));

    public override Control Footer() => Ui.Cols("*,Auto", Ui.Text(Loc.T("phone.while"), 12, Ui.B("TextFaint")),
        Ui.Button(Loc.T("phone.folder"), () => { try { Directory.CreateDirectory(Files.PhoneFolder); Files.Open(Files.PhoneFolder); } catch (Exception ex) { App.LogError(ex); } }, Ui.GFolder, height: 30));

    // ---------- the page ----------

    void Start()
    {
        _addresses = PhoneServer.TestAddress != null ? new() { PhoneServer.TestAddress } : PhoneServer.Addresses();
        if (_addresses.Count > 0 && _server == null)
        {
            var s = new PhoneServer(Files.PhoneFolder);
            s.Opened += () => On(() => { _status.Text = Loc.T("phone.connected"); _status.Foreground = Ui.B("Ok"); });
            s.FileChanged += f => On(() => Coming(f));
            s.Taken += o => On(() => { _taken.Add(o.Id); PaintOut(); });
            s.TextReceived += t => On(() => TextCame(t));
            try { s.Start(PhoneServer.TestAddress != null ? IPAddress.Loopback : null); _server = s; }
            catch (Exception ex) { App.LogError(ex); s.Dispose(); }
        }
        PaintTop();
    }

    void On(Action a) => Dispatcher.UIThread.Post(() => { if (_server != null) a(); });

    void PaintTop()
    {
        _top.Children.Clear();
        if (_server == null)
        {
            _top.Children.Add(Small(Loc.T("phone.noNetwork"), "Text"));
            var again = Ui.Button(Loc.T("phone.again"), Start, Ui.GRefresh);
            again.HorizontalAlignment = HorizontalAlignment.Left;
            again.Margin = new Thickness(0, 8, 0, 0);
            _top.Children.Add(again);
            return;
        }
        var url = Url;
        var (px, w, h) = QrService.CreatePixels(url, 420);
        var qr = new Image { Source = new Pix(px, w, h).ToBitmap(), Width = 150, Height = 150 };
        var right = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var big = Ui.Wrapped(Loc.T("phone.scan"), 15, Ui.B("Text"));
        big.FontWeight = FontWeight.SemiBold;
        right.Children.Add(big);
        var how = Small(Loc.T("phone.how"));
        how.Margin = new Thickness(0, 5, 0, 9);
        right.Children.Add(how);
        var copy = Ui.Button(Loc.T("phone.copyLink"), () => AppRef.CopyText(url), Ui.GLink, height: 30);
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        right.Children.Add(copy);
        if (_addresses.Count > 1)
        {
            // several networks: the right one is the one the phone is in
            var which = Ui.Tip(Ui.Dropdown(_addresses.Select(a => a.ToString()).ToArray(), _address, i => { _address = i; PaintTop(); }, 130), Loc.T("phone.network"));
            which.HorizontalAlignment = HorizontalAlignment.Left;
            which.Margin = new Thickness(0, 6, 0, 0);
            right.Children.Add(which);
        }
        _top.Children.Add(Ui.Cols("Auto,*", new Border { Child = qr, Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(5), VerticalAlignment = VerticalAlignment.Top }, right));
        var was = _status;
        _status = Small(was?.Text ?? Loc.T("phone.help"), "TextFaint");
        if (was != null) _status.Foreground = was.Foreground;
        _status.Margin = new Thickness(0, 10, 0, 0);
        _top.Children.Add(_status);
    }

    // ---------- to the phone ----------

    async void Pick()
    {
        var l = await Panel.Ask(() => Panel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true }));
        if (l != null) Offer(l.Select(f => f.TryGetLocalPath()).Where(p => p != null));
    }

    internal void Offer(IEnumerable<string> paths)
    {
        if (_server == null) return;
        var l = paths.ToList();
        int n = _server.Add(l);
        PaintOut();
        if (n == 0 && l.Any(Directory.Exists)) Panel.Toast(Loc.T("phone.noFolders"));
    }

    void OfferText()
    {
        if (_server == null) return;
        if (_server.Text != "") { _server.Text = ""; PaintOut(); return; }
        var t = MacBoard.Text();
        if (string.IsNullOrWhiteSpace(t)) { Panel.Toast(Loc.T("phone.clipEmpty")); return; }
        _server.Text = t;
        PaintOut();
    }

    void PaintOut()
    {
        if (_out == null) return;
        _out.Children.Clear();
        if (_server == null) return;
        _textButton.IsVisible = _server.Text == "";
        if (_server.Text != "") _out.Children.Add(Row(Ui.GText, SnippetStore.OneLine(_server.Text), Small(""), null, OfferText).Row);
        foreach (var o in _server.Offers)
        {
            bool taken = _taken.Contains(o.Id);
            _out.Children.Add(Row(Ui.GDoc, o.Name, Small(taken ? Loc.T("phone.taken") : PhoneServer.Size(o.Size), taken ? "Ok" : "TextFaint"), null, () => { _server?.Remove(o); PaintOut(); }).Row);
        }
        if (_out.Children.Count == 0) _out.Children.Add(Small(Loc.T("phone.drop"), "TextFaint"));
    }

    // ---------- from the phone ----------

    void Coming(PhoneServer.Incoming f)
    {
        if (!_coming.TryGetValue(f, out var r))
        {
            if (_coming.Count == 0) _in.Children.Clear();
            var side = Small("");
            var (row, bar) = Row(Ui.GDoc, f.Name, side, () => { if (f.Path != null) Files.Reveal(f.Path); }, null);
            _coming[f] = r = (side, bar, row);
            _in.Children.Insert(0, row);
        }
        double part = f.Size > 0 ? Math.Min(1, f.Done / (double)f.Size) : 1;
        r.Bar.RenderTransform = new ScaleTransform(f.Path != null || f.Failed ? 0 : part, 1);
        r.Side.Text = f.Failed ? Loc.T("phone.failed") : f.Path != null ? PhoneServer.Size(f.Size) : $"{(int)(part * 100)}%";
        r.Side.Foreground = Ui.B(f.Failed ? "Danger" : f.Path != null ? "Ok" : "TextDim");
        if (f.Path != null) Ui.Tip(r.Row, Loc.T("shelf.reveal"));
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
        side.VerticalAlignment = VerticalAlignment.Center;
        side.Margin = new Thickness(8, 0, remove == null ? 10 : 4, 0);
        Control x = remove == null ? new Panel() : Ui.IconButton(Ui.GClose, Loc.T("phone.remove"), remove, 30, 12);
        var g = Ui.Cols("36,*,Auto,Auto", Ui.Glyph(glyph, 17), Ui.Tip(Ui.Text(name), name), side, x);
        g.Height = 38;
        var bar = new Border { Height = 2, Background = Ui.B("Accent"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0), RenderTransform = new ScaleTransform(0, 1), RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative) };
        Grid.SetColumnSpan(bar, 4);
        g.Children.Add(bar);
        var row = new Border { Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(0, 0, 4, 0) };
        if (click != null)
        {
            row.PointerEntered += (_, _) => row.Background = Ui.B("CardHover");
            row.PointerExited += (_, _) => row.Background = Ui.B("Card");
            Ui.OnClick(row, _ => click());
        }
        return (row, bar);
    }

    public override bool AcceptsDrop(IDataTransfer d) => _server != null && HasFiles(d);
    public override void Dropped(IDataTransfer d) => Offer(DroppedFiles(d));

    public override void Closed()
    {
        _server?.Dispose();
        _server = null;
        _coming.Clear();
    }
}
