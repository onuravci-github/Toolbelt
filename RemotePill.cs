using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Toolbelt;

/// <summary>The small bar at the top of the screen while a phone uses this computer: who it is, and the button that ends it. It can be dragged aside.</summary>
public sealed class RemotePill : Window
{
    readonly TextBlock _text = Ui.Text("", 13);
    readonly System.Windows.Shapes.Ellipse _dot = new() { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    bool _moved;

    public event Action Ended;

    public RemotePill()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000;
        Title = Loc.T("tool.phone");
        FontFamily = Ui.Font;
        _text.Margin = new Thickness(0, 0, 12, 1);
        var end = Ui.Button(Loc.T("remote.end"), () => Ended?.Invoke(), accent: true, height: 28);
        end.CornerRadius = new CornerRadius(14);
        var card = new Border
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Height = 30, Children = { _dot, _text, end } },
            Background = Ui.B("PanelBg"), BorderBrush = Ui.B("BorderGrad"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(15, 4, 5, 4), Margin = new Thickness(16), Cursor = Cursors.SizeAll,
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        };
        end.Cursor = Cursors.Hand;
        card.MouseLeftButtonDown += (_, e) => { if (e.Handled || e.ButtonState != MouseButtonState.Pressed) return; _moved = true; try { DragMove(); } catch (InvalidOperationException) { } };
        Content = card;
        SourceInitialized += (_, _) => Native.MakeToolWindow(this, noActivate: true);
        SizeChanged += (_, _) => Place();
        Loaded += (_, _) => Place();
    }

    public void Paint(string text, bool here)
    {
        _text.Text = text;
        _dot.Fill = Ui.B(here ? "Ok" : "TextFaint");
    }

    void Place()
    {
        if (!IsLoaded || _moved) return;
        var m = Native.PrimaryMonitor();
        Native.MovePhysical(this, m.Work.X + (m.Work.Width - (int)(ActualWidth * m.Scale)) / 2, m.Work.Y - (int)(6 * m.Scale));
    }
}
