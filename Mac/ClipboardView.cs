using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>Clipboard history: image cards side by side, text and links as quiet rows. Click = paste (or copy).</summary>
public sealed class ClipboardView : ToolView
{
    public override string Key => "clipboard";
    public override string Title => Loc.T("tool.clipboard");
    public override string IconData => Icons.Clipboard;

    ClipboardStore Store => AppRef.Store;
    TextBox _search;
    StackPanel _list;
    Border _noteHost, _pausedPill;
    TextBlock _footerText;
    int _filter; // 0 recent, 1 pinned
    bool _allImages;
    readonly List<(ClipItem Item, Border View)> _visible = new();
    int _sel = -1;
    DispatcherTimer _permission;

    /// <summary>Choosing an item pastes it: wanted, and allowed by macOS.</summary>
    bool Pastes => AppRef.S.PasteDirectly && MacNative.CanPaste;

    public override Control HeaderExtras()
    {
        var (box, tb) = Ui.SearchBox(Loc.T("clip.search"), 180);
        Ui.Tip(box, "⌘F");
        _search = tb;
        tb.TextChanged += (_, _) => { _sel = -1; Rebuild(); };
        return box;
    }

    public override Control Body()
    {
        var filter = Ui.Segmented(new[] { Loc.T("clip.recent"), Loc.T("clip.pinned") }, 0, i => { _filter = i; _sel = -1; Rebuild(); }, tabs: true);
        _pausedPill = Ui.Button(Loc.T("clip.paused"), () => Store.Pause(TimeSpan.Zero), Ui.GPlay, tip: Loc.T("clip.resume"), height: 30);
        var bar = Ui.Cols("Auto,*,Auto", filter, new Panel(), _pausedPill);
        bar.Margin = new Thickness(16, 10, 16, 8);
        _noteHost = new Border { Margin = new Thickness(16, 0, 16, 8) };
        _list = new StackPanel { Margin = new Thickness(16, 0, 14, 12) };
        _preview = new Panel { IsVisible = false, Background = Ui.B("Bg1"), MinHeight = 380 };
        var g = Ui.Rows("Auto,Auto,*", bar, _noteHost, Ui.Scroll(_list));
        Grid.SetRowSpan(_preview, 3);
        g.Children.Add(_preview);
        Store.Changed += OnChanged;
        ShowNote();
        Rebuild();
        return g;
    }

    string _shown = "";
    string Missing() => MacBoard.Access is 1 or 3 && AppRef.S.SaveHistory ? "read" : AppRef.S.PasteDirectly && !MacNative.CanPaste ? "paste" : "";

    /// <summary>What macOS still has to allow; gone by itself as soon as it is allowed.</summary>
    void ShowNote()
    {
        _noteHost.Child = Missing() == "read" ? Permission.Clipboard() : Missing() == "paste" ? Permission.Paste(AppRef, () => { ShowNote(); Rebuild(); }) : null;
        _noteHost.IsVisible = _noteHost.Child != null;
        string now = Missing();
        if (now == "" || _permission != null) { _shown = now; return; }
        _shown = now;
        _permission = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _permission.Tick += (_, _) =>
        {
            if (Missing() == _shown) return;
            if (Missing() == "") _permission.Stop();
            ShowNote();
            Rebuild();
        };
        _permission.Start();
    }

    public override Control Footer()
    {
        var dot = new Ellipse { Width = 6, Height = 6, Fill = Ui.B("Ok"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _footerText = Ui.Text("", 12, Ui.B("TextFaint"));
        Border trash = null;
        trash = Ui.IconButton(Ui.GDelete, Loc.T("clip.clear"), () =>
            Ui.Menu().Add(Loc.T("clip.clear.unpinned"), () => Store.Clear(false)).Add(Loc.T("clip.clear.all"), () => Store.Clear(true)).Show(trash, PlacementMode.TopEdgeAlignedRight), 30, 17);
        UpdateFooter();
        return Ui.Cols("Auto,*,Auto", dot, _footerText, trash);
    }

    public override void Shown() => _search.Focus();
    public override void Closed() { Store.Changed -= OnChanged; _permission?.Stop(); _list.Children.Clear(); _visible.Clear(); _preview.Children.Clear(); }

    void OnChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (Panel.IsClosed) return;
        if (_previewItem != null && !Store.Items.Contains(_previewItem)) ClosePreview();
        Rebuild();
        UpdateFooter();
    });

