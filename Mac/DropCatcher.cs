using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>
/// Notices a file drag toward the dock edge without watching the mouse: a light timer on a worker thread reads the button state
/// a few times a second (no permission needed), and only while the button is down also the pointer.
/// </summary>
public sealed class DragWatcher : IDisposable
{
    readonly Timer _timer;
    bool _pressed;
    volatile bool _fired;
    int _downX, _downY;
    int? _dragsBefore; // main thread only, like everything of AppKit

    /// <summary>The strip near the dock edge that counts as "near".</summary>
    public PixelRect Zone;
    /// <summary>Something is dragged near the edge; arguments: where the button went down.</summary>
    public event Action<int, int> NearEdge;
    public event Action Released;

    public DragWatcher() { _timer = new Timer(_ => { try { Tick(); } catch (Exception e) { App.LogError(e); } }, null, 500, 70); }

    void Tick()
    {
        if (!MacNative.LeftDown)
        {
            if (_pressed && _fired) Dispatcher.UIThread.Post(() => Released?.Invoke());
            _pressed = false;
            return;
        }
        var (x, y) = MacNative.CursorPos();
        if (!_pressed) { _pressed = true; _fired = false; _downX = x; _downY = y; Dispatcher.UIThread.Post(() => _dragsBefore = Drags()); return; }
        if (_fired || Math.Abs(x - _downX) + Math.Abs(y - _downY) < 20 || !Placement.Contains(Zone, x, y)) return;
        int dx = _downX, dy = _downY;
        Dispatcher.UIThread.Post(() =>
        {
            // a window being moved, a selection…: nothing is being carried
            if (_fired || _dragsBefore == null || Drags() == _dragsBefore || !MacNative.LeftDown) return;
            _fired = true;
            NearEdge?.Invoke(dx, dy);
        });
    }

    /// <summary>Goes up when a real drag starts anywhere (macOS keeps a separate pasteboard for drags; its content isn't read).</summary>
    static int Drags()
    {
        using var pool = ObjC.Pool.Open();
        return (int)ObjC.Call(ObjC.Call("NSPasteboard", "pasteboardWithName:", ObjC.Str("Apple CFPasteboard drag")), "changeCount");
    }

    public void Dispose() => _timer.Dispose();
}

/// <summary>
/// While something is dragged near the dock edge: a thin invisible band at the very screen edge notices a file drag, then the
/// shelf tab appears from under the dock. Both are separate windows of exactly their own size, so drops meant for the windows
/// next to them are never taken.
/// </summary>
public sealed class DropCatcher
{
    const double BandSize = 20, Visible = 38, Along = 136;
    readonly Target _band, _tab;
    readonly Border _zone;
    readonly Control _icon;
    public event Action<List<string>> FilesDropped;
    public event Action Entered, Exited;

    public bool IsArmed => _band.IsVisible;
    public bool ZoneShown => _tab.IsVisible;

    /// <summary>A small window that takes files.</summary>
    sealed class Target : Window
    {
        public Target(Control content, DropCatcher owner)
        {
            Ui.Bare(this);
            ShowActivated = false;
            Content = content;
            DragDrop.SetAllowDrop(this, true);
            void Over(object s, DragEventArgs e) { e.DragEffects = ToolView.HasFiles(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
            DragDrop.AddDragEnterHandler(this, (s, e) => { Over(s, e); if (e.DragEffects != DragDropEffects.None) owner.Entered?.Invoke(); });
            DragDrop.AddDragOverHandler(this, Over);
            DragDrop.AddDragLeaveHandler(this, (_, _) => owner.Exited?.Invoke());
            DragDrop.AddDropHandler(this, (_, e) => { e.Handled = true; if (ToolView.DroppedFiles(e.DataTransfer) is { Count: > 0 } f) owner.FilesDropped?.Invoke(f); });
        }

        public void At(double x, double y, double w, double h, int level)
        {
            Width = w; Height = h;
            Position = new PixelPoint((int)x, (int)y);
            MacNative.Dress(this, level);
            if (!IsVisible) Show();
            MacNative.Dress(this, level);
            MacNative.TakeMouse(this); // the band is nearly transparent, and macOS lets events through such pixels
            Position = new PixelPoint((int)x, (int)y);
        }
    }

    public DropCatcher()
    {
        _band = new Target(new Border { Background = Ui.Hex("#03000000") }, this); // invisible, but it receives the drag
        _icon = Ui.Icon(Icons.Shelf, 20, Brushes.White, 2);
        _zone = new Border { CornerRadius = new CornerRadius(12), Background = Ui.B("AccentGrad"), BorderBrush = Ui.Hex("#88FFFFFF"), BorderThickness = new Thickness(1.5), Child = _icon };
        _tab = new Target(_zone, this);
    }

    /// <summary>Puts the band on the dock edge of the work area.</summary>
    public void Arm(PixelRect strip, DockEdge edge, double k)
    {
        _tab.Hide();
        double b = BandSize * k;
        if (edge == DockEdge.Left) _band.At(strip.X, strip.Y, BandSize, strip.Height / k, 24);
        else if (edge == DockEdge.Bottom) _band.At(strip.X, strip.Bottom - b, strip.Width / k, BandSize, 24);
        else _band.At(strip.Right - b, strip.Y, BandSize, strip.Height / k, 24);
    }

    /// <summary>The target beside the shelf button; half of it stays hidden under the rail, so it looks attached to the dock.</summary>
    public void ShowZone(PixelRect rail, PixelRect shelf, DockEdge edge, double k)
    {
        double cx = shelf.X + shelf.Width / 2.0, cy = shelf.Y + shelf.Height / 2.0, rw = rail.Width / k, rh = rail.Height / k;
        _icon.Margin = edge switch { DockEdge.Left => new Thickness(rw / 2, 0, 0, 0), DockEdge.Bottom => new Thickness(0, 0, 0, rh / 2), _ => new Thickness(0, 0, rw / 2, 0) };
        _icon.HorizontalAlignment = HorizontalAlignment.Center;
        switch (edge)
        {
            case DockEdge.Left: _tab.At(rail.X + rw / 2 * k, cy - Along / 2 * k, Visible + rw / 2, Along, 25); break;
            case DockEdge.Bottom: _tab.At(cx - Along / 2 * k, rail.Y - Visible * k, Along, Visible + rh / 2, 25); break;
            default: _tab.At(rail.X - Visible * k, cy - Along / 2 * k, Visible + rw / 2, Along, 25); break;
        }
    }

    /// <summary>Is the pointer still over the band or the tab?</summary>
    public bool Under(int x, int y) => new[] { _band, _tab }.Any(w => w.IsVisible && Placement.Contains(new PixelRect(w.Position, PixelSize.FromSize(new Size(w.Width, w.Height), w.DesktopScaling)), x, y));

    public void HideZone() => _tab.Hide();
    public void Disarm() { _tab.Hide(); _band.Hide(); }
    internal Window TabForTest => _tab;
}
