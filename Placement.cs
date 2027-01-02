#if MAC
using Int32Rect = Avalonia.PixelRect;
#else
using System.Windows;
#endif

namespace Toolbelt;

/// <summary>
/// Where the dock, the tool windows and the drop strip go (shared by both systems). Plain arithmetic in the system's own
/// screen units: physical pixels on Windows, points on a Mac (scale 1).
/// </summary>
public static class Placement
{
    public static bool Contains(Int32Rect r, int x, int y) => x >= r.X && y >= r.Y && x < r.X + r.Width && y < r.Y + r.Height;

    /// <summary>The dock window's top-left corner. <paramref name="margin"/> is the room for its shadow; the rail ends up 6 units from the edge.</summary>
    public static (int X, int Y) Dock(DockEdge edge, double offset, Int32Rect w, int pw, int ph, double margin, double sc)
    {
        int gap = (int)Math.Round((6 - margin) * sc);
        double t = Math.Clamp(offset, 0, 1);
        int x, y;
        switch (edge)
        {
            case DockEdge.Left:
                x = w.X + gap; y = w.Y + (int)((w.Height - ph) * t); break;
            case DockEdge.Bottom:
                y = w.Y + w.Height - ph - gap; x = w.X + (int)((w.Width - pw) * t); break;
            default:
                x = w.X + w.Width - pw - gap; y = w.Y + (int)((w.Height - ph) * t); break;
        }
        y = Math.Clamp(y, w.Y - (int)(margin * sc), w.Y + w.Height - ph + (int)(margin * sc));
        return (x, y);
    }

    /// <summary>The dock was dropped somewhere: the nearest of left / right / bottom, and how far along that edge.</summary>
    public static (DockEdge Edge, double Offset) Snap(Int32Rect r, Int32Rect w)
    {
        int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        double dl = cx - w.X, dr = w.X + w.Width - cx, db = w.Y + w.Height - cy;
        var edge = dl < dr ? DockEdge.Left : DockEdge.Right;
        if (db < Math.Min(dl, dr)) edge = DockEdge.Bottom;
        return (edge, edge == DockEdge.Bottom
            ? Math.Clamp((r.X - w.X) / (double)Math.Max(1, w.Width - r.Width), 0, 1)
            : Math.Clamp((r.Y - w.Y) / (double)Math.Max(1, w.Height - r.Height), 0, 1));
    }

    /// <summary>
    /// A tool window beside the dock's rail, inside the work area. <paramref name="keepTop"/> / <paramref name="keepBottom"/>
    /// hold its top edge (bottom edge for a bottom dock) in place while the content grows, so the header never jumps.
    /// </summary>
    public static (int X, int Y) Panel(DockEdge edge, Int32Rect rail, int pw, int ph, Int32Rect w, double padding, double sc, int? keepTop = null, int? keepBottom = null)
    {
        int pad = (int)Math.Round(padding * sc), gap = (int)Math.Round(10 * sc);
        int x, y;
        switch (edge)
        {
            case DockEdge.Left:
                x = rail.X + rail.Width + gap - pad; y = rail.Y + rail.Height / 2 - ph / 2; break;
            case DockEdge.Bottom:
                y = rail.Y - gap - ph + pad; x = rail.X + rail.Width / 2 - pw / 2; break;
            default:
                x = rail.X - gap - pw + pad; y = rail.Y + rail.Height / 2 - ph / 2; break;
        }
        if (edge == DockEdge.Bottom && keepBottom != null) y = keepBottom.Value - ph;
        else if (edge != DockEdge.Bottom && keepTop != null) y = keepTop.Value;
        x = Math.Clamp(x, w.X - pad, Math.Max(w.X - pad, w.X + w.Width - pw + pad));
        y = Math.Clamp(y, w.Y - pad, Math.Max(w.Y - pad, w.Y + w.Height - ph + pad));
        return (x, y);
    }

    /// <summary>
    /// The phone's screen beside the tool window, on the side away from the dock (the other side if there is no room).
    /// <paramref name="card"/> is the tool window without its shadow.
    /// </summary>
    public static (int X, int Y) Beside(DockEdge edge, Int32Rect card, int pw, int ph, Int32Rect w, double sc)
    {
        int gap = (int)Math.Round(12 * sc), left = card.X - gap - pw, right = card.X + card.Width + gap;
        bool fitsLeft = left >= w.X, fitsRight = right + pw <= w.X + w.Width;
        bool toLeft = edge == DockEdge.Right ? fitsLeft || !fitsRight : !fitsRight && fitsLeft;
        int x = Math.Clamp(toLeft ? left : right, w.X, Math.Max(w.X, w.X + w.Width - pw));
        int y = Math.Clamp(card.Y + card.Height / 2 - ph / 2, w.Y, Math.Max(w.Y, w.Y + w.Height - ph));
        return (x, y);
    }

    /// <summary>How large the phone's screen is shown: up to 760 units tall, never more than the room beside the tool window.</summary>
    public static (int W, int H) PhoneSize(double ratio, Int32Rect card, Int32Rect w, double sc)
    {
        double room = Math.Max(card.X - w.X, w.X + w.Width - card.X - card.Width) - 24 * sc;
        double h = Math.Min(760 * sc, w.Height - 24 * sc);
        if (h * ratio > room) h = room / ratio;
        h = Math.Max(h, 200 * sc);
        return ((int)Math.Round(h * ratio), (int)Math.Round(h));
    }

    /// <summary>The strip along the dock edge where a drag wakes the shelf target.</summary>
    public static Int32Rect DropStrip(DockEdge edge, Int32Rect w, double sc)
    {
        int depth = (int)(140 * sc);
        return edge switch
        {
            DockEdge.Left => new Int32Rect(w.X, w.Y, depth, w.Height),
            DockEdge.Bottom => new Int32Rect(w.X, w.Y + w.Height - depth, w.Width, depth),
            _ => new Int32Rect(w.X + w.Width - depth, w.Y, depth, w.Height),
        };
    }
}
