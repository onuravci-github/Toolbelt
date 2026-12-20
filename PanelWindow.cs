using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Toolbelt;

/// <summary>One tool's screen. It is built when the tool opens and thrown away when it closes (nothing stays in memory).</summary>
public abstract class ToolView
{
    public abstract string Key { get; }
    public abstract string Title { get; }
    public abstract string IconData { get; }
    /// <summary>A Segoe MDL2 glyph to use instead of the line icon (settings: the same gear as on the dock).</summary>
    public virtual string IconGlyph => null;
    public PanelWindow Panel { get; internal set; }
    protected App AppRef => (App)Application.Current;

    /// <summary>Things on the right of the title (search box, buttons).</summary>
    public virtual UIElement HeaderExtras() => null;
    public abstract UIElement Body();
    public virtual UIElement Footer() => null;
    public virtual void Shown() { }
    public virtual void Closed() { }
    public virtual void KeyDown(KeyEventArgs e) { }
    /// <summary>Esc: return true if the tool used it (e.g. to close a preview) instead of closing the window.</summary>
    public virtual bool HandleEscape() => false;
    /// <summary>The window stays open when you click elsewhere (the shelf: you go to another window to drag files in or out).</summary>
    public virtual bool StaysOpen => false;
    /// <summary>Files dropped on the window. Return false to refuse.</summary>
    public virtual bool AcceptsDrop(IDataObject d) => false;
    public virtual void Dropped(IDataObject d) { }
}

/// <summary>The tool window next to the dock. No tabs: the dock is the only navigation.</summary>
public sealed class PanelWindow : Window
{
    public const double W = 400, Pad = 16;
    /// <summary>Tallest the window gets (smaller on small screens).</summary>
    public static double H = 560;
    public ToolView View { get; }
    readonly Grid _root;
    readonly Border _card;
    readonly Border _toast;
    readonly TextBlock _toastText;
    readonly TranslateTransform _slide = new();
    /// <summary>While above zero, losing focus does not close the window (screen picking, dialogs, drags).</summary>
    public int KeepOpen;
    public event Action CloseRequested;

    public PanelWindow(ToolView view)
    {
        View = view;
        view.Panel = this;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        // the window fits its content: as tall as needed, at most H (then the content scrolls)
        Width = W + Pad * 2;
        SizeToContent = SizeToContent.Height;
        MaxHeight = H + Pad * 2;
        MinHeight = 150 + Pad * 2;
        Title = view.Title;
        FontFamily = Ui.Font;
        AllowDrop = true;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        _root = new Grid();
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // header: tool icon, title, the tool's own extras, close
        var head = new Grid { Margin = new Thickness(16, 11, 10, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var tile = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = Ui.B("AccentSoft"),
            Child = view.IconGlyph != null ? Ui.Glyph(view.IconGlyph, 14, Ui.B("Lavender")) : Ui.Icon(view.IconData, 16, Ui.B("Lavender"), 1.9), Margin = new Thickness(0, 0, 10, 0),
        };
        head.Children.Add(tile);
        var title = Ui.Text(view.Title, 15, Ui.B("Text"), FontWeights.SemiBold);
        Grid.SetColumn(title, 1);
        head.Children.Add(title);
        if (view.HeaderExtras() is UIElement extra)
        {
            if (extra is FrameworkElement fe) fe.Margin = new Thickness(8, 0, 4, 0);
            Grid.SetColumn(extra, 2);
            head.Children.Add(extra);
        }
        var close = Ui.IconButton(Ui.GClose, Loc.T("common.close") + "  (Esc)", () => CloseRequested?.Invoke(), 28, 10);
        Grid.SetColumn(close, 3);
        head.Children.Add(close);
        head.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == head || e.OriginalSource == title) e.Handled = true; };
        _root.Children.Add(head);

        var sep = new Border { Height = 1, Background = Ui.B("Line"), VerticalAlignment = VerticalAlignment.Bottom };
        _root.Children.Add(sep);

        var body = view.Body();
        if (body is FrameworkElement bfe && bfe.Margin == default) bfe.Margin = new Thickness(0);
        Grid.SetRow(body, 1);
        _root.Children.Add(body);

