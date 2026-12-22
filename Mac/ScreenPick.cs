using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Toolbelt;

/// <summary>
/// Full-screen pickers on a frozen copy of every screen: drag a rectangle, or pick one pixel with a magnifier.
/// One window per screen, so mixed Retina setups map exactly to real pixels.
/// </summary>
public static class ScreenPick
{
    public static Task<Pix> SelectRegion(string hint) => Run<Pix>(false, hint);
    public static Task<Color?> PickColor(string hint) => Run<Color?>(true, hint);

    internal static readonly List<Overlay> Open = new();

    static async Task<T> Run<T>(bool color, string hint)
    {
        var shots = await MacCapture.All();
        if (shots.Count == 0) { App.Current.Panel?.Toast(Loc.T("mac.screen.failed")); return default; }
        var tcs = new TaskCompletionSource<object>();
        var (cx, cy) = MacNative.CursorPos();
        foreach (var s in shots) { var w = new Overlay(color, s, hint, tcs); Open.Add(w); w.Cover(); }
        // focus the window under the pointer so Esc works at once
        MacNative.Front(Open.FirstOrDefault(w => Placement.Contains(w.Area, cx, cy)) ?? Open[0]);
        try { return await tcs.Task is T t ? t : default; }
        finally { foreach (var w in Open.ToList()) w.Close(); Open.Clear(); }
    }

    internal sealed class Overlay : Window
    {
        readonly bool _color;
        readonly Pix _img;
        public readonly PixelRect Area;
        readonly TaskCompletionSource<object> _done;
        readonly Avalonia.Controls.Shapes.Path _dim;
        readonly Rectangle _sel;
        readonly Border _sizeTag, _loupe, _loupeSwatch;
        readonly TextBlock _sizeText, _loupeText;
        readonly Image _loupeImg;
        Point? _start;
        Point _last;
        const int Cells = 15;

        public Overlay(bool color, MacCapture.Shot shot, string hint, TaskCompletionSource<object> done)
        {
            _color = color; _img = shot.Image; Area = shot.Bounds; _done = done;
            Ui.Bare(this);
            Background = Brushes.Black;
            Cursor = new Cursor(StandardCursorType.Cross);

            _dim = new Avalonia.Controls.Shapes.Path { Fill = new SolidColorBrush(Color.FromArgb(color ? (byte)30 : (byte)110, 8, 8, 20)), IsHitTestVisible = false };
            _sel = new Rectangle { Stroke = Ui.B("Lavender"), StrokeThickness = 1.5, IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            _sizeText = Ui.Text("", 11.5, Brushes.White, FontWeight.SemiBold);
            _sizeTag = new Border { Child = _sizeText, Background = Ui.B("Accent"), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 3), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false };
            var hintBox = new Border
            {
                Child = Ui.Text(hint, 13), Background = Ui.Hex("#E61B1C33"), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 7, 16, 8),
                Margin = new Thickness(0, 44, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, // below the camera notch
            };
            var root = new Panel { Children = { new Image { Source = _img.ToBitmap(), Stretch = Stretch.Fill }, _dim, _sel, _sizeTag, hintBox } };

            if (color)
            {
                const double size = 135, cell = size / Cells;
                _loupeImg = new Image { Width = size, Height = size, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapInterpolationMode(_loupeImg, BitmapInterpolationMode.None);
                var center = new Rectangle { Width = cell + 2, Height = cell + 2, Stroke = Brushes.White, StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                _loupeSwatch = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), BorderBrush = Ui.Hex("#55FFFFFF"), BorderThickness = new Thickness(1) };
                _loupeText = Ui.Text("", 13, Brushes.White, FontWeight.SemiBold);
                _loupeText.FontFamily = Ui.Mono;
                var info = Ui.Row(8, _loupeSwatch, _loupeText);
                info.Margin = new Thickness(10, 8, 10, 9);
                var glass = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = new Panel { Children = { _loupeImg, center } } };
                _loupe = new Border
                {
                    Child = new StackPanel { Children = { glass, info } }, Background = Ui.Hex("#F21B1C33"), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(5, 5, 5, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, IsVisible = false,
                };
                root.Children.Add(_loupe);
            }
            Content = root;

            SizeChanged += (_, _) => UpdateDim(_start == null ? null : Current());
            PointerPressed += OnDown;
            PointerMoved += OnMove;
            PointerReleased += OnUp;
            KeyDown += OnKey;
        }

