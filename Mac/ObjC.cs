using System.Runtime.InteropServices;

namespace Toolbelt;

[StructLayout(LayoutKind.Sequential)] public struct CGPoint { public double X, Y; }
[StructLayout(LayoutKind.Sequential)] public struct CGSize { public double W, H; }
[StructLayout(LayoutKind.Sequential)] public struct CGRect { public double X, Y, W, H; }

/// <summary>The Objective-C runtime: messages, strings, lists and completion blocks. Only call it on a Mac.</summary>
public static class ObjC
{
    const string Lib = "/usr/lib/libobjc.A.dylib", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(Lib)] static extern IntPtr objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(Lib)] static extern void objc_autoreleasePoolPop(IntPtr pool);
    [DllImport(CF, EntryPoint = "CFRetain")] static extern IntPtr RetainCF(IntPtr o);
    [DllImport(CF)] static extern void CFRelease(IntPtr o);

    /// <summary>
    /// AppKit is there before the first class is asked for, whoever comes first: a class of a framework that isn't loaded is simply
    /// nil, every message to it answers nil, and the first C function that gets it ends the process.
    /// </summary>
    static ObjC() { if (MacNative.Mac && !(Load("Foundation") && Load("AppKit"))) App.LogError(new DllNotFoundException("AppKit")); }

    // objc_msgSend is called with the exact argument and return types of each method
    const string Msg = "objc_msgSend";
    [DllImport(Lib, EntryPoint = Msg)] public static extern IntPtr Send(IntPtr o, IntPtr sel);
    [DllImport(Lib, EntryPoint = Msg)] public static extern IntPtr Send(IntPtr o, IntPtr sel, IntPtr a);
    [DllImport(Lib, EntryPoint = Msg)] public static extern IntPtr Send(IntPtr o, IntPtr sel, IntPtr a, IntPtr b);
    [DllImport(Lib, EntryPoint = Msg)] public static extern IntPtr Send(IntPtr o, IntPtr sel, IntPtr a, IntPtr b, IntPtr c);
    [DllImport(Lib, EntryPoint = Msg)] public static extern IntPtr SendUrlSize(IntPtr o, IntPtr sel, IntPtr url, CGSize size, double scale, nuint types);
    [DllImport(Lib, EntryPoint = Msg)] public static extern void SendVoid(IntPtr o, IntPtr sel);
    [DllImport(Lib, EntryPoint = Msg)] public static extern void SendVoid(IntPtr o, IntPtr sel, IntPtr a);
    [DllImport(Lib, EntryPoint = Msg)] public static extern void SendVoid(IntPtr o, IntPtr sel, IntPtr a, IntPtr b);
    [DllImport(Lib, EntryPoint = Msg)] public static extern void SendVoid(IntPtr o, IntPtr sel, IntPtr a, IntPtr b, IntPtr c);
    [DllImport(Lib, EntryPoint = Msg)] public static extern void SendDouble(IntPtr o, IntPtr sel, double v);
    [DllImport(Lib, EntryPoint = Msg)] public static extern void SendFrame(IntPtr o, IntPtr sel, CGRect r, [MarshalAs(UnmanagedType.I1)] bool display);
    [DllImport(Lib, EntryPoint = Msg)] public static extern void SetBool(IntPtr o, IntPtr sel, [MarshalAs(UnmanagedType.I1)] bool v);
    [DllImport(Lib, EntryPoint = Msg)] public static extern void SendBools(IntPtr o, IntPtr sel, [MarshalAs(UnmanagedType.I1)] bool a, [MarshalAs(UnmanagedType.I1)] bool b, IntPtr block);
    [DllImport(Lib, EntryPoint = Msg)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool Bool(IntPtr o, IntPtr sel);
    [DllImport(Lib, EntryPoint = Msg)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool Bool(IntPtr o, IntPtr sel, IntPtr a);
    [DllImport(Lib, EntryPoint = Msg)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool Bool(IntPtr o, IntPtr sel, IntPtr a, IntPtr b);
    [DllImport(Lib, EntryPoint = Msg)] public static extern int Int(IntPtr o, IntPtr sel);
    [DllImport(Lib, EntryPoint = Msg)] static extern CGRect RectArm(IntPtr o, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend_stret")] static extern CGRect RectX64(IntPtr o, IntPtr sel); // Intel returns large structs through memory
    public static CGRect Rect(IntPtr o, string sel) => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? RectArm(o, Sel(sel)) : RectX64(o, Sel(sel));

    static readonly Dictionary<string, IntPtr> Sels = new(), Classes = new();
    public static IntPtr Sel(string s) { lock (Sels) return Sels.TryGetValue(s, out var p) ? p : Sels[s] = sel_registerName(s); }
    public static IntPtr Class(string s) { lock (Classes) return Classes.TryGetValue(s, out var p) && p != IntPtr.Zero ? p : Classes[s] = objc_getClass(s); }

    /// <summary>Loads a system framework the app itself doesn't link to.</summary>
    public static bool Load(string framework) => NativeLibrary.TryLoad($"/System/Library/Frameworks/{framework}.framework/{framework}", out _);

    /// <summary>The value of an exported constant such as an NSString* key.</summary>
    public static unsafe IntPtr Constant(string framework, string name)
    {
        try { return NativeLibrary.TryLoad($"/System/Library/Frameworks/{framework}.framework/{framework}", out var h) && NativeLibrary.TryGetExport(h, name, out var p) ? *(IntPtr*)p : IntPtr.Zero; }
        catch { return IntPtr.Zero; }
    }

    // ---- short forms
    public static IntPtr Call(IntPtr o, string sel) => o == IntPtr.Zero ? IntPtr.Zero : Send(o, Sel(sel));
    public static IntPtr Call(IntPtr o, string sel, IntPtr a) => o == IntPtr.Zero ? IntPtr.Zero : Send(o, Sel(sel), a);
    public static IntPtr Call(string cls, string sel) => Call(Class(cls), sel);
    public static IntPtr Call(string cls, string sel, IntPtr a) => Call(Class(cls), sel, a);
    public static IntPtr New(string cls) => Call(Call(cls, "alloc"), "init");
    public static bool Can(IntPtr o, string sel) => o != IntPtr.Zero && Bool(o, Sel("respondsToSelector:"), Sel(sel));
    /// <summary>Nil stays nil (CFRetain itself ends the process on it).</summary>
    public static IntPtr Retain(IntPtr o) => o == IntPtr.Zero ? o : RetainCF(o);
    public static void Release(IntPtr o) { if (o != IntPtr.Zero) CFRelease(o); }

    public readonly struct Pool : IDisposable
    {
        readonly IntPtr _p;
        Pool(IntPtr p) => _p = p;
        public static Pool Open() => new(objc_autoreleasePoolPush());
        public void Dispose() => objc_autoreleasePoolPop(_p);
    }

    /// <summary>An autoreleased NSString.</summary>
    public static unsafe IntPtr Str(string s)
    {
        s ??= "";
        fixed (char* c = s) return Call(Send(Call("NSString", "alloc"), Sel("initWithCharacters:length:"), (IntPtr)c, s.Length), "autorelease");
    }

    public static string Text(IntPtr nsString)
    {
        if (nsString == IntPtr.Zero) return null;
        var utf8 = Call(nsString, "UTF8String");
        if (utf8 != IntPtr.Zero) return Marshal.PtrToStringUTF8(utf8);
        var d = Bytes(Send(nsString, Sel("dataUsingEncoding:allowLossyConversion:"), 4, 1)); // broken characters inside
        return d == null ? null : System.Text.Encoding.UTF8.GetString(d);
    }

    public static byte[] Bytes(IntPtr nsData)
    {
        if (nsData == IntPtr.Zero) return null;
        int n = (int)Call(nsData, "length");
        var b = new byte[n];
        if (n > 0) Marshal.Copy(Call(nsData, "bytes"), b, 0, n);
        return b;
    }

    public static unsafe IntPtr Data(byte[] b) { fixed (byte* p = b) return Send(Class("NSData"), Sel("dataWithBytes:length:"), (IntPtr)p, b.Length); }

    public static IntPtr FileUrl(string path) => string.IsNullOrEmpty(path) ? IntPtr.Zero : Call("NSURL", "fileURLWithPath:", Str(path));

    public static IntPtr Array(IReadOnlyList<IntPtr> items)
    {
        var a = Call("NSMutableArray", "array");
        foreach (var i in items) if (i != IntPtr.Zero) SendVoid(a, Sel("addObject:"), i); // nil would be an exception
        return a;
    }

    public static IEnumerable<IntPtr> Items(IntPtr nsArray)
    {
        long n = nsArray == IntPtr.Zero ? 0 : (long)Call(nsArray, "count");
        for (long i = 0; i < n; i++) yield return Call(nsArray, "objectAtIndex:", (IntPtr)i);
    }

    // ---------- completion blocks: void (^)(id result, NSError *error) ----------

    [StructLayout(LayoutKind.Sequential)] struct BlockInfo { public nuint Reserved, Size; public IntPtr Signature; }
    [StructLayout(LayoutKind.Sequential)] unsafe struct Block { public IntPtr Isa; public int Flags, Reserved; public IntPtr Invoke; public BlockInfo* Info; public IntPtr State; }

    static unsafe BlockInfo* _info;
    static IntPtr _stackBlock;

    /// <summary>
    /// Calls a method that answers through a completion block and waits (without blocking) for the answer. The result is
    /// retained: give it back with <see cref="Release"/>. Zero = error (<paramref name="quiet"/>: not logged) or no answer in time
    /// (logged, unless <paramref name="noAnswer"/> takes care of it).
    /// </summary>
    public static async Task<IntPtr> Ask(Action<IntPtr> call, int timeoutMs = 8000, bool quiet = false, Action noAnswer = null)
    {
        var tcs = new TaskCompletionSource<IntPtr>(quiet, TaskCreationOptions.RunContinuationsAsynchronously);
        Start(call, tcs);
        if (await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs)) != tcs.Task && tcs.TrySetResult(IntPtr.Zero)) { if (noAnswer != null) noAnswer(); else App.LogError(new TimeoutException("No answer from the system call")); return IntPtr.Zero; }
        return await tcs.Task;
    }

    static unsafe void Start(Action<IntPtr> call, TaskCompletionSource<IntPtr> tcs)
    {
        if (_info == null)
        {
            NativeLibrary.TryLoad("/usr/lib/libSystem.B.dylib", out var sys);
            _stackBlock = NativeLibrary.GetExport(sys, "_NSConcreteStackBlock");
            var i = (BlockInfo*)NativeMemory.AllocZeroed((nuint)sizeof(BlockInfo));
            i->Size = (nuint)sizeof(Block);
            i->Signature = Marshal.StringToCoTaskMemUTF8("v24@?0@8@16");
            _info = i;
        }
        // a block on the stack: the called method copies it to the heap when it keeps it
        var b = new Block { Isa = _stackBlock, Flags = 1 << 30 /* has a signature */, Invoke = (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)&Answer, Info = _info, State = GCHandle.ToIntPtr(GCHandle.Alloc(tcs)) };
        call((IntPtr)(&b));
    }

    /// <summary>Calls a method that wants a completion block whose answer isn't needed (whatever its arguments are).</summary>
    public static unsafe void IgnoreAnswer(Action<IntPtr> call)
    {
        NativeLibrary.TryLoad("/usr/lib/libSystem.B.dylib", out var sys);
        var i = (BlockInfo*)NativeMemory.AllocZeroed((nuint)sizeof(BlockInfo)); // kept: the copied block points to it
        i->Size = (nuint)sizeof(Block);
        var b = new Block { Isa = NativeLibrary.GetExport(sys, "_NSConcreteStackBlock"), Invoke = (IntPtr)(delegate* unmanaged<IntPtr, void>)&Nothing, Info = i };
        call((IntPtr)(&b));
    }
    [UnmanagedCallersOnly] static void Nothing(IntPtr block) { }

    [UnmanagedCallersOnly]
    static unsafe void Answer(IntPtr block, IntPtr result, IntPtr error)
    {
        try
        {
            var h = GCHandle.FromIntPtr(((Block*)block)->State);
            var tcs = (TaskCompletionSource<IntPtr>)h.Target;
            h.Free();
            Retain(result);
            if (result == IntPtr.Zero && error != IntPtr.Zero && tcs.Task.AsyncState is not true) App.LogError(new Exception("System answer: " + Text(Call(error, "localizedDescription"))));
            if (!tcs.TrySetResult(result)) Release(result); // too late: nobody waits any more
        }
        catch (Exception e) { App.LogError(e); }
    }
}
