using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>One tool's screen. It is built when the tool opens and thrown away when it closes (nothing stays in memory).</summary>
public abstract class ToolView
{
    public abstract string Key { get; }
    public abstract string Title { get; }
    public abstract string IconData { get; }
    /// <summary>A symbol to use instead of the line icon (settings: the same as on the dock).</summary>
    public virtual string IconGlyph => null;
    public PanelWindow Panel { get; internal set; }
    protected App AppRef => App.Current;

    /// <summary>Things on the right of the title (search box, buttons).</summary>
    public virtual Control HeaderExtras() => null;
    public abstract Control Body();
    public virtual Control Footer() => null;
    public virtual void Shown() { }
    public virtual void Closed() { }
    public virtual void KeyDown(KeyEventArgs e) { }
    /// <summary>Every key belongs to the tool right now (a new shortcut is being pressed).</summary>
    public virtual bool TakesKeys => false;
    /// <summary>Esc: return true if the tool used it (e.g. to close a preview) instead of closing the window.</summary>
    public virtual bool HandleEscape() => false;
    /// <summary>The window stays open when you click elsewhere (the shelf: you go to another window to drag files in or out).</summary>
    public virtual bool StaysOpen => false;
    /// <summary>Files dropped on the window. Return false to refuse.</summary>
    public virtual bool AcceptsDrop(IDataTransfer d) => false;
    public virtual void Dropped(IDataTransfer d) { }

    /// <summary>The paths of dragged files.</summary>
    public static List<string> DroppedFiles(IDataTransfer d)
    {
        try { return d.TryGetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrEmpty(p)).Select(Files.Clean).ToList() ?? new(); }
        catch (Exception e) { App.LogError(e); return new(); }
    }
    public static bool HasFiles(IDataTransfer d) => d.Contains(DataFormat.File);
}

/// <summary>Lets its child be as tall as it wants (up to a limit) and reports that height, so the window can follow.</summary>
sealed class FitHost : Decorator
{
    public double Limit = 680;
    public double Wanted { get; private set; }
    public event Action Changed;

    protected override Size MeasureOverride(Size available)
    {
        Child.Measure(new Size(available.Width, Limit));
        double h = Child.DesiredSize.Height;
        if (Math.Abs(h - Wanted) > 0.5) { Wanted = h; Dispatcher.UIThread.Post(() => Changed?.Invoke(), DispatcherPriority.Render); }
        return new Size(Child.DesiredSize.Width, Math.Min(h, available.Height));
    }

    protected override Size ArrangeOverride(Size final) { Child.Arrange(new Rect(final)); return final; }
}

/// <summary>The tool window next to the dock. No tabs: the dock is the only navigation.</summary>
public sealed class PanelWindow : Window
{
    public const double W = 440, Pad = 16, MinH = 150;
    /// <summary>Tallest the window gets (smaller on small screens).</summary>
    public static double H = 680;
    public ToolView View { get; }
    readonly Border _toast;
    readonly TextBlock _toastText;
    readonly FitHost _fit;
    readonly DispatcherTimer _toastTimer;
    /// <summary>While above zero, losing focus does not close the window (screen picking, dialogs, drags).</summary>
    public int KeepOpen;
    public bool IsClosed { get; private set; }
    public event Action CloseRequested;
    /// <summary>The content got taller or shorter and the window followed: it has to be placed again.</summary>
    public event Action HeightChanged;

    public PanelWindow(ToolView view, double maxHeight)
    {
        View = view;
        view.Panel = this;
        Ui.Bare(this);
        Title = view.Title;
        Width = W + Pad * 2;
        Opacity = 0; // until it has its place and size: the window simply appears

        var tile = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Background = Ui.B("AccentSoft"), Margin = new Thickness(0, 0, 10, 0),
            Child = view.IconGlyph != null ? Ui.Glyph(view.IconGlyph, 18, Ui.B("Lavender")) : Ui.Icon(view.IconData, 18, Ui.B("Lavender"), 1.9),
        };
        var title = Ui.Text(view.Title, 17, Ui.B("Text"), FontWeight.SemiBold);
        var extra = view.HeaderExtras() ?? new Panel();
        extra.Margin = new Thickness(8, 0, 4, 0);
        var close = Ui.IconButton(Ui.GClose, Loc.T("common.close") + "  (Esc)", () => CloseRequested?.Invoke(), 32, 15);
        var head = Ui.Cols("Auto,*,Auto,Auto", tile, title, extra, close);
        head.Margin = new Thickness(16, 9, 10, 9); head.Height = 34;
        var headBox = new Border { Child = head, BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(0, 0, 0, 1) };

