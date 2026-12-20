using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Creaps.Updates;

namespace Toolbelt;

/// <summary>
/// Updates from GitHub Releases. Toolbelt only checks and asks; the Creaps Installer downloads, verifies and installs.
/// Only an installed copy checks (a dev build has no CreapsSetup.exe next to the exe). The automatic check runs a few
/// seconds after start, at most once a day, and stays silent unless a new version is there.
/// </summary>
public static class Updates
{
    public static InstalledApp Installed { get; private set; }
    static bool _running;

    public static void Setup(Settings s)
    {
        Installed = UpdateCheck.FindInstalled(AppContext.BaseDirectory);
#if LOCAL_TESTS
        // tests point the check (and the installer started from here) at a local fake GitHub server
        var api = Environment.GetEnvironmentVariable("CREAPS_GITHUB_API");
        if (!string.IsNullOrEmpty(api)) { UpdateCheck.ApiBase = api; UpdateCheck.DownloadBase = api; }
#endif
        if (Installed == null) return;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        t.Tick += (_, _) => { t.Stop(); Check(s, manual: false); };
        t.Start();
    }

    /// <summary>manual = the "Check for updates" button; report gets a short status line for the settings page.</summary>
    public static async void Check(Settings s, bool manual, Action<string> report = null)
    {
        if (Installed == null || _running) return;
        if (!manual && !UpdateCheck.ShouldCheckAutomatically(s.LastUpdateCheckUtc, s.CheckForUpdatesAutomatically)) return;
        _running = true;
        report?.Invoke(Loc.T("update.checking"));
        UpdateInfo info;
        try { info = await Task.Run(() => UpdateCheck.CheckLatest(Installed)); }
        finally { _running = false; }
        s.LastUpdateCheckUtc = DateTime.UtcNow;
        s.Save();
        App.LogError(new Exception("Update check: " + info.Status + " " + info.Message)); // English diagnostic line
        switch (info.Status)
        {
            case UpdateStatus.Available:
                report?.Invoke(Loc.F("update.ready", AppPaths.Name, info.Version));
                if (manual || info.Version != s.SkippedVersion) UpdateNotice.Show(info, s);
                break;
            case UpdateStatus.UpToDate:
                report?.Invoke(Loc.T("update.uptodate"));
                break;
            default:
                report?.Invoke(Loc.T("update.failed"));
                break;
        }
    }
}

/// <summary>"Toolbelt 0.0.2 is ready": what's new, Update / Later / Skip this version. Bottom-right corner, never takes focus.</summary>
public sealed class UpdateNotice : Window
{
    static UpdateNotice _current;

    public static void Show(UpdateInfo info, Settings s)
    {
        _current?.Close();
        _current = new UpdateNotice(info, s);
        _current.Show();
    }

    UpdateNotice(UpdateInfo info, Settings s)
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
        FontFamily = Ui.Font;

        var sp = new StackPanel { Width = 300 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Background = Ui.B("AccentSoft"), Child = Ui.Glyph("\uE896", 14, Ui.B("Lavender")) });
        var titles = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Ui.Text(Loc.T("update.eyebrow"), 10.5, Ui.B("Lavender"), FontWeights.Bold));
        titles.Children.Add(Ui.Text(Loc.F("update.ready", AppPaths.Name, info.Version), 13.5, Ui.B("Text"), FontWeights.SemiBold));
        head.Children.Add(titles);
        sp.Children.Add(head);

        var notes = info.Notes(Loc.Lang);
        if (!string.IsNullOrWhiteSpace(notes))
        {
            sp.Children.Add(Ui.Text(Loc.T("update.whatsnew"), 11, Ui.B("TextDim"), FontWeights.SemiBold));
            sp.Children.Add(new ScrollViewer
            {
                MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 10),
                Content = new TextBlock { Text = notes.Trim(), FontFamily = Ui.Font, FontSize = 12, Foreground = Ui.B("TextDim"), TextWrapping = TextWrapping.Wrap },
            });
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Ui.Button(Loc.T("update.update"), () =>
        {
            if (!UpdateCheck.LaunchUpdate(Updates.Installed, info.Version, true))
                MessageBox.Show(Loc.T("update.launchfailed"), AppPaths.Name);
            Close();
        }, null, accent: true));
        var later = Ui.Button(Loc.T("update.later"), Close);
        later.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(later);
        var skip = Ui.Button(Loc.T("update.skip"), () => { s.SkippedVersion = info.Version; s.Save(); Close(); });
        skip.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(skip);
        sp.Children.Add(buttons);

        var card = new Border
        {
            Child = sp, Background = Ui.B("PanelBg"), BorderBrush = Ui.B("BorderGrad"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(14), Margin = new Thickness(16),
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Direction = 270, Opacity = 0.55, Color = Colors.Black },
        };
        Content = card;
        SourceInitialized += (_, _) => Native.MakeToolWindow(this, noActivate: true);
        Loaded += (_, _) =>
        {
            var mon = Native.PrimaryMonitor();
            int pw = (int)(ActualWidth * mon.Scale), ph = (int)(ActualHeight * mon.Scale);
            Native.MovePhysical(this, mon.Work.X + mon.Work.Width - pw, mon.Work.Y + mon.Work.Height - ph);
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        };
        Closed += (_, _) => { if (_current == this) _current = null; };
    }
}
