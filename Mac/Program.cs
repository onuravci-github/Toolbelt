using System.IO.Pipes;
using Avalonia;
using Avalonia.Media;

namespace Toolbelt;

static class Program
{
    static FileStream _lock;

    [STAThread]
    static int Main(string[] args)
    {
        Loc.Init(Settings.Load().Language);
#if LOCAL_TESTS
        if (MacTests.TryRun(args, out int code)) return code;
#endif
        if (!First(args.Contains(AppPaths.ArgRestart) ? 10000 : 0)) { if (!args.Contains(AppPaths.ArgTray)) TellRunning(); return 0; }
        // what ends the app has to be readable afterwards: there is no console on a Mac app
        AppDomain.CurrentDomain.UnhandledException += (_, e) => App.LogError(e.ExceptionObject as Exception ?? new Exception("unknown"));
        return Build().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect().WithAppFont().With(new MacOSPlatformOptions { ShowInDock = false });

    /// <summary>Inter, for the app and for the pictures of the self-tests.</summary>
    public static AppBuilder WithAppFont(this AppBuilder b) => b.WithInterFont().With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" });

    // ---------- one Toolbelt at a time: started at login and opened again by hand ----------

    /// <summary>Takes the lock file; waits a moment for the old one after "reopen".</summary>
    static bool First(int waitMs)
    {
        Directory.CreateDirectory(AppPaths.Data);
        var end = Environment.TickCount64 + waitMs;
        while (true)
        {
            try { _lock = new FileStream(Path.Combine(AppPaths.Data, "running.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return true; }
            catch (IOException) { if (Environment.TickCount64 >= end) return false; Thread.Sleep(150); }
            catch (UnauthorizedAccessException) { return true; } // can't lock here: better two than none
        }
    }

    static void TellRunning()
    {
        try { using var p = new NamedPipeClientStream(".", AppPaths.InstanceId, PipeDirection.Out); p.Connect(1500); p.WriteByte(1); } catch { }
    }

    /// <summary>Calls back whenever Toolbelt is opened again while it runs.</summary>
    public static void ListenForOthers(Action opened) => new Thread(() =>
    {
        while (true)
        {
            try
            {
                using var p = new NamedPipeServerStream(AppPaths.InstanceId, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                p.WaitForConnection();
                if (p.ReadByte() == 1) opened();
            }
            catch (Exception e) { App.LogError(e); Thread.Sleep(5000); }
        }
    }) { IsBackground = true, Name = "Opened again" }.Start();
}
