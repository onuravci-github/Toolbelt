using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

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

    UniformGrid _grid;
    double _k = 1;
    Grid _bodyHost;
    TextBlock _summary;
    readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Border> _tiles = new(StringComparer.OrdinalIgnoreCase);
    Border _dragAll, _remove, _reveal, _copy;
    static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".jfif", ".tif", ".tiff", ".ico" };

    public override UIElement HeaderExtras()
    {
        // grab this to drag everything at once
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(Ui.Icon(Icons.Shelf, 13, Brushes.White, 2));
        var t = Ui.Text(Loc.T("shelf.dragAll"), 11.5, Brushes.White, FontWeights.SemiBold);
        t.Margin = new Thickness(6, 0, 0, 0);
        sp.Children.Add(t);
        _dragAll = new Border { Child = sp, Background = Ui.B("AccentGrad"), CornerRadius = new CornerRadius(13), Height = 26, Padding = new Thickness(10, 0, 12, 0), Cursor = Cursors.SizeAll, ToolTip = Loc.T("shelf.dragAll.tip") };
        HookDrag(_dragAll, () => Paths(all: true));
        return _dragAll;
    }

    public override UIElement Body()
    {
        _bodyHost = new Grid();
        AppRef.ShelfChanged += Rebuild;
        Rebuild();
        return _bodyHost;
    }

    public override UIElement Footer()
    {
        var d = new DockPanel { LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        _reveal = Ui.IconButton(Ui.GFolder, Loc.T("shelf.reveal"), Reveal, 26, 12);
        _copy = Ui.IconButton(Ui.GCopy, Loc.T("shelf.copy"), CopyFiles, 26, 12);
        _remove = Ui.IconButton(Ui.GClose, Loc.T("shelf.remove"), () => AppRef.RemoveFromShelf(Paths(all: false)), 26, 10);
        var clear = Ui.IconButton(Ui.GDelete, Loc.T("shelf.clear"), () => { _selected.Clear(); AppRef.Shelf.Clear(); AppRef.SaveShelf(); }, 26, 12);
        right.Children.Add(_reveal); right.Children.Add(_copy); right.Children.Add(_remove); right.Children.Add(clear);
        DockPanel.SetDock(right, Dock.Right);
        d.Children.Add(right);
        _summary = Ui.Text("", 11.5, Ui.B("TextFaint"));
        d.Children.Add(_summary);
        UpdateSummary();
        return d;
    }

    public override void Closed() { AppRef.ShelfChanged -= Rebuild; _tiles.Clear(); _shellThumbs.Clear(); }

    List<string> Paths(bool all)
    {
        var list = AppRef.Shelf.Where(p => File.Exists(p) || Directory.Exists(p));
        if (!all && _selected.Count > 0) list = list.Where(_selected.Contains);
        return list.ToList();
    }

    void Rebuild()
    {
        _bodyHost.Children.Clear();
        _tiles.Clear();
        _selected.RemoveWhere(p => !AppRef.Shelf.Contains(p, StringComparer.OrdinalIgnoreCase));
        if (AppRef.Shelf.Count == 0)
        {
            _bodyHost.Children.Add(EmptyZone());
            if (_dragAll != null) _dragAll.Visibility = Visibility.Collapsed;
            UpdateSummary();
            return;
        }
        if (_dragAll != null) _dragAll.Visibility = Visibility.Visible;
        // few files: roomy tiles; more files: more, smaller tiles so the shelf stays short
        int n = AppRef.Shelf.Count;
        _k = n <= 8 ? 1.0 : n <= 15 ? 0.8 : 0.65;
        _grid = new UniformGrid { Columns = n <= 8 ? 4 : n <= 15 ? 5 : 6, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(13, 10, 9, 12) };
        foreach (var p in AppRef.Shelf) _grid.Children.Add(Tile(p));
        // the grid sits on a transparent surface: dragging on empty space draws a selection box
        _band = new System.Windows.Shapes.Rectangle
        {
            Stroke = Ui.B("Accent"), StrokeThickness = 1, Fill = Ui.Hex("#338B6CFF"), RadiusX = 3, RadiusY = 3,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        var overlay = new Canvas { IsHitTestVisible = false, Children = { _band } };
        _area = new Grid { Background = Brushes.Transparent, Children = { _grid, overlay } };
        _area.MouseLeftButtonDown += Band_Down;
        _area.MouseMove += Band_Move;
        _area.MouseLeftButtonUp += Band_Up;
        var sv = new ScrollViewer { Content = _area, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0) };
        _bodyHost.Children.Add(sv);
        UpdateSummary();
    }

    UIElement EmptyZone()
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var ic = Ui.Icon(Icons.Shelf, 38, Ui.B("Line2"), 1.3);
        ic.HorizontalAlignment = HorizontalAlignment.Center;
        sp.Children.Add(ic);
        sp.Children.Add(new TextBlock { Text = Loc.T("shelf.empty.title"), FontFamily = Ui.Font, FontSize = 13, Foreground = Ui.B("Text"), FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 4) });
        sp.Children.Add(new TextBlock { Text = Loc.T("shelf.empty.body"), FontFamily = Ui.Font, FontSize = 11.5, Foreground = Ui.B("TextFaint"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 290 });
        var zone = new Border
        {
            Child = sp, Margin = new Thickness(16, 12, 16, 16), CornerRadius = new CornerRadius(12),
            BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1.5), Background = Ui.Hex("#0C8B6CFF"),
        };
        // dashed outline
        zone.BorderBrush = new DrawingBrush
        {
            Viewport = new Rect(0, 0, 12, 12), ViewportUnits = BrushMappingMode.Absolute, TileMode = TileMode.Tile,
            Drawing = new GeometryDrawing(Ui.B("Line2"), null, new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 6, 6)), new RectangleGeometry(new Rect(6, 6, 6, 6)) } }),
        };
        return zone;
    }

    Border Tile(string path)
    {
        bool exists = File.Exists(path) || Directory.Exists(path);
        var name = Path.GetFileName(path.TrimEnd('\\'));
        if (string.IsNullOrEmpty(name)) name = path;
        var img = new Image { Width = 36 * _k, Height = 36 * _k, Stretch = Stretch.Uniform, Source = exists ? Thumb(path) : null };
        var picture = new Border { Height = 46 * _k, Child = img, Margin = new Thickness(0, 7 * _k, 0, 4 * _k) };
        if (exists && ImageExt.Contains(Path.GetExtension(path).ToLowerInvariant()) && img.Source != null)
            picture.Child = Photo(img.Source, path);
        else if (exists && File.Exists(path))
            LoadShellThumb(path, picture);
        var label = new TextBlock
        {
            Text = name, FontFamily = Ui.Font, FontSize = _k < 1 ? 9.5 : 10.5, Foreground = exists ? Ui.B("Text") : Ui.B("TextFaint"),
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = _k < 0.7 ? 14 : 28, Margin = new Thickness(4, 0, 4, 6 * _k),
        };
        var sp = new StackPanel { Children = { picture, label } };
        var check = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Ui.B("Accent"), Child = Ui.Glyph(Ui.GCheck, 8, Brushes.White),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 5, 0), Visibility = Visibility.Collapsed,
        };
        var tile = new Border
        {
            Child = new Grid { Children = { sp, check } }, Background = Ui.B("Card"), CornerRadius = new CornerRadius(9), Margin = new Thickness(3),
            BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand,
            ToolTip = exists ? path : Loc.F("shelf.missing", path), Opacity = exists ? 1 : 0.5, Tag = check,
        };
        _tiles[path] = tile;
        tile.MouseEnter += (_, _) => { if (!_selected.Contains(path)) tile.Background = Ui.B("CardHover"); };
        tile.MouseLeave += (_, _) => Paint(path);
        tile.MouseLeftButtonUp += (_, e) =>
        {
            if (_dragStarted) return;
            e.Handled = true;
            if (e.ClickCount >= 2) { Notice.Open(path); return; }
            Click(path);
        };
        HookDrag(tile, () => _selected.Contains(path) ? Paths(all: false) : new List<string> { path });
        var m = new ContextMenu();
        void Add(string t, Action a) { var mi = new MenuItem { Header = t }; mi.Click += (_, _) => a(); m.Items.Add(mi); }
        Add(Loc.T("common.open"), () => Notice.Open(path));
        Add(Loc.T("shelf.reveal"), () => RevealOne(path));
        Add(Loc.T("shelf.copyPath"), () => AppRef.CopyText(path));
        m.Items.Add(new Separator());
        Add(Loc.T("shelf.remove"), () => AppRef.RemoveFromShelf(new[] { path }));
        tile.ContextMenu = m;
        Paint(path);
        return tile;
    }

    static readonly string[] VideoExt = { ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".3gp", ".ts", ".flv" };
    static bool IsVideo(string p) => VideoExt.Contains(Path.GetExtension(p).ToLowerInvariant());
    /// <summary>Thumbnails Windows made for this window (videos, PDFs, documents…); thrown away when the shelf closes.</summary>
    static readonly Dictionary<string, BitmapSource> _shellThumbs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A rounded picture frame; videos get a small play badge.</summary>
    FrameworkElement Photo(ImageSource src, string path)
    {
        bool doc = !IsVideo(path) && !ImageExt.Contains(Path.GetExtension(path).ToLowerInvariant());
        var frame = new Border
        {
            Width = 66 * _k, Height = 44 * _k, CornerRadius = new CornerRadius(6),
            Background = new ImageBrush(src) { Stretch = doc ? Stretch.Uniform : Stretch.UniformToFill },
        };
        if (!IsVideo(path)) return frame;
        var play = new Border
        {
            Width = 18 * _k + 2, Height = 18 * _k + 2, CornerRadius = new CornerRadius(10), Background = Ui.Hex("#B0101122"),
            Child = Ui.Glyph(Ui.GPlay, 8 * _k + 1, Brushes.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        return new Grid { Width = frame.Width, Height = frame.Height, Children = { frame, play } };
    }

    /// <summary>Asks Windows for the file's thumbnail on a worker thread (the same one Explorer shows) and swaps it in.</summary>
    void LoadShellThumb(string path, Border picture)
    {
        if (_shellThumbs.TryGetValue(path, out var cached)) { picture.Child = Photo(cached, path); return; }
        Task.Run(() => ShellThumb(path, 200)).ContinueWith(t =>
        {
            var src = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
            if (src == null || Panel == null) return;
            _shellThumbs[path] = src;
            if (picture.IsLoaded || picture.Parent != null) picture.Child = Photo(src, path);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Paint(string path)
    {
        if (!_tiles.TryGetValue(path, out var t)) return;
        bool on = _selected.Contains(path);
        t.BorderBrush = on ? Ui.B("Accent") : Ui.B("Line");
        t.Background = on ? Ui.B("AccentSoft") : t.IsMouseOver ? Ui.B("CardHover") : Ui.B("Card");
        ((Border)t.Tag).Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    void UpdateSummary()
    {
        if (_summary == null) return;
        int n = AppRef.Shelf.Count;
        long bytes = 0;
        foreach (var p in AppRef.Shelf) try { if (File.Exists(p)) bytes += new FileInfo(p).Length; } catch { }
        _summary.Text = n == 0 ? Loc.T("shelf.summary.empty")
            : _selected.Count > 0 ? Loc.F("shelf.summary.sel", _selected.Count, n)
            : Loc.F("shelf.summary", n, Size(bytes));
        bool any = n > 0;
        foreach (var b in new[] { _reveal, _copy, _remove }) if (b != null) b.Opacity = any ? 1 : 0.35;
    }

    static string Size(long b) => b < 1024 * 1024 ? (b / 1024.0).ToString("0.#", Loc.Culture) + " KB" : b < 1024L * 1024 * 1024 ? (b / 1024.0 / 1024).ToString("0.#", Loc.Culture) + " MB" : (b / 1024.0 / 1024 / 1024).ToString("0.##", Loc.Culture) + " GB";

    // ---------- selection: click, Ctrl, Shift, box ----------

    Grid _area;
    System.Windows.Shapes.Rectangle _band;
    Point? _bandStart;
    HashSet<string> _bandBase;
    string _anchor;

    /// <summary>Explorer-style: click = only this one, Ctrl = add/remove, Shift = range from the last clicked.</summary>
    void Click(string path)
    {
        var mods = Keyboard.Modifiers;
        var order = AppRef.Shelf;
        if (mods.HasFlag(ModifierKeys.Shift) && _anchor != null && order.Contains(_anchor))
        {
            int a = order.IndexOf(_anchor), b = order.IndexOf(path);
            if (!mods.HasFlag(ModifierKeys.Control)) _selected.Clear();
            for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) _selected.Add(order[i]);
        }
        else if (mods.HasFlag(ModifierKeys.Control))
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

    bool OnTile(DependencyObject d)
    {
        while (d != null && d != _area)
        {
            if (d is Border b && _tiles.ContainsValue(b)) return true;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    void Band_Down(object sender, MouseButtonEventArgs e)
    {
        if (OnTile(e.OriginalSource as DependencyObject)) return;
        _bandStart = e.GetPosition(_area);
        _bandBase = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? new HashSet<string>(_selected, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _area.CaptureMouse();
        e.Handled = true;
    }

    void Band_Move(object sender, MouseEventArgs e)
    {
        if (_bandStart == null || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(_area);
        var r = new Rect(_bandStart.Value, p);
        if (r.Width < 3 && r.Height < 3) return;
        _band.Visibility = Visibility.Visible;
        Canvas.SetLeft(_band, r.X); Canvas.SetTop(_band, r.Y);
        _band.Width = r.Width; _band.Height = r.Height;
        _selected.Clear();
        _selected.UnionWith(_bandBase);
        foreach (var kv in _tiles)
        {
            var b = kv.Value.TransformToAncestor(_area).TransformBounds(new Rect(kv.Value.RenderSize));
            if (b.IntersectsWith(r)) _selected.Add(kv.Key);
        }
        PaintAll();
    }

    void Band_Up(object sender, MouseButtonEventArgs e)
    {
        if (_bandStart == null) return;
        bool click = _band.Visibility != Visibility.Visible;
        _bandStart = null;
        _band.Visibility = Visibility.Collapsed;
        _area.ReleaseMouseCapture();
        if (click && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { _selected.Clear(); PaintAll(); } // click on empty space
    }

    public override void KeyDown(KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.A && Keyboard.Modifiers == ModifierKeys.Control) { _selected.UnionWith(AppRef.Shelf); PaintAll(); e.Handled = true; }
        else if (e.Key == System.Windows.Input.Key.Delete && _selected.Count > 0) { AppRef.RemoveFromShelf(_selected.ToList()); e.Handled = true; }
    }

    // ---------- drag out ----------

    Point _down;
    bool _pressed, _dragStarted;

    void HookDrag(FrameworkElement el, Func<List<string>> files)
    {
        el.PreviewMouseLeftButtonDown += (_, e) => { _down = e.GetPosition(Panel); _pressed = true; _dragStarted = false; };
        el.PreviewMouseLeftButtonUp += (_, _) => { _pressed = false; };
        el.PreviewMouseMove += (_, e) =>
        {
            if (!_pressed || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(Panel);
            if (Math.Abs(p.X - _down.X) < 6 && Math.Abs(p.Y - _down.Y) < 6) return;
            _pressed = false;
            var list = files();
            if (list.Count == 0) return;
            _dragStarted = true;
            var data = new DataObject(DataFormats.FileDrop, list.ToArray());
            // the files "come into the hand": a small stack follows the cursor, the tiles left behind fade
            var ghost = new DragGhost(list);
            ghost.Show();
            foreach (var f in list) if (_tiles.TryGetValue(f, out var t)) t.Opacity = 0.35;
            GiveFeedbackEventHandler follow = (_, ge) => { ghost.Follow(); ge.UseDefaultCursors = true; ge.Handled = true; };
            el.GiveFeedback += follow;
            var result = DragDropEffects.None;
            Panel.KeepOpen++;
            AppRef.ShelfDragging = true;
            try { result = DragDrop.DoDragDrop(el, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
            catch (Exception ex) { App.LogError(ex); }
            finally
            {
                AppRef.ShelfDragging = false;
                Panel.KeepOpen--;
                el.GiveFeedback -= follow;
                ghost.Finish(dropped: result != DragDropEffects.None);
                foreach (var f in list) if (_tiles.TryGetValue(f, out var t)) t.Opacity = 1;
            }
            // a move removes the file from its folder: drop it from the shelf too
            if (list.Any(f => !File.Exists(f) && !Directory.Exists(f))) AppRef.RemoveFromShelf(list.Where(f => !File.Exists(f) && !Directory.Exists(f)));
            Panel.Dispatcher.BeginInvoke(() => _dragStarted = false, System.Windows.Threading.DispatcherPriority.Background);
        };
    }

    /// <summary>The stack of files under the cursor while dragging out of the shelf. Click-through and never focused.</summary>
    sealed class DragGhost : Window
    {
        readonly ScaleTransform _scale = new(0.4, 0.4);

        public DragGhost(List<string> files)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000; Top = -32000;
            IsHitTestVisible = false;

            var stack = new Grid { Width = 92, Height = 92, RenderTransformOrigin = new Point(0, 0), RenderTransform = _scale };
            var shown = files.Take(3).ToList();
            double[] angle = { -8, 6, 0 };
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                bool photo = ImageExt.Contains(Path.GetExtension(shown[i]).ToLowerInvariant()) || _shellThumbs.ContainsKey(shown[i]);
                var src = _shellThumbs.TryGetValue(shown[i], out var st) ? st : Thumb(shown[i]);
                var card = new Border
                {
                    Width = 64, Height = 64, CornerRadius = new CornerRadius(12), Background = Ui.B("Card"),
                    BorderBrush = Ui.B("Accent"), BorderThickness = new Thickness(1.5),
                    Child = photo
                        ? new Border { CornerRadius = new CornerRadius(10), Background = src == null ? null : new ImageBrush(src) { Stretch = Stretch.UniformToFill } }
                        : new Image { Source = src, Width = 38, Height = 38 },
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = new RotateTransform(shown.Count == 1 ? 0 : angle[i]),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black },
                    Margin = new Thickness(8 + i * 4, 8 + i * 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                };
                stack.Children.Add(card);
            }
            if (files.Count > 1)
            {
                var badge = new Border
                {
                    Child = Ui.Text(files.Count.ToString(), 11, Brushes.White, FontWeights.Bold), Background = Ui.B("Accent"),
                    CornerRadius = new CornerRadius(10), MinWidth = 20, Height = 20, Padding = new Thickness(6, 0, 6, 1),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 2, 0),
                };
                ((TextBlock)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
                stack.Children.Add(badge);
            }
            Content = stack;
            SourceInitialized += (_, _) => { Native.MakeToolWindow(this, noActivate: true); Native.MakeClickThrough(this); Follow(); };
            Loaded += (_, _) =>
            {
                var pop = new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
                _scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                _scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            };
        }

        /// <summary>Keeps the stack just below-right of the cursor (never under it, so drop targets still see the cursor).</summary>
        public void Follow()
        {
            var (x, y) = Native.CursorPos();
            var m = Native.MonitorAt(x, y);
            Native.MovePhysical(this, x + (int)(14 * m.Scale), y + (int)(14 * m.Scale));
        }

        public void Finish(bool dropped)
        {
            var d = TimeSpan.FromMilliseconds(dropped ? 140 : 120);
            var shrink = new DoubleAnimation(dropped ? 0.2 : 0.6, d);
            var fade = new DoubleAnimation(0, d);
            fade.Completed += (_, _) => Close();
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
            BeginAnimation(OpacityProperty, fade);
        }
    }

    // ---------- actions ----------

    void Reveal()
    {
        var list = Paths(all: false);
        if (list.Count == 0) return;
        RevealOne(list[0]);
    }

    static void RevealOne(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { App.LogError(ex); }
    }

    void CopyFiles()
    {
        var list = Paths(all: false);
        if (list.Count == 0) return;
        var col = new System.Collections.Specialized.StringCollection();
        col.AddRange(list.ToArray());
        try { Clipboard.SetFileDropList(col); Panel.Toast(Loc.T("shelf.copied")); } catch (Exception ex) { App.LogError(ex); }
    }

    public override bool AcceptsDrop(IDataObject d) => d.GetDataPresent(DataFormats.FileDrop) && !_dragStarted;
    public override void Dropped(IDataObject d) { if (d.GetData(DataFormats.FileDrop) is string[] f) AppRef.AddToShelf(f); }

    // ---------- thumbnails ----------

    static BitmapSource Thumb(string path)
    {
        if (ImageExt.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri(path);
                bi.DecodePixelWidth = 200;
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { }
        }
        return ShellIcon(path);
    }

    /// <summary>
    /// The thumbnail Windows has for a file (a video frame, a PDF page, a document preview…), or null when there is only
    /// an icon. Thread-safe; the bitmap comes back frozen.
    /// </summary>
    internal static BitmapSource ShellThumb(string path, int size)
    {
        IntPtr hbmp = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
            if (factory == null) return null;
            int hr = factory.GetImage(new SIZE { cx = size, cy = size }, 0x08 /* THUMBNAILONLY */ | 0x01 /* BIGGERSIZEOK */, out hbmp);
            Marshal.ReleaseComObject(factory);
            if (hr != 0 || hbmp == IntPtr.Zero) return null;
            return FromHBitmap(hbmp);
        }
        catch { return null; }
        finally { if (hbmp != IntPtr.Zero) DeleteObject(hbmp); }
    }

    /// <summary>The thumbnail bitmap as a frozen image; Windows' own conversion keeps the row order right.</summary>
    static BitmapSource FromHBitmap(IntPtr hbmp)
    {
        var src = Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        src.Freeze();
        return src;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItemImageFactory factory);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    /// <summary>The 48 px shell icon of a file or folder.</summary>
    internal static BitmapSource ShellIcon(string path)
    {
        try
        {
            var info = new SHFILEINFO();
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x4000 /* SHGFI_SYSICONINDEX */) == IntPtr.Zero) return null;
            var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
            if (SHGetImageList(2 /* SHIL_EXTRALARGE */, ref iid, out var list) != 0 || list == null) return null;
            IntPtr hIcon = IntPtr.Zero;
            list.GetIcon(info.iIcon, 1 /* ILD_TRANSPARENT */, ref hIcon);
            if (hIcon == IntPtr.Zero) return null;
            try
            {
                var b = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                b.Freeze();
                return b;
            }
            finally { DestroyIcon(hIcon); }
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageList
    {
        [PreserveSig] int Add(IntPtr a, IntPtr b, ref int c);
        [PreserveSig] int ReplaceIcon(int a, IntPtr b, ref int c);
        [PreserveSig] int SetOverlayImage(int a, int b);
        [PreserveSig] int Replace(int a, IntPtr b, IntPtr c);
        [PreserveSig] int AddMasked(IntPtr a, int b, ref int c);
        [PreserveSig] int Draw(IntPtr a);
        [PreserveSig] int Remove(int a);
        [PreserveSig] int GetIcon(int i, int flags, ref IntPtr icon);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("shell32.dll", EntryPoint = "#727")] static extern int SHGetImageList(int list, ref Guid iid, out IImageList ppv);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
}
