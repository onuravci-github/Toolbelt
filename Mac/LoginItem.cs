using System.Diagnostics;
using System.Security;

namespace Toolbelt;

/// <summary>"Open at login": a launch agent in the user's Library, written and removed only by this switch.</summary>
public static class LoginItem
{
    static string File_ => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", AppPaths.Id + ".plist");

    // AbandonProcessGroup: without it launchd ends the update helper together with Toolbelt.
    static string Plist => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
          <key>Label</key><string>{AppPaths.Id}</string>
          <key>ProgramArguments</key><array><string>{SecurityElement.Escape(Environment.ProcessPath)}</string><string>{AppPaths.ArgTray}</string></array>
          <key>RunAtLoad</key><true/>
          <key>AbandonProcessGroup</key><true/>
          <key>AssociatedBundleIdentifiers</key><string>{AppPaths.Id}</string>
          <key>ProcessType</key><string>Interactive</string>
        </dict></plist>
        """;

    /// <summary>Runs from an Applications folder (not from the disk image or Downloads, whose path is gone tomorrow)?</summary>
    public static bool Installed => MacNative.Mac && AppContext.BaseDirectory.Contains(".app/") && AppContext.BaseDirectory.Contains("/Applications/") && !AppContext.BaseDirectory.Contains("/AppTranslocation/");

    /// <summary>Also called at every start: the file follows the app when it was moved.</summary>
    public static void Set(bool on)
    {
        if (!MacNative.Mac || on && !Installed) return;
        try
        {
            if (!on) { File.Delete(File_); return; }
            if (File.Exists(File_) && File.ReadAllText(File_) == Plist) return;
            Directory.CreateDirectory(Path.GetDirectoryName(File_));
            File.WriteAllText(File_, Plist);
            // launchd remembers a "switched off" longer than the file exists
            var psi = new ProcessStartInfo("/bin/launchctl") { UseShellExecute = false };
            psi.ArgumentList.Add("enable"); psi.ArgumentList.Add($"gui/{MacNative.UserId}/{AppPaths.Id}");
            using var p = Process.Start(psi);
        }
        catch (Exception e) { App.LogError(e); }
    }
}