        var root = Ui.Rows("Auto,*,Auto", headBox, view.Body());
        if (view.Footer() is { } foot)
        {
            var fb = new Border { Child = foot, BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 5, 10, 5) };
            Grid.SetRow(fb, 2);
            root.Children.Add(fb);
        }

        // "Copied" notice
        _toastText = Ui.Text("", 13, Brushes.White, FontWeight.SemiBold);
        _toast = new Border
        {
            Child = Ui.Row(7, Ui.Glyph(Ui.GCheck, 14, Ui.B("Ok")), _toastText), Background = Ui.Hex("#2A2C4E"), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(15), Padding = new Thickness(12, 6, 14, 7), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 18), IsVisible = false, IsHitTestVisible = false,
        };
        Grid.SetRow(_toast, 1); Grid.SetRowSpan(_toast, 2);
        root.Children.Add(_toast);
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast.IsVisible = false; };

        _fit = new FitHost { Child = new Border { Child = root, CornerRadius = new CornerRadius(15), ClipToBounds = true }, Limit = Math.Clamp(maxHeight, MinH, H) - 2 };
        Content = new Border
        {
            Child = _fit, Background = Ui.B("PanelBg"), BorderBrush = Ui.B("BorderGrad"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Margin = new Thickness(Pad),
            BoxShadow = BoxShadows.Parse("0 4 12 0 #A0000000"),
        };
        Height = 300 + Pad * 2;
        _fit.Changed += Fit;

        AddHandler(KeyDownEvent, OnKeyFirst, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragEnterHandler(this, OnDrag);
        DragDrop.AddDragOverHandler(this, OnDrag);
        DragDrop.AddDropHandler(this, (_, e) => { if (View.AcceptsDrop(e.DataTransfer)) View.Dropped(e.DataTransfer); e.Handled = true; });
        Closed += (_, _) => { IsClosed = true; _toastTimer.Stop(); };
    }

    void Fit()
    {
        if (IsClosed) return;
        double h = Math.Ceiling(Math.Clamp(_fit.Wanted + 2, MinH, _fit.Limit + 2) + Pad * 2);
        if (Math.Abs(h - Height) < 0.5) return;
        Height = h;
        HeightChanged?.Invoke();
    }

    /// <summary>Shows the window at its final place and size in one go.</summary>
    public void Open(Action place)
    {
        MacNative.Dress(this, 25); // before it is shown, so it opens over a full-screen app instead of leaving it
        Show();
        UpdateLayout();
        Fit();
        UpdateLayout();
        MacNative.Dress(this, 25);
        place();
        Opacity = 1;
        View.Shown();
    }

    void OnDrag(object sender, DragEventArgs e)
    {
        e.DragEffects = View.AcceptsDrop(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnKeyFirst(object sender, KeyEventArgs e)
    {
        if (Ui.OpenMenus > 0) return; // an open list gets Esc and the arrow keys first
        if (e.Key == Key.OemComma && e.KeyModifiers == Ui.Cmd && View.Key != "settings") { e.Handled = true; App.Current.OpenTool("settings"); return; }
        if (e.Key == Key.Escape && KeepOpen == 0) { if (!View.HandleEscape()) CloseRequested?.Invoke(); e.Handled = true; return; }
        if (e.Key == Key.W && e.KeyModifiers == Ui.Cmd) { CloseRequested?.Invoke(); e.Handled = true; return; }
        // ⌘ + number goes to that tool (a plain number is for the search box)
        if (e.KeyModifiers == Ui.Cmd && !View.TakesKeys && ToolList.AtNumber(App.Current.S, DockWindow.Digit(e)) is { } key)
        {
            e.Handled = true;
            if (key != View.Key) Dispatcher.UIThread.Post(() => App.Current.OpenTool(key));
            return;
        }
        View.KeyDown(e);
    }

    int? _anchorTop, _anchorBottom;

    /// <summary>
    /// Places the panel beside the dock's rail, inside the work area. The first time (or after the dock moved) it is centred on
    /// the rail; later size changes keep the top edge (bottom edge for a bottom dock) in place, so the header never jumps.
    /// </summary>
    public void PlaceBeside(PixelRect rail, DockEdge edge, MacNative.Monitor mon, bool recenter)
    {
        double sc = mon.Scale;
        int pw = (int)Math.Round(Width * sc), ph = (int)Math.Round(Height * sc);
        var (x, y) = Placement.Panel(edge, rail, pw, ph, mon.Work, Pad, sc, recenter ? null : _anchorTop, recenter ? null : _anchorBottom);
        if (recenter || _anchorTop == null) { _anchorTop = y; _anchorBottom = y + ph; }
        Position = new PixelPoint(x, y);
    }

    public PixelRect ScreenRect => new(Position, PixelSize.FromSize(new Size(Width, Height), DesktopScaling));

    public void Toast(string text)
    {
        _toastText.Text = text;
        _toast.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    /// <summary>Hides the window for a screen capture or a pick, then brings it back.</summary>
    public async Task<T> WhileHidden<T>(Func<Task<T>> work)
    {
        KeepOpen++;
        var dock = App.Current.Dock;
        bool dockWas = dock?.IsVisible == true;
        try
        {
            MacNative.Hide(this, true);
            if (dockWas) MacNative.Hide(dock, true);
            await Task.Delay(140); // let the system take the windows off the screen
            return await work();
        }
        finally
        {
            if (!IsClosed) MacNative.Hide(this, false);
            if (dockWas) MacNative.Hide(dock, false);
            if (!IsClosed) MacNative.Front(this);
            KeepOpen--;
        }
    }

    /// <summary>Runs an open/save panel without the window closing under it.</summary>
    public async Task<T> Ask<T>(Func<Task<T>> dialog)
    {
        KeepOpen++;
        // the system panel is a normal window: ours steps down so it can't cover it
        MacNative.Dress(this, 0);
        try { return await dialog(); }
        catch (Exception ex) { App.LogError(ex); return default; }
        finally { if (!IsClosed) { MacNative.Dress(this, 25); MacNative.Front(this); } KeepOpen--; }
    }
}
