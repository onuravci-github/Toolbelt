using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace Toolbelt;

/// <summary>System calls around the app itself: helper programs, folder rights and keyboard layout changes.</summary>
public static partial class MacNative
{
    static unsafe class Sys
    {
        [DllImport("libc")] public static extern uint getuid();
        [DllImport("libc")] public static extern void _exit(int code);
        [DllImport("libc")] public static extern int access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);
        [DllImport("libc")] public static extern IntPtr* _NSGetEnviron();
        // Intel Macs export the version with 64-bit file numbers under a suffixed name
        [DllImport("libc", EntryPoint = "stat")] public static extern int StatArm([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte* buf);
        [DllImport("libc", EntryPoint = "stat$INODE64")] public static extern int StatX64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte* buf);
        // posix_spawnattr_t is one pointer on macOS (spawn.h); these return the error number instead of setting errno
        [DllImport("libc")] public static extern int posix_spawnattr_init(IntPtr* attr);
        [DllImport("libc")] public static extern int posix_spawnattr_setflags(IntPtr* attr, short flags);
        [DllImport("libc")] public static extern int posix_spawnattr_destroy(IntPtr* attr);
        [DllImport("libc")] public static extern int posix_spawn(int* pid, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr fileActions, IntPtr* attr, IntPtr* argv, IntPtr envp);
        [DllImport(CF)] public static extern IntPtr CFNotificationCenterGetDistributedCenter();
        [DllImport(CF)] public static extern void CFNotificationCenterAddObserver(IntPtr center, IntPtr observer, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void> callback, IntPtr name, IntPtr obj, nint suspension);
    }

    /// <summary>Ends the process now, without waiting for system calls that never came back.</summary>
    public static void ExitNow(int code) { if (Mac) Sys._exit(code); else System.Diagnostics.Process.GetCurrentProcess().Kill(); }

    /// <summary>
    /// The last step of quitting, when everything is saved. The usual way out runs the clean-up of every loaded framework, and that
    /// can wait without end for a call that is still stuck in one of them; then the windows would be gone but not the app.
    /// </summary>
    public static void EndIfStuck() { if (Mac && Worker.AnyRunning) Sys._exit(0); }

    /// <summary>A text of an app's Info.plist (both kinds of file), or null.</summary>
    public static string InfoText(string app, string key)
    {
        if (!Mac) return null;
        using var pool = ObjC.Pool.Open();
        var value = ObjC.Call(ObjC.Call("NSBundle", "bundleWithPath:", ObjC.Str(app)), "objectForInfoDictionaryKey:", ObjC.Str(key));
        return value != IntPtr.Zero && ObjC.Bool(value, ObjC.Sel("isKindOfClass:"), ObjC.Class("NSString")) ? ObjC.Text(value) : null;
    }

    /// <summary>iCloud and the like: the file is listed, but its content is not on this disk.</summary>
    public static unsafe bool IsCloudOnly(string path)
    {
        if (!Mac) return false;
        var b = stackalloc byte[256]; // struct stat has 144 bytes, st_flags stands at 116
        return (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? Sys.StatArm(path, b) : Sys.StatX64(path, b)) == 0 && (*(uint*)(b + 116) & 0x40000000 /* SF_DATALESS */) != 0;
    }

    public static uint UserId => Mac ? Sys.getuid() : 0;
    public static bool CanWrite(string path) => Mac && Sys.access(path, 2 /* W_OK */) == 0;

    /// <summary>
    /// Starts a program in a session of its own. launchd ends everything left in Toolbelt's process group when Toolbelt quits, and
    /// Process.Start can't leave that group; here the new session exists before the first line of the program runs.
    /// </summary>
    public static unsafe void SpawnDetached(string exe, params string[] args)
    {
        if (!Mac) throw new PlatformNotSupportedException();
        const short SetSid = 0x0400;   // POSIX_SPAWN_SETSID
        var texts = args.Prepend(exe).Select(Marshal.StringToCoTaskMemUTF8).ToArray();
        try
        {
            var argv = stackalloc IntPtr[texts.Length + 1];
            for (int i = 0; i < texts.Length; i++) argv[i] = texts[i];
            argv[texts.Length] = IntPtr.Zero;
            IntPtr attr; int pid, error = Sys.posix_spawnattr_init(&attr);
            if (error == 0)
            {
                error = Sys.posix_spawnattr_setflags(&attr, SetSid);
                if (error == 0) error = Sys.posix_spawn(&pid, exe, IntPtr.Zero, &attr, argv, *Sys._NSGetEnviron());
                Sys.posix_spawnattr_destroy(&attr);
            }
            if (error != 0) throw new IOException($"{exe} could not be started (error {error})");
        }
        finally { foreach (var t in texts) Marshal.FreeCoTaskMem(t); }
    }

    static Action _layoutChanged;
    [UnmanagedCallersOnly] static void OnLayout(IntPtr center, IntPtr observer, IntPtr name, IntPtr obj, IntPtr info) => Dispatcher.UIThread.Post(() => _layoutChanged?.Invoke());

    /// <summary>Calls back whenever the user switches to another keyboard layout.</summary>
    public static unsafe void WatchKeyboardLayout(Action changed)
    {
        if (!Mac) return;
        bool first = _layoutChanged == null; _layoutChanged = changed;
        if (!first) return;
        var name = ObjC.Constant("Carbon", "kTISNotifySelectedKeyboardInputSourceChanged");
        if (name == IntPtr.Zero) return;
        try { Sys.CFNotificationCenterAddObserver(Sys.CFNotificationCenterGetDistributedCenter(), IntPtr.Zero, &OnLayout, name, IntPtr.Zero, 4 /* deliver immediately */); }
        catch (Exception e) { App.LogError(e); }
    }
}
