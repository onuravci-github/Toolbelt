using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Toolbelt;

/// <summary>
/// Full-screen pickers on a frozen copy of every monitor: drag a rectangle, or pick one pixel with a magnifier.
/// One window per monitor, so mixed-DPI setups map exactly to real pixels.
/// </summary>
public static class ScreenPick
{
    public sealed record Region(BitmapSource Image, Int32Rect Rect);

    public static Task<Region> SelectRegion(string hint) => Run<Region>(OverlayMode.Region, hint);
    public static Task<Color?> PickColor(string hint) => Run<Color?>(OverlayMode.Color, hint);

    /// <summary>The whole monitor under the cursor.</summary>
    public static BitmapSource CaptureMonitorAtCursor()
    {
        var m = Native.MonitorAtCursor();
        return Native.CaptureScreen(m.Bounds);
    }

    static async Task<T> Run<T>(OverlayMode mode, string hint)
    {
        var mons = Native.Monitors();
        var shots = mons.Select(m => Native.CaptureScreen(m.Bounds)).ToList();
        var tcs = new TaskCompletionSource<object>();
        var wins = new List<OverlayWindow>();
        var cursor = Native.CursorPos();
        for (int i = 0; i < mons.Count; i++)
        {
            var w = new OverlayWindow(mode, shots[i], mons[i], hint, tcs);
            wins.Add(w);
            w.Show();
        }
        // focus the window under the cursor so Esc works at once
        var under = wins.FirstOrDefault(w => w.Contains(cursor.X, cursor.Y)) ?? wins.FirstOrDefault();
        under?.Activate();
        object r;
        try { r = await tcs.Task; }
        finally { foreach (var w in wins) w.Close(); }
        return r is T t ? t : default;
    }

    enum OverlayMode { Region, Color }

    sealed class OverlayWindow : Window
    {
        readonly OverlayMode _mode;
        readonly BitmapSource _img;
        readonly Native.Monitor _mon;
        readonly TaskCompletionSource<object> _done;
        readonly Grid _root = new();
        readonly System.Windows.Shapes.Path _dim;
        readonly Rectangle _sel;
        readonly Border _sizeTag;
        readonly TextBlock _sizeText;
        readonly Border _loupe;
        readonly Image _loupeImg;
        readonly Border _loupeSwatch;
        readonly TextBlock _loupeText;
        readonly byte[] _px;
        Point? _start;
        const int LoupeCells = 15;

        public OverlayWindow(OverlayMode mode, BitmapSource img, Native.Monitor mon, string hint, TaskCompletionSource<object> done)
        {
            _mode = mode; _img = img; _mon = mon; _done = done;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000; Top = -32000; Width = 200; Height = 200;
            Background = Brushes.Black;
            Cursor = Cursors.Cross;
            FontFamily = Ui.Font;

            _px = new byte[img.PixelWidth * img.PixelHeight * 4];
            img.CopyPixels(_px, img.PixelWidth * 4, 0);

            _root.Children.Add(new Image { Source = img, Stretch = Stretch.Fill });
            _dim = new System.Windows.Shapes.Path { Fill = new SolidColorBrush(Color.FromArgb(mode == OverlayMode.Region ? (byte)110 : (byte)30, 8, 8, 20)), IsHitTestVisible = false };
            _root.Children.Add(_dim);
            _sel = new Rectangle
            {
                Stroke = Ui.B("Lavender"), StrokeThickness = 1.5, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            _root.Children.Add(_sel);
            _sizeText = Ui.Text("", 11.5, Brushes.White, FontWeights.SemiBold);
            _sizeTag = new Border
            {
                Child = _sizeText, Background = Ui.B("Accent"), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 3),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
            };
            _root.Children.Add(_sizeTag);

            // hint at the top
            var hintBox = new Border
            {
                Child = Ui.Text(hint, 13, Ui.B("Text")), Background = Ui.Hex("#E61B1C33"), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 7, 16, 8), Margin = new Thickness(0, 26, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            };
            _root.Children.Add(hintBox);

            if (mode == OverlayMode.Color)
            {
                _loupeImg = new Image { Width = 135, Height = 135, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(_loupeImg, BitmapScalingMode.NearestNeighbor);
                var cell = 135.0 / LoupeCells;
                var center = new Rectangle { Width = cell + 2, Height = cell + 2, Stroke = Brushes.White, StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                _loupeSwatch = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), BorderBrush = Ui.Hex("#55FFFFFF"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) };
                _loupeText = Ui.Text("", 13, Brushes.White, FontWeights.SemiBold);
                _loupeText.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                var info = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 10, 9), Children = { _loupeSwatch, _loupeText } };
                var lg = new Grid { Children = { _loupeImg, center } };
                lg.Clip = new RectangleGeometry(new Rect(0, 0, 135, 135), 10, 10);
                _loupe = new Border
                {
                    Child = new StackPanel { Children = { lg, info } }, Background = Ui.Hex("#F21B1C33"), BorderBrush = Ui.B("Line2"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(5, 5, 5, 0),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed,
                };
                _root.Children.Add(_loupe);
            }
            Content = _root;

            SourceInitialized += (_, _) => Native.MakeToolWindow(this);
            Loaded += (_, _) =>
            {
                Native.PlacePhysical(this, _mon.Bounds);
                Dispatcher.BeginInvoke(() => { Native.PlacePhysical(this, _mon.Bounds); UpdateDim(null); }, System.Windows.Threading.DispatcherPriority.Loaded);
            };
            SizeChanged += (_, _) => UpdateDim(_start == null ? null : CurrentRect());
            MouseLeftButtonDown += OnDown;
            MouseMove += OnMove;
            MouseLeftButtonUp += OnUp;
            MouseRightButtonUp += (_, _) => _done.TrySetResult(null);
            KeyDown += OnKey;
        }