    void UpdateFooter()
    {
        if (_footerText == null) return;
        var keep = Loc.T("clip.keep." + AppRef.S.Retention.ToString().ToLowerInvariant());
        _footerText.Text = Loc.F("clip.footer", Store.Items.Count, Store.DiskBytes() / 1024.0 / 1024.0, keep);
    }

    // ---------- list ----------

    void Rebuild()
    {
        if (_list == null) return;
        _pausedPill.IsVisible = Store.IsPaused;
        _list.Children.Clear();
        _visible.Clear();
        var q = _search?.Text?.Trim() ?? "";
        IEnumerable<ClipItem> items = Store.Items;
        if (_filter == 1) items = items.Where(i => i.Pinned);
        if (q.Length > 0) items = items.Where(i => i.Kind != ClipKind.Image && i.Text != null && i.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        var all = items.ToList();
        var images = all.Where(i => i.Kind == ClipKind.Image).ToList();

        if (all.Count == 0)
        {
            _list.Children.Add(Empty(q.Length > 0 ? Loc.T("clip.empty.search") : _filter == 1 ? Loc.T("clip.empty.pinned") : AppRef.S.SaveHistory ? Loc.T("clip.empty") : Loc.T("clip.empty.off")));
            return;
        }
        if (images.Count > 0)
        {
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-3, 0, -3, 4) };
            foreach (var it in images.Take(_allImages ? images.Count : 6))
            {
                var card = ImageCard(it);
                grid.Children.Add(card);
                _visible.Add((it, card));
            }
            _list.Children.Add(grid);
            if (images.Count > 6)
            {
                var more = Ui.Clickable(Ui.Text(_allImages ? Loc.T("clip.images.less") : Loc.F("clip.images.more", images.Count - 6), 13, Ui.B("Lavender")), () => { _allImages = !_allImages; Rebuild(); });
                more.Padding = new Thickness(8, 5, 8, 5);
                more.HorizontalAlignment = HorizontalAlignment.Left;
                more.Margin = new Thickness(-4, -2, 0, 6);
                _list.Children.Add(more);
            }
        }
        foreach (var it in all.Where(i => i.Kind != ClipKind.Image))
        {
            var row = TextRow(it);
            _list.Children.Add(row);
            _visible.Add((it, row));
        }
        if (_sel >= _visible.Count) _sel = _visible.Count - 1;
        PaintSelection();
    }

    static Control Empty(string text)
    {
        var t = Ui.Wrapped(text, 13, Ui.B("TextFaint"), center: true);
        t.MaxWidth = 310; t.Margin = new Thickness(0, 10, 0, 0);
        return new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 28, 0, 20), Children = { Ui.Icon(Icons.Clipboard, 34, Ui.B("Line2"), 1.4), t } };
    }

    Border ImageCard(ClipItem it)
    {
        var img = new Border { CornerRadius = new CornerRadius(8), Background = Ui.B("Bg0") };
        if (Pix.Load(File.Exists(it.ThumbPath) ? it.ThumbPath : it.ImagePath, 400) is { } p) img.Background = new ImageBrush(p.ToBitmap()) { Stretch = Stretch.UniformToFill };

        var pin = Ui.IconButton(Ui.GPin, it.Pinned ? Loc.T("clip.unpin") : Loc.T("clip.pin"), () => Store.TogglePin(it), 28, 14, it.Pinned ? Ui.B("Lavender") : Brushes.White, Ui.Hex("#AA14152A"));
        // drawn smaller than the part that can be clicked, so it covers less of the picture
        pin.CornerRadius = new CornerRadius(14); pin.BorderThickness = new Thickness(2); pin.BorderBrush = Brushes.Transparent; pin.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
        pin.HorizontalAlignment = HorizontalAlignment.Right; pin.VerticalAlignment = VerticalAlignment.Top; pin.Margin = new Thickness(0, 3, 3, 0);
        // the copy button is part of the card; clicking anywhere else opens the preview
        var copy = Ui.IconButton(Ui.GCopy, Pastes ? Loc.T("clip.paste") : Loc.T("common.copy"), () => AppRef.UseClipItem(it), 28, 15, Brushes.White, Ui.B("AccentGrad"));
        copy.HorizontalAlignment = HorizontalAlignment.Right; copy.VerticalAlignment = VerticalAlignment.Bottom; copy.Margin = new Thickness(0, 0, 5, 5);
        var size = new Border
        {
            Child = Ui.Text($"{it.Width}×{it.Height}", 11, Brushes.White), Background = Ui.Hex("#B0101122"), CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 0, 5, 1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(5, 0, 0, 5), IsHitTestVisible = false,
        };
        var outer = Ui.Tip(new Border
        {
            Child = new Panel { Children = { img, size, pin, copy } }, Height = 80, Margin = new Thickness(3), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5),
            BorderBrush = Ui.B("Line"), Cursor = new Cursor(StandardCursorType.Hand), ContextMenu = ItemMenu(it),
        }, Loc.T("clip.preview.tip"));
        void Hover(bool on) { copy.IsVisible = size.IsVisible = on; pin.IsVisible = on || it.Pinned; }
        Hover(false);
        outer.PointerEntered += (_, _) => { outer.BorderBrush = Ui.B("Accent"); Hover(true); };
        outer.PointerExited += (_, _) => { PaintSelection(); Hover(false); };
        Ui.OnClick(outer, _ => ShowPreview(it));
        return outer;
    }

    // ---------- image preview ----------

    Panel _preview;
    ClipItem _previewItem;
    internal bool Previewing => _previewItem != null;

    internal void ShowPreview(ClipItem it)
    {
        _previewItem = it;
        _preview.Children.Clear();
        var back = Ui.Button(Title, ClosePreview, Ui.GBack, tip: Loc.T("clip.preview.back") + "  (Esc, ⌘←)", height: 34);
        ((TextBlock)((StackPanel)back.Child).Children[1]).FontSize = 14;
        back.HorizontalAlignment = HorizontalAlignment.Left;
        var info = Ui.Text($"{it.Width} × {it.Height} · {Ui.Ago(it.Time)}" + (it.Source != null ? " · " + it.Source : ""), 12, Ui.B("TextDim"));
        info.HorizontalAlignment = HorizontalAlignment.Center; info.Margin = new Thickness(14, 0, 14, 12);
        var use = Ui.Button(Pastes ? Loc.T("clip.paste") : Loc.T("common.copy"), () => AppRef.UseClipItem(it), Ui.GCopy, accent: true, height: 34);
        use.Margin = new Thickness(6, 0, 0, 0);
        var bar = Ui.Cols("Auto,*,Auto", back, new Panel(), Ui.Row(2,
            Ui.IconButton(Ui.GPin, it.Pinned ? Loc.T("clip.unpin") : Loc.T("clip.pin"), () => { Store.TogglePin(it); ShowPreview(it); }, 34, 18, it.Pinned ? Ui.B("Lavender") : Ui.B("TextDim")),
            Ui.IconButton(Ui.GSave, Loc.T("clip.saveAs"), () => SaveImage(it), 34, 18),
            Ui.IconButton(Ui.GDelete, Loc.T("common.delete"), () => { ClosePreview(); Store.Remove(it); }, 34, 18), use));
        bar.Margin = new Thickness(14, 10, 14, 8);

        var img = Ui.Tip(new Image { Source = Pix.Load(it.ImagePath, 1200)?.ToBitmap(), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }, Pastes ? Loc.T("clip.preview.useTip") : Loc.T("mac.clip.copyTip"));
        Ui.OnClick(img, _ => AppRef.UseClipItem(it));
        var root = Ui.Rows("Auto,*,Auto", bar, new Border { Child = img, Margin = new Thickness(14, 2, 14, 8), MaxHeight = 440 }, info);
        _preview.Children.Add(root);
        _preview.IsVisible = true;
        Ui.FadeIn(root, 100);
    }

    void ClosePreview()
    {
        _previewItem = null;
        _preview.IsVisible = false;
        _preview.Children.Clear();
        _search?.Focus();
    }

    public override bool HandleEscape()
    {
        if (_previewItem == null) return false;
        ClosePreview();
        return true;
    }

    Border TextRow(ClipItem it)
    {
        string glyph = it.Kind switch { ClipKind.Link => Ui.GLink, ClipKind.Files => Ui.GFolder, _ => it.ExpiresAt != null ? Ui.GLock : Ui.GDoc };
        static string Name(string f) => Path.GetFileName(f.TrimEnd('/')) is { Length: > 0 } n ? n : f;
        string shown = it.Kind == ClipKind.Files
            ? it.Files.Count == 1 ? Name(it.Files[0]) : Loc.F("clip.files", it.Files.Count, string.Join(", ", it.Files.Take(3).Select(Name)))
            : OneLine(it.Text);
        if (it.ExpiresAt != null) shown = Mask(shown);
        var t = Ui.Text(shown);
        t.Margin = new Thickness(2, 0, 8, 0);

        var pin = Ui.IconButton(Ui.GPin, it.Pinned ? Loc.T("clip.unpin") : Loc.T("clip.pin"), () => Store.TogglePin(it), 28, 15, it.Pinned ? Ui.B("Lavender") : Ui.B("TextDim"));
        var del = Ui.IconButton(Ui.GDelete, Loc.T("common.delete"), () => Store.Remove(it), 28, 15);
        var time = Ui.Text(it.ExpiresAt != null ? Loc.T("clip.sensitive") : Ui.Ago(it.Time), 12, Ui.B("TextFaint"));
        time.Margin = new Thickness(4, 0);
        var copy = Ui.IconButton(Ui.GCopy, Loc.T("common.copy"), () => AppRef.UseClipItem(it, paste: false), 30, 16, Ui.B("Lavender"));
        var g = Ui.Cols("36,*,Auto,Auto", Ui.Glyph(glyph, 17, it.Kind == ClipKind.Link ? Ui.B("Lavender") : Ui.B("TextDim")), t, Ui.Row(0, pin, del, time), copy);
        g.Height = 40;

        var row = new Border
        {
            Child = g, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 4),
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Padding = new Thickness(0, 0, 4, 0), ContextMenu = ItemMenu(it),
        };
        if (it.Kind != ClipKind.Files && it.ExpiresAt == null) Ui.Tip(row, it.Text.Length > 600 ? it.Text[..600] + "…" : it.Text);
        void Hover(bool on) { row.Background = Ui.B(on ? "CardHover" : "Card"); del.IsVisible = on; pin.IsVisible = on || it.Pinned; }
        Hover(false);
        row.PointerEntered += (_, _) => Hover(true);
        row.PointerExited += (_, _) => Hover(false);
        Ui.OnClick(row, _ => AppRef.UseClipItem(it));
        return row;
    }

    static string OneLine(string s)
    {
        s = s.Trim();
        int nl = s.IndexOfAny(new[] { '\r', '\n' });
        var first = nl >= 0 ? s[..nl].Trim() + "  …" : s;
        return first.Length > 300 ? first[..300] : first;
    }

    static string Mask(string s) => s.Length <= 4 ? "••••" : s[..2] + new string('•', Math.Min(10, s.Length - 4)) + s[^2..];

    ContextMenu ItemMenu(ClipItem it)
    {
        var m = Ui.Menu();
        if (Pastes) m.Add(Loc.T("clip.paste"), () => AppRef.UseClipItem(it));
        m.Add(Loc.T("common.copy"), () => AppRef.UseClipItem(it, paste: false));
        m.Add(it.Pinned ? Loc.T("clip.unpin") : Loc.T("clip.pin"), () => Store.TogglePin(it));
        if (it.Kind == ClipKind.Link) m.Add(Loc.T("common.openLink"), () => Files.OpenUrl(it.Text.Trim() is var l && l.StartsWith("www.") ? "https://" + l : l));
        if (it.Kind == ClipKind.Image)
        {
            m.Add(Loc.T("clip.saveAs"), () => SaveImage(it));
            m.Add(Loc.T("clip.qrInImage"), () => { AppRef.OpenTool("scan"); (AppRef.Panel?.View as ScanView)?.ScanImageFile(it.ImagePath); });
        }
        if (it.Kind == ClipKind.Files && it.Files.Count > 0) m.Add(Loc.T("clip.toShelf"), () => AppRef.AddToShelf(it.Files));
        return m.Line().Add(Loc.T("common.delete"), () => Store.Remove(it));
    }

    async void SaveImage(ClipItem it)
    {
        var to = await Panel.Ask(() => Files.SavePng(Panel, $"{Loc.T("clip.imageName")} {it.Time:yyyy-MM-dd HHmmss}.png"));
        try { if (to != null) File.Copy(it.ImagePath, to, true); }
        catch (Exception ex) { App.LogError(ex); Panel?.Toast(Loc.T("mac.saveFailed")); }
    }

    // ---------- keyboard ----------

    public override void KeyDown(KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.F && e.KeyModifiers == Ui.Cmd) { if (_previewItem != null) ClosePreview(); _search.Focus(); _search.SelectAll(); e.Handled = true; return; }
        if (_previewItem != null)
        {
            if (e.KeyModifiers == Ui.Cmd && (e.Key == Avalonia.Input.Key.Left || e.PhysicalKey == PhysicalKey.BracketLeft)) { ClosePreview(); e.Handled = true; return; }
            var imgs = _visible.Where(v => v.Item.Kind == ClipKind.Image).Select(v => v.Item).ToList();
            int i = imgs.IndexOf(_previewItem);
            if (e.Key == Avalonia.Input.Key.Enter) { AppRef.UseClipItem(_previewItem); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Right && i >= 0 && i < imgs.Count - 1) { ShowPreview(imgs[i + 1]); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Left && i > 0) { ShowPreview(imgs[i - 1]); e.Handled = true; }
            return;
        }
        if (_visible.Count == 0) return;
        bool noSearch = string.IsNullOrEmpty(_search.Text), chosen = _sel >= 0;
        switch (e.Key)
        {
            case Avalonia.Input.Key.Down: _sel = Math.Min(_visible.Count - 1, _sel + 1); PaintSelection(true); break;
            case Avalonia.Input.Key.Up: _sel = Math.Max(0, _sel - 1); PaintSelection(true); break;
            case Avalonia.Input.Key.Enter: AppRef.UseClipItem(_visible[Math.Max(0, _sel)].Item, paste: !e.KeyModifiers.HasFlag(KeyModifiers.Shift)); break;
            case Avalonia.Input.Key.Space when chosen && noSearch && _visible[_sel].Item.Kind == ClipKind.Image: ShowPreview(_visible[_sel].Item); break;
            // a Mac's "delete" key is Backspace
            case Avalonia.Input.Key.Delete or Avalonia.Input.Key.Back when chosen && noSearch: Store.Remove(_visible[_sel].Item); break;
            case Avalonia.Input.Key.P when chosen && e.KeyModifiers == Ui.Cmd: Store.TogglePin(_visible[_sel].Item); break;
            default: return;
        }
        e.Handled = true;
    }

    void PaintSelection(bool scroll = false)
    {
        for (int i = 0; i < _visible.Count; i++)
        {
            var (it, v) = _visible[i];
            bool on = i == _sel;
            v.BorderBrush = on || it.Kind == ClipKind.Image && v.IsPointerOver ? Ui.B("Accent") : it.Kind == ClipKind.Image ? Ui.B("Line") : Brushes.Transparent;
        }
        if (scroll && _sel >= 0) _visible[_sel].View.BringIntoView();
    }
}