        public void Cover()
        {
            Position = Area.Position;
            Width = Area.Width / DesktopScaling; Height = Area.Height / DesktopScaling;
            MacNative.Dress(this, 1000); // before it is shown, so it opens over a full-screen app
            Show();
            Position = Area.Position;
            MacNative.Cover(this, Area);
            UpdateDim(null);
        }

        double Sx => _img.Width / Math.Max(1, Bounds.Width);
        double Sy => _img.Height / Math.Max(1, Bounds.Height);

        void OnDown(object s, PointerPressedEventArgs e)
        {
            if (_color || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _start = _last = e.GetPosition(this);
            e.Pointer.Capture(this);
        }

        void OnMove(object s, PointerEventArgs e)
        {
            _last = e.GetPosition(this);
            if (_color) UpdateLoupe(_last);
            else if (_start != null) UpdateDim(Current());
        }

        Rect Current() => new Rect(_start.Value, _last).Normalize();

        void OnUp(object s, PointerReleasedEventArgs e)
        {
            if (e.InitialPressMouseButton == MouseButton.Right) { _done.TrySetResult(null); return; }
            _last = e.GetPosition(this);
            if (_color) { _done.TrySetResult(ColorAt(_last)); return; }
            if (_start == null) return;
            e.Pointer.Capture(null);
            var r = Current();
            _start = null;
            int w = (int)Math.Round(r.Width * Sx), h = (int)Math.Round(r.Height * Sy);
            if (w < 6 || h < 6) { UpdateDim(null); return; } // a click, not a drag
            _done.TrySetResult(_img.Crop((int)Math.Round(r.X * Sx), (int)Math.Round(r.Y * Sy), w, h));
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { _done.TrySetResult(null); e.Handled = true; }
            else if (_color && e.Key is Key.Enter or Key.Space) { _done.TrySetResult(ColorAt(_last)); e.Handled = true; }
        }

        void UpdateDim(Rect? sel)
        {
            var full = new RectangleGeometry(new Rect(Bounds.Size));
            bool on = sel != null && !_color;
            _sel.IsVisible = _sizeTag.IsVisible = on;
            if (!on) { _dim.Data = full; return; }
            var r = sel.Value;
            _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(r));
            _sel.Margin = new Thickness(r.X, r.Y, 0, 0);
            _sel.Width = r.Width; _sel.Height = r.Height;
            _sizeText.Text = $"{(int)(r.Width * Sx)} × {(int)(r.Height * Sy)}";
            _sizeTag.Margin = new Thickness(r.X, r.Y > 30 ? r.Y - 26 : r.Bottom + 6, 0, 0);
        }

        Color ColorAt(Point p)
        {
            int x = Math.Clamp((int)(p.X * Sx), 0, _img.Width - 1), y = Math.Clamp((int)(p.Y * Sy), 0, _img.Height - 1), i = (y * _img.Width + x) * 4;
            return Color.FromRgb(_img.Bgra[i + 2], _img.Bgra[i + 1], _img.Bgra[i]);
        }

        void UpdateLoupe(Point p)
        {
            _loupe.IsVisible = true;
            int half = Cells / 2;
            int x0 = Math.Clamp((int)(p.X * Sx) - half, 0, Math.Max(0, _img.Width - Cells)), y0 = Math.Clamp((int)(p.Y * Sy) - half, 0, Math.Max(0, _img.Height - Cells));
            (_loupeImg.Source as Bitmap)?.Dispose();
            _loupeImg.Source = _img.Crop(x0, y0, Cells, Cells).ToBitmap();
            var c = ColorAt(p);
            _loupeSwatch.Background = new SolidColorBrush(c);
            _loupeText.Text = ColorText.Hex(c);
            double lx = p.X + 22, ly = p.Y + 22;
            const double lw = 147, lh = 185;
            if (lx + lw > Bounds.Width) lx = p.X - 22 - lw;
            if (ly + lh > Bounds.Height) ly = p.Y - 22 - lh;
            _loupe.Margin = new Thickness(lx, ly, 0, 0);
        }
    }
}
