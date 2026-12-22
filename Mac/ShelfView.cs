using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Toolbelt;

/// <summary>
/// Shelf: drop files on the dock (or here) to hold them, then drag them out into any window.
/// Files are never moved or copied by the shelf; it only remembers their paths.
/// </summary>
public sealed class ShelfView : ToolView
{
    public override string Key => "shelf";
    public override string Title => Loc.T("tool.shelf");
    public override string IconData => Icons.Shelf;
    public override bool StaysOpen => true;

    double _k = 1;
    Panel _host;
    TextBlock _summary;
    readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (Border Tile, Border Check)> _tiles = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Bitmap> _previews = new(StringComparer.OrdinalIgnoreCase);
    Border _dragAll;
    Border[] _actions;

    public override Control HeaderExtras()
    {
        // grab this to drag everything at once
        _dragAll = Ui.Tip(new Border
        {
            Child = Ui.Row(6, Ui.Icon(Icons.Shelf, 13, Brushes.White, 2), Ui.Text(Loc.T("shelf.dragAll"), 11.5, Brushes.White, FontWeight.SemiBold)),
            Background = Ui.B("AccentGrad"), CornerRadius = new CornerRadius(13), Height = 26, Padding = new Thickness(10, 0, 12, 0), Cursor = new Cursor(StandardCursorType.SizeAll),
        }, Loc.T("shelf.dragAll.tip"));
        HookDrag(_dragAll, () => Paths(all: true));
        return _dragAll;
    }

    public override Control Body()
    {
        _host = new Panel();
        AppRef.ShelfChanged += Rebuild;
        Rebuild();
        return _host;
    }

    public override Control Footer()
    {
        var reveal = Ui.IconButton(Ui.GFolder, Loc.T("shelf.reveal"), () => { if (Paths(all: false).FirstOrDefault() is { } p) Files.Reveal(p); }, 26, 14);
        var copy = Ui.IconButton(Ui.GCopy, Loc.T("shelf.copy"), CopyFiles, 26, 14);
        var remove = Ui.IconButton(Ui.GClose, Loc.T("shelf.remove"), () => AppRef.RemoveFromShelf(_selected.Count > 0 ? _selected.ToList() : AppRef.Shelf.ToList()), 26, 11);
        var clear = Ui.IconButton(Ui.GDelete, Loc.T("shelf.clear"), () => { _selected.Clear(); AppRef.Shelf.Clear(); AppRef.SaveShelf(); }, 26, 14);
        _actions = new[] { reveal, copy, remove, clear };
        _summary = Ui.Text("", 11.5, Ui.B("TextFaint"));
        UpdateSummary();
        return Ui.Cols("*,Auto", _summary, Ui.Row(0, _actions));
    }

    public override void Closed() { AppRef.ShelfChanged -= Rebuild; _tiles.Clear(); _previews.Clear(); }

    List<string> Paths(bool all)
    {
        var list = AppRef.Shelf.Where(Files.Exists);
        if (!all && _selected.Count > 0) list = list.Where(_selected.Contains);
        return list.ToList();
    }

    void Rebuild()
    {
        _host.Children.Clear();
        _tiles.Clear();
        _selected.RemoveWhere(p => !AppRef.Shelf.Contains(p, StringComparer.OrdinalIgnoreCase));
        int n = AppRef.Shelf.Count;
        _dragAll.IsVisible = n > 0;
        if (n == 0) { _host.Children.Add(EmptyZone()); UpdateSummary(); return; }
        // few files: roomy tiles; more files: more, smaller tiles so the shelf stays short
        _k = n <= 8 ? 1.0 : n <= 15 ? 0.8 : 0.65;
        var grid = new UniformGrid { Columns = n <= 8 ? 4 : n <= 15 ? 5 : 6, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(13, 10, 13, 12) };
        foreach (var p in AppRef.Shelf) grid.Children.Add(Tile(p));
        // the grid sits on a transparent surface: dragging on empty space draws a selection box
        _band = new Rectangle { Stroke = Ui.B("Accent"), StrokeThickness = 1, Fill = Ui.Hex("#338B6CFF"), RadiusX = 3, RadiusY = 3, IsVisible = false, IsHitTestVisible = false };
        _area = new Panel { Background = Brushes.Transparent, Children = { grid, new Canvas { IsHitTestVisible = false, Children = { _band } } } };
        _area.PointerPressed += Band_Down;
        _area.PointerMoved += Band_Move;
        _area.PointerReleased += Band_Up;
        _host.Children.Add(Ui.Scroll(_area));
        UpdateSummary();
    }