        public bool Contains(int x, int y) => x >= _mon.Bounds.X && y >= _mon.Bounds.Y && x < _mon.Bounds.X + _mon.Bounds.Width && y < _mon.Bounds.Y + _mon.Bounds.Height;

        double Sx => _img.PixelWidth / Math.Max(1, ActualWidth);
        double Sy => _img.PixelHeight / Math.Max(1, ActualHeight);
        Point _last;

        void OnDown(object s, MouseButtonEventArgs e)
        {
            if (_mode == OverlayMode.Color) return;
            _start = e.GetPosition(this);
            _last = _start.Value;
            CaptureMouse();
        }

        void OnMove(object s, MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            _last = p;
            if (_mode == OverlayMode.Color) { UpdateLoupe(p); return; }
            if (_start != null) UpdateDim(CurrentRect());
        }

        Rect CurrentRect() => new(new Point(Math.Min(_start.Value.X, _last.X), Math.Min(_start.Value.Y, _last.Y)),
                                  new Point(Math.Max(_start.Value.X, _last.X), Math.Max(_start.Value.Y, _last.Y)));

        void OnUp(object s, MouseButtonEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_mode == OverlayMode.Color)
            {
                _done.TrySetResult(ColorAt(p));
                return;
            }
            if (_start == null) return;
            ReleaseMouseCapture();
            _last = p;
            var r = CurrentRect();
            _start = null;
            int x = (int)Math.Round(r.X * Sx), y = (int)Math.Round(r.Y * Sy);
            int w = (int)Math.Round(r.Width * Sx), h = (int)Math.Round(r.Height * Sy);
            if (w < 6 || h < 6) { UpdateDim(null); return; } // a click, not a drag
            x = Math.Clamp(x, 0, _img.PixelWidth - 1); y = Math.Clamp(y, 0, _img.PixelHeight - 1);
            w = Math.Min(w, _img.PixelWidth - x); h = Math.Min(h, _img.PixelHeight - y);
            var crop = new CroppedBitmap(_img, new Int32Rect(x, y, w, h));
            crop.Freeze();
            _done.TrySetResult(new Region(crop, new Int32Rect(_mon.Bounds.X + x, _mon.Bounds.Y + y, w, h)));
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { _done.TrySetResult(null); e.Handled = true; }
            else if (_mode == OverlayMode.Color && (e.Key == Key.Enter || e.Key == Key.Space)) { _done.TrySetResult(ColorAt(_last)); e.Handled = true; }
        }

        void UpdateDim(Rect? sel)
        {
            var full = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
            if (sel == null || _mode == OverlayMode.Color)
            {
                _dim.Data = full;
                _sel.Visibility = Visibility.Collapsed;
                _sizeTag.Visibility = Visibility.Collapsed;
                return;
            }
            var r = sel.Value;
            _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(r));
            _sel.Visibility = Visibility.Visible;
            _sel.Margin = new Thickness(r.X, r.Y, 0, 0);
            _sel.Width = r.Width; _sel.Height = r.Height;
            _sizeTag.Visibility = Visibility.Visible;
            _sizeText.Text = $"{(int)(r.Width * Sx)} × {(int)(r.Height * Sy)}";
            double ty = r.Y > 30 ? r.Y - 26 : r.Bottom + 6;
            _sizeTag.Margin = new Thickness(r.X, ty, 0, 0);
        }

        Color ColorAt(Point p)
        {
            int x = Math.Clamp((int)(p.X * Sx), 0, _img.PixelWidth - 1), y = Math.Clamp((int)(p.Y * Sy), 0, _img.PixelHeight - 1);
            int i = (y * _img.PixelWidth + x) * 4;
            return Color.FromRgb(_px[i + 2], _px[i + 1], _px[i]);
        }

        void UpdateLoupe(Point p)
        {
            _loupe.Visibility = Visibility.Visible;
            int cx = (int)(p.X * Sx), cy = (int)(p.Y * Sy), half = LoupeCells / 2;
            int x0 = Math.Clamp(cx - half, 0, Math.Max(0, _img.PixelWidth - LoupeCells));
            int y0 = Math.Clamp(cy - half, 0, Math.Max(0, _img.PixelHeight - LoupeCells));
            _loupeImg.Source = new CroppedBitmap(_img, new Int32Rect(x0, y0, Math.Min(LoupeCells, _img.PixelWidth), Math.Min(LoupeCells, _img.PixelHeight)));
            var c = ColorAt(p);
            _loupeSwatch.Background = new SolidColorBrush(c);
            _loupeText.Text = ColorText.Hex(c);
            double lx = p.X + 22, ly = p.Y + 22, lw = 147, lh = 185;
            if (lx + lw > ActualWidth) lx = p.X - 22 - lw;
            if (ly + lh > ActualHeight) ly = p.Y - 22 - lh;
            _loupe.Margin = new Thickness(lx, ly, 0, 0);
        }
    }
}

public static class ColorText
{
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    public static string Rgb(Color c) => $"rgb({c.R}, {c.G}, {c.B})";
    public static string Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, h = 0, s = 0;
        if (max != min)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h *= 60;
        }
        return $"hsl({Math.Round(h)}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)";
    }
    public static string HslShort(Color c) => Hsl(c).Replace("hsl(", "").Replace(")", "").Replace(",", "");
    public static bool TryParse(string s, out Color c)
    {
        c = default;
        s = s?.Trim().TrimStart('#') ?? "";
        if (s.Length == 3) s = string.Concat(s.Select(ch => $"{ch}{ch}"));
        if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
        c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
    /// <summary>Readable text colour on top of c.</summary>
    public static Brush On(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 150 ? Ui.Hex("#1A1B2E") : Brushes.White;
}
