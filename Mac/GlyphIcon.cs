using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Toolbelt;

/// <summary>
/// The small symbols, drawn by the app itself (24×24 grid). The shared code names them by the Windows icon font's character
/// codes; that font may not be shipped with a Mac app.
/// </summary>
public sealed class GlyphIcon : Control
{
    readonly string _glyph;
    readonly double _size;
    IBrush _brush;
    public IBrush Brush { get => _brush; set { _brush = value; InvalidateVisual(); } }

    public GlyphIcon(string glyph, double size, IBrush brush) { _glyph = glyph; _size = size; _brush = brush; Width = Height = size; IsHitTestVisible = false; }

    protected override Size MeasureOverride(Size availableSize) => new(_size, _size);

    public override void Render(DrawingContext dc)
    {
        double s = _size / 24;
        using (dc.PushTransform(Matrix.CreateScale(s, s)))
        {
            var geo = Geo(_glyph);
            dc.DrawGeometry(_glyph == Ui.GPlay ? _brush : null, new Pen(_brush, _size <= 11 ? 2.6 : _size <= 14 ? 2.1 : 1.8, null, PenLineCap.Round, PenLineJoin.Round), geo);
        }
    }

    static readonly Dictionary<string, Geometry> Cache = new();
    static Geometry Geo(string g) => Cache.TryGetValue(g, out var x) ? x : Cache[g] = Geometry.Parse(Paths[g]);
    internal static bool Known(string g) => Paths.ContainsKey(g);

    const string Circle = "M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12";

    static readonly Dictionary<string, string> Paths = new()
    {
        [Ui.GCopy] = "M9,9 H20 V20 H9 Z M15,9 V4 H4 V15 H9",
        [Ui.GPin] = "M9,4 H15 L14.3,10.2 L18,14 H6 L9.7,10.2 Z M12,14 V20.5",
        [Ui.GUnpin] = "M9,4 H15 L14.3,10.2 L18,14 H6 L9.7,10.2 Z M12,14 V20.5 M4,4 L20,20",
        [Ui.GDelete] = "M4,6.5 H20 M9,6.5 V4 H15 V6.5 M6,6.5 L7,20 H17 L18,6.5 M10,10.5 V16 M14,10.5 V16",
        [Ui.GSearch] = "M18,11 A7,7 0 1 1 4,11 A7,7 0 1 1 18,11 M16,16 L21,21",
        [Ui.GClose] = "M5,5 L19,19 M19,5 L5,19",
        [Ui.GLink] = "M10,14 A4.5,4.5 0 0 1 10,7.6 L12.6,5 A4.5,4.5 0 0 1 19,11.4 L17.3,13.1 M14,10 A4.5,4.5 0 0 1 14,16.4 L11.4,19 A4.5,4.5 0 0 1 5,12.6 L6.7,10.9",
        [Ui.GDoc] = "M14,3 H6 A2,2 0 0 0 4,5 V19 A2,2 0 0 0 6,21 H18 A2,2 0 0 0 20,19 V9 Z M14,3 V9 H20 M8,13 H16 M8,17 H13",
        [Ui.GFolder] = "M3,7 V18 A2,2 0 0 0 5,20 H19 A2,2 0 0 0 21,18 V9 A2,2 0 0 0 19,7 H12 L10,4 H5 A2,2 0 0 0 3,6 Z",
        [Ui.GFiles] = "M8,3 H15 L20,8 V17 H8 Z M4,7 V21 H16",
        [Ui.GOpen] = "M14,4 H20 V10 M20,4 L11,13 M18,14 V18 A2,2 0 0 1 16,20 H6 A2,2 0 0 1 4,18 V8 A2,2 0 0 1 6,6 H10",
        [Ui.GAdd] = "M12,5 V19 M5,12 H19",
        [Ui.GRefresh] = "M20,5 V10 H15 M4,19 V14 H9 M5.2,9.5 A7.5,7.5 0 0 1 18.5,7.5 L20,10 M18.8,14.5 A7.5,7.5 0 0 1 5.5,16.5 L4,14",
        [Ui.GSettings] = "M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12 M10.3,3 H13.7 L14.3,5.6 L16.7,7 L19.2,6.2 L20.9,9.1 L19,11 V13 L20.9,14.9 L19.2,17.8 L16.7,17 L14.3,18.4 L13.7,21 H10.3 L9.7,18.4 L7.3,17 L4.8,17.8 L3.1,14.9 L5,13 V11 L3.1,9.1 L4.8,6.2 L7.3,7 L9.7,5.6 Z",
        [Ui.GPicture] = "M5,4 H19 A2,2 0 0 1 21,6 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 V6 A2,2 0 0 1 5,4 Z M10,9 A1.5,1.5 0 1 1 7,9 A1.5,1.5 0 1 1 10,9 M4,19 L10,13 L13,16 L16,13 L21,18",
        [Ui.GCheck] = "M4,12.5 L9.5,18 L20,6.5",
        [Ui.GPause] = "M8,5 V19 M16,5 V19",
        [Ui.GPlay] = "M8,5 L18,12 L8,19 Z",
        [Ui.GSave] = "M12,4 V15 M7,10.5 L12,15.5 L17,10.5 M5,20 H19",
        [Ui.GSelect] = "M4,8 V5 A1,1 0 0 1 5,4 H8 M16,4 H19 A1,1 0 0 1 20,5 V8 M20,16 V19 A1,1 0 0 1 19,20 H16 M8,20 H5 A1,1 0 0 1 4,19 V16",
        [Ui.GScreen] = "M5,4 H19 A2,2 0 0 1 21,6 V14 A2,2 0 0 1 19,16 H5 A2,2 0 0 1 3,14 V6 A2,2 0 0 1 5,4 Z M12,16 V20 M8,20 H16",
        [Ui.GInfo] = Circle + " M12,11 V16.5 M12,7.6 H12.1",
        [Ui.GChevron] = "M5,9 L12,16 L19,9",
        [Ui.GLock] = "M6,11 H18 V20 H6 Z M8,11 V8 A4,4 0 0 1 16,8 V11",
        [Ui.GBack] = "M20,12 H4 M11,5 L4,12 L11,19",
        [Ui.GDownload] = "M12,4 V15 M7,10.5 L12,15.5 L17,10.5 M5,20 H19",
    };
}
