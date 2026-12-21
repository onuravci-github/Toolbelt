using System.Windows;
using Creaps.Updates;

namespace Toolbelt;

/// <summary>
/// The Creaps items of Toolbelt: open or install Creaps Hub, the feedback mail draft, "Buy me a coffee".
/// The settings button and the tray menu share one install, so its progress shows wherever it was started.
/// </summary>
public static class CreapsHub
{
    public static bool Installing { get; private set; }
    /// <summary>Download progress 0..100, or -1 while the size is not known yet.</summary>
    public static int Percent { get; private set; } = -1;
    /// <summary>Result of the last install for the settings page (translated), or null.</summary>
    public static string Message { get; private set; }
    public static bool Failed { get; private set; }
    /// <summary>Raised on the UI thread whenever the state above changes.</summary>
    public static event Action Changed;

    static string Version => Updates.Installed?.Version ?? AppPaths.Version;

    /// <summary>Opens the Hub if it is installed, else downloads and installs it (in the background).</summary>
    public static void OpenOrInstall()
    {
        if (!CreapsLinks.OpenHub()) Install();
    }

    public static void Install()
    {
        if (Installing) return;
        Installing = true; Percent = -1; Message = null; Failed = false;
        Changed?.Invoke();
        var ui = Application.Current.Dispatcher;
        string agent = "Creaps-" + AppPaths.Name + "/" + Version;
        new Thread(() =>
        {
            int last = -1;
            string err;
            try
            {
                err = CreapsLinks.InstallHub(agent, (got, total) =>
                {
                    int p = total > 0 ? (int)Math.Clamp(got * 100 / total, 0, 100) : -1;
                    if (p == last) return;
                    last = p;
                    ui.BeginInvoke(() => { Percent = p; Changed?.Invoke(); });
                }, null);
            }
            catch (Exception ex) { err = ex.Message; }
            ui.BeginInvoke(() =>
            {
                Installing = false;
                Failed = err != null;
                if (err != null) App.LogError(new Exception("Creaps Hub install failed: " + err)); // English line for the log
                Message = Loc.T(err == null ? "creaps.hub.started" : "creaps.hub.failed");
                Changed?.Invoke();
            });
        }) { IsBackground = true, Name = "Creaps Hub install" }.Start();
    }

    /// <summary>A ready mail draft to Creaps: the mail app if there is one, else Gmail in the browser.</summary>
    public static void SendFeedback()
    {
        string v = Version;
        bool tr = Loc.IsTr;
        if (CreapsLinks.HasMailApp() && CreapsLinks.OpenUrl(CreapsLinks.FeedbackMailto(AppPaths.Name, v, tr))) return;
        CreapsLinks.OpenUrl(CreapsLinks.FeedbackGmailUrl(AppPaths.Name, v, tr));
    }

    public static void BuyCoffee()
    {
        if (CreapsLinks.CoffeeEnabled && !string.IsNullOrEmpty(CreapsLinks.CoffeeUrl)) CreapsLinks.OpenUrl(CreapsLinks.CoffeeUrl);
    }
}
