using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Toolbelt;

/// <summary>A running app: where the user was, or what a copy came from.</summary>
public sealed record AppInfo(int Pid, string Name, string Path);

/// <summary>macOS calls for apps, windows, the pointer, permissions and pasting. On any other system (development preview) they do nothing.</summary>
public static partial class MacNative
{
    public static readonly bool Mac = OperatingSystem.IsMacOS();

    /// <summary>A screen in the system's window units (points on a Mac, so the scale is 1 there).</summary>
    public readonly record struct Monitor(PixelRect Bounds, PixelRect Work, double Scale);

    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [DllImport(CG)] static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(CG)] static extern CGPoint CGEventGetLocation(IntPtr ev);
    [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGEventSourceButtonState(int state, uint button);
    [DllImport(CG)] static extern ulong CGEventSourceFlagsState(int state);
    [DllImport(CG)] static extern IntPtr CGEventSourceCreate(int state);
    [DllImport(CG)] static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort code, [MarshalAs(UnmanagedType.I1)] bool down);
    [DllImport(CG)] static extern void CGEventSetFlags(IntPtr ev, ulong flags);
    [DllImport(CG)] static extern void CGEventPost(uint tap, IntPtr ev);
    [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGPreflightScreenCaptureAccess();
    [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGRequestScreenCaptureAccess();
    [DllImport(CG)] static extern uint CGMainDisplayID();
    [DllImport(CG)] static extern CGRect CGDisplayBounds(uint display);
    [DllImport(AS)] [return: MarshalAs(UnmanagedType.U1)] static extern bool AXIsProcessTrusted();
    [DllImport(AS)] [return: MarshalAs(UnmanagedType.U1)] static extern bool AXIsProcessTrustedWithOptions(IntPtr options);
    [DllImport("/usr/lib/libSystem.B.dylib")] static extern nuint malloc_zone_pressure_relief(IntPtr zone, nuint goal);

    // ---------- pointer and keys ----------

    public static (int X, int Y) CursorPos()
    {
        if (!Mac || Quiet) return TestCursor;
        var e = CGEventCreate(IntPtr.Zero);
        if (e == IntPtr.Zero) return (0, 0);
        var p = CGEventGetLocation(e);
        ObjC.Release(e);
        return ((int)p.X, (int)p.Y);
    }
    /// <summary>Pictures of the screens on a Mac: other apps are left alone (no focus changes, no ⌘V) and the pointer isn't read.</summary>
    internal static bool Quiet { get; set; }
    /// <summary>The pointer in the development preview (the real one is never read there).</summary>
    public static (int X, int Y) TestCursor = (800, 400);

    public static bool LeftDown => Mac && CGEventSourceButtonState(0, 0);
    public static bool RightDown => Mac && CGEventSourceButtonState(0, 1);
    /// <summary>Is ⌃, ⌥, ⇧ or ⌘ held down?</summary>
    public static bool ModifiersDown => Mac && (CGEventSourceFlagsState(0) & (0x20000 | 0x40000 | 0x80000 | 0x100000)) != 0;

    // ---------- permissions ----------

    /// <summary>Tests and pictures: pretend the permissions are given or missing.</summary>
    internal static bool? TestPermission { get; set; }

    /// <summary>May the app press ⌘V in other apps (Privacy &amp; Security › Accessibility)?</summary>
    public static bool CanPaste => TestPermission ?? (!Mac || AXIsProcessTrusted());
    /// <summary>May the app see the screen (Privacy &amp; Security › Screen Recording)?</summary>
    public static bool CanSeeScreen => TestPermission ?? (!Mac || CGPreflightScreenCaptureAccess());

    /// <summary>Puts Toolbelt on the system's Accessibility list and opens that page.</summary>
    public static void AskPaste()
    {
        if (!Mac) return;
        using var pool = ObjC.Pool.Open();
        var yes = ObjC.Call("NSNumber", "numberWithBool:", 1);
        AXIsProcessTrustedWithOptions(ObjC.Send(ObjC.Class("NSDictionary"), ObjC.Sel("dictionaryWithObject:forKey:"), yes, ObjC.Str("AXTrustedCheckOptionPrompt")));
    }

    /// <summary>Lets macOS ask (it does so only once; later its settings page has to be opened).</summary>
    public static void AskScreen() { if (Mac) CGRequestScreenCaptureAccess(); }

    public static void OpenPrivacy(string page) => Files.OpenUrl("x-apple.systempreferences:com.apple.preference.security?" + page);

    // ---------- apps ----------

    static AppInfo Info(IntPtr app)
    {
        if (app == IntPtr.Zero) return null;
        return new AppInfo(ObjC.Int(app, ObjC.Sel("processIdentifier")), Files.Composed(ObjC.Text(ObjC.Call(app, "localizedName"))), Files.Composed(ObjC.Text(ObjC.Call(ObjC.Call(app, "bundleURL"), "path"))?.TrimEnd('/')));
    }

    /// <summary>The app the user works in: the front one, or (while Toolbelt has the focus) the one that still owns the menu bar.</summary>
    public static AppInfo FrontApp()
    {
        if (!Mac || Quiet) return null;
        using var pool = ObjC.Pool.Open();
        var ws = ObjC.Call("NSWorkspace", "sharedWorkspace");
        foreach (var q in new[] { "frontmostApplication", "menuBarOwningApplication" })
            if (Info(ObjC.Call(ws, q)) is { } a && a.Pid != Environment.ProcessId) return a;
        return null;
    }

    static int FrontPid()
    {
        using var pool = ObjC.Pool.Open();
        return Info(ObjC.Call(ObjC.Call("NSWorkspace", "sharedWorkspace"), "frontmostApplication"))?.Pid ?? 0;
    }

    /// <summary>Gives the focus back to an app; true once it is really in front.</summary>
    public static async Task<bool> Activate(AppInfo a)
    {
        if (!Mac || a == null) return false;
        ActivateNow(a);
        for (int i = 0; i < 24; i++) { if (FrontPid() == a.Pid) return true; await Task.Delay(25); }
        return false;
    }

    public static void ActivateNow(AppInfo a)
    {
        if (!Mac || Quiet || a == null) return;
        using var pool = ObjC.Pool.Open();
        var app = ObjC.Call("NSRunningApplication", "runningApplicationWithProcessIdentifier:", a.Pid);
        if (app == IntPtr.Zero) return;
        var me = ObjC.Call("NSApplication", "sharedApplication");
        if (ObjC.Can(me, "yieldActivationToApplication:")) ObjC.SendVoid(me, ObjC.Sel("yieldActivationToApplication:"), app); // macOS 14+: the front app has to agree
        ObjC.Bool(app, ObjC.Sel("activateWithOptions:"), 2);
    }

    /// <summary>Apps with a Dock icon that are open now (for "ignore these apps").</summary>
    public static List<AppInfo> RunningApps()
    {
        var l = new List<AppInfo>();
        if (!Mac) return l;
        using var pool = ObjC.Pool.Open();
        foreach (var a in ObjC.Items(ObjC.Call(ObjC.Call("NSWorkspace", "sharedWorkspace"), "runningApplications")))
            if (ObjC.Call(a, "activationPolicy") == IntPtr.Zero && Info(a) is { Name.Length: > 0 } i && i.Pid != Environment.ProcessId) l.Add(i);
        return l;
    }

    /// <summary>Presses ⌘V in the front app (needs the Accessibility permission).</summary>
    public static void SendPaste()
    {
        if (!Mac || Quiet) return;
        ushort v = Keys.CodeOf('v', command: true) ?? 9;
        var src = CGEventSourceCreate(0);
        foreach (bool down in new[] { true, false })
        {
            var e = CGEventCreateKeyboardEvent(src, v, down);
            if (e == IntPtr.Zero) continue;
            CGEventSetFlags(e, 0x100000 | 0x8); // ⌘, the left one
            CGEventPost(1, e);
            ObjC.Release(e);
        }
        ObjC.Release(src);
    }

    // ---------- windows ----------

    static IntPtr Handle(Window w) => Mac && w.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle h ? h.NSWindow : IntPtr.Zero;

    /// <summary>
    /// A small helper window: above normal windows, on every space and over full-screen apps, no system shadow (ours is drawn)
    /// and no opening animation.
    /// </summary>
    public static void Dress(Window w, int level = 25)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        ObjC.SetBool(h, ObjC.Sel("setHasShadow:"), false);
        ObjC.SendVoid(h, ObjC.Sel("setLevel:"), level);
        ObjC.SendVoid(h, ObjC.Sel("setCollectionBehavior:"), 1 | 16 | 64 | 256); // all spaces, stationary, not in ⌘` , over full-screen apps
        ObjC.SendVoid(h, ObjC.Sel("setAnimationBehavior:"), 2);
    }

    /// <summary>The whole window takes clicks and drags, transparent parts too.</summary>
    public static void TakeMouse(Window w) { if (Handle(w) is var h && h != IntPtr.Zero) ObjC.SetBool(h, ObjC.Sel("setIgnoresMouseEvents:"), false); }

    static IntPtr _activity;
    /// <summary>
    /// macOS slows down apps without a visible window (App Nap): copies and drags to the screen edge would be missed. The Mac
    /// itself may still go to sleep.
    /// </summary>
    public static void StayAwake()
    {
        if (!Mac || _activity != IntPtr.Zero) return;
        using var pool = ObjC.Pool.Open();
        _activity = ObjC.Retain(ObjC.Send(ObjC.Call("NSProcessInfo", "processInfo"), ObjC.Sel("beginActivityWithOptions:reason:"), 0x00EFFFFF, ObjC.Str("Clipboard history")));
    }

    /// <summary>Gives the focus back after a start at login (the window system takes it at every start).</summary>
    public static void StepBack() { if (Mac) ObjC.SendVoid(ObjC.Call("NSApplication", "sharedApplication"), ObjC.Sel("deactivate")); }

    /// <summary>Covers a whole screen, menu bar and Dock included.</summary>
    public static void Cover(Window w, PixelRect r)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        Dress(w, 1000);
        // AppKit counts from the bottom of the main screen
        double mainHeight = CGDisplayBounds(CGMainDisplayID()).H;
        ObjC.SendFrame(h, ObjC.Sel("setFrame:display:"), new CGRect { X = r.X, Y = mainHeight - r.Y - r.Height, W = r.Width, H = r.Height }, true);
    }

    /// <summary>Makes a window invisible for a screen capture, and visible again.</summary>
    public static void Hide(Window w, bool hide)
    {
        if (w == null) return;
        w.Opacity = hide ? 0 : 1;
        var h = Handle(w);
        if (h != IntPtr.Zero) ObjC.SendDouble(h, ObjC.Sel("setAlphaValue:"), hide ? 0 : 1);
    }

    /// <summary>Brings the app and this window to the front (the shortcut and menu bar clicks allow it).</summary>
    public static void Front(Window w)
    {
        w.Activate();
        if (!Mac) return;
        ObjC.SetBool(ObjC.Call("NSApplication", "sharedApplication"), ObjC.Sel("activateIgnoringOtherApps:"), true);
        var h = Handle(w);
        if (h != IntPtr.Zero) ObjC.SendVoid(h, ObjC.Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
    }

    // ---------- screens ----------

    public static List<Monitor> Monitors(Window w)
    {
        double k = w.DesktopScaling;
        var l = w.Screens.All.OrderByDescending(s => s.IsPrimary).Select(s => new Monitor(s.Bounds, s.WorkingArea, k)).ToList();
        if (l.Count == 0) l.Add(new Monitor(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1080), 1));
        return l;
    }

    /// <summary>The screen at this point, or the nearest one.</summary>
    public static Monitor MonitorAt(Window w, int x, int y)
    {
        var all = Monitors(w);
        foreach (var m in all) if (Placement.Contains(m.Bounds, x, y)) return m;
        static double Far(PixelRect r, int x, int y) => Math.Pow(Math.Max(0, Math.Max(r.X - x, x - r.Right)), 2) + Math.Pow(Math.Max(0, Math.Max(r.Y - y, y - r.Bottom)), 2);
        return all.OrderBy(m => Far(m.Bounds, x, y)).First();
    }

    /// <summary>Gives unused memory back (called after a tool window closes).</summary>
    public static void TrimMemory()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        if (Mac) try { malloc_zone_pressure_relief(IntPtr.Zero, 0); } catch { }
    }

    /// <summary>The user's languages in System Settings, best first ("tr-TR", "en-US"…).</summary>
    public static List<string> Languages()
    {
        if (!Mac) return new() { System.Globalization.CultureInfo.CurrentUICulture.Name };
        using var pool = ObjC.Pool.Open();
        return ObjC.Items(ObjC.Call("NSLocale", "preferredLanguages")).Select(ObjC.Text).ToList();
    }
}