        if (view.Footer() is UIElement foot)
        {
            var fb = new Border
            {
                Child = foot, BorderBrush = Ui.B("Line"), BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 5, 10, 6),
            };
            Grid.SetRow(fb, 2);
            _root.Children.Add(fb);
        }

        // "Copied" notice
        _toastText = Ui.Text("", 12, Brushes.White, FontWeights.SemiBold);
        _toast = new Border
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Glyph(Ui.GCheck, 11, Ui.B("Ok")), _toastText } },
            Background = Ui.Hex("#2A2C4E"), BorderBrush = Ui.B("Line2"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(15), Padding = new Thickness(12, 6, 14, 7),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 18), Opacity = 0, IsHitTestVisible = false,
        };
        _toastText.Margin = new Thickness(7, 0, 0, 0);
        Grid.SetRow(_toast, 1);
        Grid.SetRowSpan(_toast, 2);
        _root.Children.Add(_toast);

        _card = new Border
        {
            Child = _root,
            Background = Ui.B("PanelBg"),
            BorderBrush = Ui.B("BorderGrad"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Margin = new Thickness(Pad),
            RenderTransform = _slide,
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Direction = 270, Opacity = 0.6, Color = Colors.Black },
        };
        // clip the content to the rounded corners
        _root.Clip = null;
        _card.SizeChanged += (_, _) =>
            _root.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, _card.ActualWidth - 2), Math.Max(0, _card.ActualHeight - 2)), 15, 15);
        Content = _card;

        SourceInitialized += (_, _) => Native.MakeToolWindow(this);
        PreviewKeyDown += OnPreviewKeyDown;
        DragEnter += OnDrag; DragOver += OnDrag;
        Drop += (_, e) => { if (View.AcceptsDrop(e.Data)) View.Dropped(e.Data); e.Handled = true; };
        Loaded += (_, _) => View.Shown();
    }

    void OnDrag(object sender, DragEventArgs e)
    {
        e.Effects = View.AcceptsDrop(e.Data) ? DragDropEffects.Copy | DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && KeepOpen == 0) { if (!View.HandleEscape()) CloseRequested?.Invoke(); e.Handled = true; return; }
        View.KeyDown(e);
    }

    /// <summary>Places the panel beside the dock's rail (physical pixels), inside the monitor's work area.</summary>
    int _anchorTop = int.MinValue, _anchorBottom;
    /// <summary>The measured height before the window is shown (so the first placement is already right).</summary>
    public double HeightHint;

    /// <summary>
    /// Places the panel beside the dock's rail (physical pixels), inside the work area. The first time (or after the dock
    /// moved) it is centred on the rail; later size changes keep the top edge (bottom edge for a bottom dock) in place,
    /// so the header never jumps.
    /// </summary>
    public void PlaceBeside(Int32Rect rail, DockEdge edge, Native.Monitor mon, bool recenter)
    {
        double sc = mon.Scale;
        int pw = (int)Math.Round(Width * sc), ph = (int)Math.Round((ActualHeight > 0 ? ActualHeight : HeightHint > 0 ? HeightHint : MinHeight) * sc);
        int pad = (int)Math.Round(Pad * sc), gap = (int)Math.Round(10 * sc);
        var w = mon.Work;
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
        if (!recenter && _anchorTop != int.MinValue)
            y = edge == DockEdge.Bottom ? _anchorBottom - ph : _anchorTop;
        x = Math.Clamp(x, w.X - pad, Math.Max(w.X - pad, w.X + w.Width - pw + pad));
        y = Math.Clamp(y, w.Y - pad, Math.Max(w.Y - pad, w.Y + w.Height - ph + pad));
        if (recenter || _anchorTop == int.MinValue) { _anchorTop = y; _anchorBottom = y + ph; }
        Native.MovePhysical(this, x, y);
        Topmost = true;
    }

    public void Toast(string text)
    {
        _toastText.Text = text;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1300))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1600))));
        _toast.BeginAnimation(OpacityProperty, a);
    }

    /// <summary>Hides the window for a screen capture or a pick, then brings it back.</summary>
    public async Task<T> WhileHidden<T>(Func<Task<T>> work)
    {
        KeepOpen++;
        var dock = ((App)Application.Current).Dock;
        bool dockWas = dock?.IsVisible == true;
        try
        {
            Opacity = 0;
            if (dockWas) dock.Opacity = 0;
            await Task.Delay(140); // let the compositor drop the windows from the screen
            return await work();
        }
        finally
        {
            Opacity = 1;
            if (dockWas) dock.Opacity = 1;
            Activate();
            KeepOpen--;
        }
    }
}