    static Control EmptyZone()
    {
        var title = Ui.Wrapped(Loc.T("shelf.empty.title"), 13, Ui.B("Text"), center: true);
        title.FontWeight = FontWeight.SemiBold; title.Margin = new Thickness(0, 12, 0, 4);
        var body = Ui.Wrapped(Loc.T("shelf.empty.body"), 11.5, Ui.B("TextFaint"), center: true);
        body.MaxWidth = 290;
        var icon = Ui.Icon(Icons.Shelf, 38, Ui.B("Line2"), 1.3);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 16), Children = { icon, title, body } };
        // dashed outline
        var line = new Rectangle { Stroke = Ui.B("Line2"), StrokeThickness = 1.5, StrokeDashArray = new() { 4, 4 }, RadiusX = 12, RadiusY = 12, Fill = Ui.Hex("#0C8B6CFF") };
        return new Panel { Margin = new Thickness(16, 12, 16, 16), Children = { line, sp } };
    }

    Border Tile(string path)
    {
        bool exists = Files.Exists(path);
        var name = System.IO.Path.GetFileName(path.TrimEnd('/')) is { Length: > 0 } n ? n : path;
        var picture = new Border { Height = 46 * _k, Margin = new Thickness(0, 7 * _k, 0, 4 * _k) };
        if (_previews.TryGetValue(path, out var known)) picture.Child = Photo(known, path);
        else
        {
            picture.Child = IconOf(path, exists);
            if (exists && File.Exists(path)) _ = LoadPreview(path, picture);
        }
        var label = Ui.Wrapped(name, _k < 1 ? 9.5 : 10.5, exists ? Ui.B("Text") : Ui.B("TextFaint"), center: true);
        label.TextTrimming = TextTrimming.CharacterEllipsis; label.MaxLines = _k < 0.7 ? 1 : 2; label.Margin = new Thickness(4, 0, 4, 6 * _k);
        var check = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Ui.B("Accent"), Child = Ui.Glyph(Ui.GCheck, 10, Brushes.White),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 5, 0), IsVisible = false,
        };
        var tile = Ui.Tip(new Border
        {
            Child = new Panel { Children = { new StackPanel { Children = { picture, label } }, check } }, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(3),
            BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1.5), Cursor = new Cursor(StandardCursorType.Hand), Opacity = exists ? 1 : 0.5,
        }, exists ? path : Loc.F("shelf.missing", path));
        _tiles[path] = (tile, check);
        tile.PointerEntered += (_, _) => Paint(path);
        tile.PointerExited += (_, _) => Paint(path);
        tile.DoubleTapped += (_, _) => { if (exists) Files.Open(path); };
        Ui.OnClick(tile, e => { if (!_dragging) Click(path, e.KeyModifiers); });
        HookDrag(tile, () => _selected.Contains(path) ? Paths(all: false) : new List<string> { path });
        var m = Ui.Menu();
        if (exists) m.Add(Loc.T("common.open"), () => Files.Open(path)).Add(Loc.T("shelf.reveal"), () => Files.Reveal(path));
        tile.ContextMenu = m.Add(Loc.T("shelf.copyPath"), () => AppRef.CopyText(path)).Line().Add(Loc.T("shelf.remove"), () => AppRef.RemoveFromShelf(new[] { path }));
        Paint(path);
        return tile;
    }

    Control IconOf(string path, bool exists)
    {
        double size = 36 * _k;
        if (exists && MacThumbs.Icon(path) is { } p) return new Image { Source = p.ToBitmap(), Width = size, Height = size };
        return Ui.Glyph(Directory.Exists(path) ? Ui.GFolder : Ui.GDoc, 28 * _k, Ui.B("TextDim"));
    }

    static readonly string[] VideoExt = { ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".3gp", ".ts", ".flv" };
    static bool IsVideo(string p) => VideoExt.Contains(System.IO.Path.GetExtension(p).ToLowerInvariant());

    /// <summary>A rounded picture frame; videos get a small play badge.</summary>
    Control Photo(Bitmap src, string path)
    {
        bool doc = !IsVideo(path) && !Pix.IsImage(path);
        var frame = new Border { Width = 66 * _k, Height = 44 * _k, CornerRadius = new CornerRadius(6), Background = new ImageBrush(src) { Stretch = doc ? Stretch.Uniform : Stretch.UniformToFill } };
        if (!IsVideo(path)) return frame;
        var play = new Border
        {
            Width = 18 * _k + 2, Height = 18 * _k + 2, CornerRadius = new CornerRadius(10), Background = Ui.Hex("#B0101122"), Child = Ui.Glyph(Ui.GPlay, 9 * _k + 1, Brushes.White),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        return new Panel { Width = frame.Width, Height = frame.Height, Children = { frame, play } };
    }

    /// <summary>Asks Quick Look for the preview (the same one Finder shows) and swaps it in for the icon.</summary>
    async Task LoadPreview(string path, Border picture)
    {
        try
        {
            var p = await MacThumbs.Preview(path, 100);
            if (p == null && Pix.IsImage(path)) p = await Task.Run(() => Pix.Load(path, 200));
            if (p == null || Panel.IsClosed) return;
            picture.Child = Photo(_previews[path] = p.ToBitmap(), path);
        }
        catch (Exception e) { App.LogError(e); }
    }

    void Paint(string path)
    {
        if (!_tiles.TryGetValue(path, out var t)) return;
        bool on = _selected.Contains(path);
        t.Tile.BorderBrush = on ? Ui.B("Accent") : Ui.B("Line");
        t.Tile.Background = on ? Ui.B("AccentSoft") : t.Tile.IsPointerOver ? Ui.B("CardHover") : Ui.B("Card");
        t.Check.IsVisible = on;
    }

    void UpdateSummary()
    {
        if (_summary == null) return;
        int n = AppRef.Shelf.Count;
        long bytes = 0;
        foreach (var p in AppRef.Shelf) try { if (File.Exists(p)) bytes += new FileInfo(p).Length; } catch { }
        _summary.Text = n == 0 ? Loc.T("shelf.summary.empty") : _selected.Count > 0 ? Loc.F("shelf.summary.sel", _selected.Count, n) : Loc.F("shelf.summary", n, Size(bytes));
        foreach (var b in _actions) { b.Opacity = n > 0 ? 1 : 0.35; b.IsHitTestVisible = n > 0; }
    }

    /// <summary>Finder counts in thousands (1 KB = 1000 bytes).</summary>
    static string Size(long b) => b < 1_000_000 ? (b / 1e3).ToString("0.#", Loc.Culture) + " KB" : b < 1_000_000_000 ? (b / 1e6).ToString("0.#", Loc.Culture) + " MB" : (b / 1e9).ToString("0.##", Loc.Culture) + " GB";

    // ---------- selection: click, ⌘, ⇧, box ----------

    Panel _area;
    Rectangle _band;
    Point? _bandStart;
    HashSet<string> _bandBase;
    string _anchor;

    /// <summary>Like Finder: click = only this one, ⌘ = add/remove, ⇧ = range from the last clicked.</summary>
    void Click(string path, KeyModifiers mods)
    {
        var order = AppRef.Shelf;
        bool add = mods.HasFlag(Ui.Cmd);
        if (mods.HasFlag(KeyModifiers.Shift) && _anchor != null && order.Contains(_anchor))
        {
            int a = order.IndexOf(_anchor), b = order.IndexOf(path);
            if (!add) _selected.Clear();
            for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) _selected.Add(order[i]);
        }
        else if (add)
        {
            if (!_selected.Add(path)) _selected.Remove(path);
            _anchor = path;
        }
        else
        {
            bool only = _selected.Count == 1 && _selected.Contains(path);
            _selected.Clear();
            if (!only) _selected.Add(path); // clicking the only selected tile again unselects it
            _anchor = path;
        }
        PaintAll();
    }

    void PaintAll()
    {
        foreach (var p in _tiles.Keys) Paint(p);
        UpdateSummary();
    }

    void Band_Down(object sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(_area).Properties.IsLeftButtonPressed) return; // a press on a tile is handled there
        _bandStart = e.GetPosition(_area);
        _bandBase = e.KeyModifiers.HasFlag(Ui.Cmd) ? new HashSet<string>(_selected, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        e.Pointer.Capture(_area);
        e.Handled = true;
    }

    void Band_Move(object sender, PointerEventArgs e)
    {
        if (_bandStart == null) return;
        var r = new Rect(_bandStart.Value, e.GetPosition(_area)).Normalize();
        if (r.Width < 3 && r.Height < 3) return;
        _band.IsVisible = true;
        Canvas.SetLeft(_band, r.X); Canvas.SetTop(_band, r.Y);
        _band.Width = r.Width; _band.Height = r.Height;
        _selected.Clear();
        _selected.UnionWith(_bandBase);
        foreach (var (path, t) in _tiles)
            if (t.Tile.TranslatePoint(default, _area) is { } o && new Rect(o, t.Tile.Bounds.Size).Intersects(r)) _selected.Add(path);
        PaintAll();
    }

    void Band_Up(object sender, PointerReleasedEventArgs e)
    {
        if (_bandStart == null) return;
        bool click = !_band.IsVisible;
        _bandStart = null;
        _band.IsVisible = false;
        e.Pointer.Capture(null);
        if (click && !e.KeyModifiers.HasFlag(Ui.Cmd)) { _selected.Clear(); PaintAll(); } // click on empty space
    }

    public override void KeyDown(KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.A && e.KeyModifiers == Ui.Cmd) { _selected.UnionWith(AppRef.Shelf); PaintAll(); e.Handled = true; }
        else if (e.Key is Avalonia.Input.Key.Delete or Avalonia.Input.Key.Back && _selected.Count > 0) { AppRef.RemoveFromShelf(_selected.ToList()); e.Handled = true; }
    }

    // ---------- drag out ----------

    PointerPressedEventArgs _press;
    bool _dragging;

    void HookDrag(Control el, Func<List<string>> files)
    {
        el.AddHandler(InputElement.PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(el).Properties.IsLeftButtonPressed && !Ui.ControlClick(e)) { _press = e; _dragging = false; } }, RoutingStrategies.Tunnel);
        el.AddHandler(InputElement.PointerReleasedEvent, (_, _) => _press = null, RoutingStrategies.Tunnel);
        el.PointerMoved += (_, e) =>
        {
            if (_press == null || !e.GetCurrentPoint(el).Properties.IsLeftButtonPressed) return;
            var d = e.GetPosition(Panel) - _press.GetPosition(Panel);
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            var press = _press;
            _press = null;
            _ = DragOut(press, files());
        };
    }

    async Task DragOut(PointerPressedEventArgs press, List<string> list)
    {
        if (list.Count == 0) return;
        _dragging = AppRef.ShelfDragging = true;
        Panel.KeepOpen++;
        try
        {
            var data = new DataTransfer();
            foreach (var f in list)
            {
                IStorageItem item = Directory.Exists(f) ? await Panel.StorageProvider.TryGetFolderFromPathAsync(f) : await Panel.StorageProvider.TryGetFileFromPathAsync(f);
                if (item != null) data.Add(DataTransferItem.CreateFile(item));
            }
            // the tiles left behind fade while macOS carries the files under the pointer
            foreach (var f in list) if (_tiles.TryGetValue(f, out var t)) t.Tile.Opacity = 0.35;
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex) { App.LogError(ex); }
        finally
        {
            AppRef.ShelfDragging = false;
            Panel.KeepOpen--;
            foreach (var f in list) if (_tiles.TryGetValue(f, out var t)) t.Tile.Opacity = Files.Exists(f) ? 1 : 0.5;
            Dispatcher.UIThread.Post(() => _dragging = false, DispatcherPriority.Background);
        }
        // a move removes the file from its folder: drop it from the shelf too (Finder finishes a moment later)
        await Task.Delay(700);
        if (list.Where(f => !Files.Exists(f)).ToList() is { Count: > 0 } gone) AppRef.RemoveFromShelf(gone);
    }

    // ---------- actions ----------

    void CopyFiles()
    {
        var list = Paths(all: false);
        if (list.Count > 0) Panel.Toast(Loc.T(AppRef.Store.SetFilesQuiet(list) ? "shelf.copied" : "clip.copyFailed"));
    }

    public override bool AcceptsDrop(IDataTransfer d) => !AppRef.ShelfDragging && HasFiles(d);
    public override void Dropped(IDataTransfer d) => AppRef.AddToShelf(DroppedFiles(d));
}
