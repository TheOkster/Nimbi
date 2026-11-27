using System.Runtime.InteropServices;

namespace Nimbi.Desktop.Mac;

// Small binding for the Cocoa and WebKit calls used by the sign-in windows.
internal static class MacRuntime
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string SystemLib = "/usr/lib/libSystem.B.dylib";
    private static readonly IntPtr SystemHandle = NativeLibrary.Load(SystemLib);
    private static readonly IntPtr MainQueue = NativeLibrary.GetExport(SystemHandle, "_dispatch_main_q");
    private static readonly IntPtr StackBlock = NativeLibrary.GetExport(SystemHandle, "_NSConcreteStackBlock");
    private static readonly DispatchCallback Run = RunOnMain;
    private static readonly BlockCopy CopyCapture = CopyBlockCapture;
    private static readonly BlockDispose DisposeCapture = DisposeBlockCapture;
    private static readonly BlockInvoke0 Invoke0 = block => InvokeBlock(block, 0, 0);
    private static readonly BlockInvoke1 Invoke1 = (block, arg) => InvokeBlock(block, arg, 0);
    private static readonly BlockInvoke2 Invoke2 = InvokeBlock;
    private static readonly Lazy<bool> Frameworks = new(() =>
    {
        NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        NativeLibrary.Load("/System/Library/Frameworks/WebKit.framework/WebKit");
        return true;
    });
    private static readonly int CaptureOffset = (int)Marshal.OffsetOf<BlockLiteral>(nameof(BlockLiteral.Capture));
    private static readonly IntPtr Descriptor = BuildBlockDescriptor();
    private static readonly List<Delegate> Implementations = [];

    public static void LoadFrameworks() => _ = Frameworks.Value;

    public static IntPtr Class(string name) => objc_getClass(name);
    private static IntPtr Selector(string name) => sel_registerName(name);

    public static IntPtr Send(IntPtr target, string selector) => Send0(target, Selector(selector));
    public static IntPtr Send(IntPtr target, string selector, IntPtr arg) => Send1(target, Selector(selector), arg);
    public static IntPtr Send(IntPtr target, string selector, IntPtr a, IntPtr b) => Send2(target, Selector(selector), a, b);
    public static IntPtr Send(IntPtr target, string selector, IntPtr a, IntPtr b, IntPtr c) => Send3(target, Selector(selector), a, b, c);
    public static void Tell(IntPtr target, string selector) => Tell0(target, Selector(selector));
    public static void Tell(IntPtr target, string selector, IntPtr arg) => Tell1(target, Selector(selector), arg);
    public static void Tell(IntPtr target, string selector, IntPtr a, IntPtr b) => Tell2(target, Selector(selector), a, b);
    public static void Tell(IntPtr target, string selector, IntPtr a, IntPtr b, IntPtr c) => Tell3(target, Selector(selector), a, b, c);
    public static void Tell(IntPtr target, string selector, IntPtr a, IntPtr b, IntPtr c, IntPtr d) => Tell4(target, Selector(selector), a, b, c, d);
    public static bool Flag(IntPtr target, string selector) => Flag0(target, Selector(selector)) != 0;
    public static bool IsKind(IntPtr obj, string name) => Flag1(obj, Selector("isKindOfClass:"), Class(name)) != 0;
    public static void SetFlag(IntPtr target, string selector, bool value) => TellBool(target, Selector(selector), value ? (byte)1 : (byte)0);
    public static IntPtr New(string name) => Send(Class(name), "new");
    public static IntPtr Alloc(string name) => Send(Class(name), "alloc");
    public static void Release(IntPtr obj) => Tell(obj, "release");
    public static IntPtr String(string text) => StringWithUtf8(Class("NSString"), Selector("stringWithUTF8String:"), text);
    public static string? Text(IntPtr str) => Marshal.PtrToStringUTF8(Send(str, "UTF8String"));

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct Rect(double x, double y, double width, double height)
    {
        public readonly double X = x, Y = y, Width = width, Height = height;
    }

    public static IntPtr NewWindow(Rect frame) => InitWindow(Alloc("NSWindow"),
        Selector("initWithContentRect:styleMask:backing:defer:"), frame, 11, 2, 0);
    public static IntPtr NewBrowser(Rect frame, IntPtr configuration) => InitBrowser(Alloc("WKWebView"),
        Selector("initWithFrame:configuration:"), frame, configuration);
    public static IntPtr NewUserScript(string script, bool mainFrameOnly) => InitScript(Alloc("WKUserScript"),
        Selector("initWithSource:injectionTime:forMainFrameOnly:"), String(script), 0, mainFrameOnly ? (byte)1 : (byte)0);

    public static IntPtr CreateDelegateClass(string name, string[] protocols, params (string Selector, string Encoding, Delegate Callback)[] methods)
    {
        var type = objc_allocateClassPair(Class("NSObject"), name, 0);
        if (type == IntPtr.Zero) throw new InvalidOperationException("Could not create the sign-in delegate class.");
        foreach (var protocol in protocols)
            class_addProtocol(type, objc_getProtocol(protocol));
        foreach (var (selector, encoding, callback) in methods)
        {
            if (class_addMethod(type, Selector(selector), Marshal.GetFunctionPointerForDelegate(callback), encoding) == 0)
                throw new InvalidOperationException($"Could not register the sign-in callback {selector}.");
            Implementations.Add(callback); // The runtime keeps a function pointer, not a managed reference.
        }
        objc_registerClassPair(type);
        return type;
    }

    public static void OnMain(Action action) =>
        dispatch_async_f(MainQueue, GCHandle.ToIntPtr(GCHandle.Alloc(action)), Run);

    public static void After(TimeSpan delay, Action action) =>
        dispatch_after_f(dispatch_time(0, delay.Ticks * 100), MainQueue, GCHandle.ToIntPtr(GCHandle.Alloc(action)), Run);

    private static void RunOnMain(IntPtr context)
    {
        var handle = GCHandle.FromIntPtr(context);
        var action = (Action)handle.Target!;
        handle.Free();
        RunWithPool(action);
    }

    private static void RunWithPool(Action action)
    {
        var pool = New("NSAutoreleasePool");
        try { action(); }
        catch (Exception error) { LogCallbackFailure(error); }
        finally { Tell(pool, "drain"); }
    }

    public static void LogCallbackFailure(Exception error) =>
        Console.Error.WriteLine($"macOS sign-in callback failed ({error.GetType().Name}).");

    // WebKit copies completion blocks whose lifetime extends beyond the call. The copy owns
    // a separate GC handle; its dispose helper releases that handle when WebKit is finished.
    public static void WithBlock(Action callback, Action<IntPtr> use) =>
        WithBlock((_, _) => callback(), use, Marshal.GetFunctionPointerForDelegate(Invoke0));

    public static void WithBlock(Action<IntPtr> callback, Action<IntPtr> use) =>
        WithBlock((arg, _) => callback(arg), use, Marshal.GetFunctionPointerForDelegate(Invoke1));

    public static void WithBlock(Action<IntPtr, IntPtr> callback, Action<IntPtr> use) =>
        WithBlock(callback, use, Marshal.GetFunctionPointerForDelegate(Invoke2));

    private static void WithBlock(Action<IntPtr, IntPtr> callback, Action<IntPtr> use, IntPtr invoke)
    {
        var capture = GCHandle.Alloc(callback);
        var literal = Marshal.AllocHGlobal(Marshal.SizeOf<BlockLiteral>());
        IntPtr block = 0;
        try
        {
            Marshal.StructureToPtr(new BlockLiteral
            {
                Isa = StackBlock, Flags = 1 << 25, Invoke = invoke, Descriptor = Descriptor,
                Capture = GCHandle.ToIntPtr(capture)
            }, literal, false);
            block = _Block_copy(literal);
            use(block);
        }
        finally
        {
            if (block != 0) _Block_release(block);
            Marshal.FreeHGlobal(literal);
            capture.Free();
        }
    }

    public static void CompleteNavigation(IntPtr block, bool allow)
    {
        var invoke = Marshal.ReadIntPtr(block, (int)Marshal.OffsetOf<BlockLiteral>(nameof(BlockLiteral.Invoke)));
        Marshal.GetDelegateForFunctionPointer<NavigationDecision>(invoke)(block, allow ? 1 : 0);
    }

    private static IntPtr BuildBlockDescriptor()
    {
        // Blocks ABI descriptor: reserved, literal size, copy helper, dispose helper.
        var pointer = Marshal.AllocHGlobal(4 * IntPtr.Size);
        Marshal.WriteIntPtr(pointer, 0, 0);
        Marshal.WriteIntPtr(pointer, IntPtr.Size, Marshal.SizeOf<BlockLiteral>());
        Marshal.WriteIntPtr(pointer, 2 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(CopyCapture));
        Marshal.WriteIntPtr(pointer, 3 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(DisposeCapture));
        return pointer;
    }

    private static void CopyBlockCapture(IntPtr destination, IntPtr source)
    {
        var callback = GCHandle.FromIntPtr(Marshal.ReadIntPtr(source, CaptureOffset)).Target;
        Marshal.WriteIntPtr(destination, CaptureOffset, GCHandle.ToIntPtr(GCHandle.Alloc(callback)));
    }

    private static void DisposeBlockCapture(IntPtr block) =>
        GCHandle.FromIntPtr(Marshal.ReadIntPtr(block, CaptureOffset)).Free();

    private static void InvokeBlock(IntPtr block, IntPtr first, IntPtr second)
    {
        try
        {
            var callback = (Action<IntPtr, IntPtr>)GCHandle.FromIntPtr(Marshal.ReadIntPtr(block, CaptureOffset)).Target!;
            callback(first, second);
        }
        catch (Exception error) { LogCallbackFailure(error); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockLiteral
    {
        public IntPtr Isa;
        public int Flags, Reserved;
        public IntPtr Invoke, Descriptor, Capture;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DispatchCallback(IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BlockCopy(IntPtr destination, IntPtr source);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BlockDispose(IntPtr block);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BlockInvoke0(IntPtr block);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BlockInvoke1(IntPtr block, IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BlockInvoke2(IntPtr block, IntPtr first, IntPtr second);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void NavigationDecision(IntPtr block, nint policy);

    [DllImport(ObjC)] private static extern IntPtr objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC)] private static extern IntPtr objc_getProtocol([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC)] private static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, nuint extraBytes);
    [DllImport(ObjC)] private static extern byte class_addMethod(IntPtr type, IntPtr selector, IntPtr imp, string encoding);
    [DllImport(ObjC)] private static extern byte class_addProtocol(IntPtr type, IntPtr protocol);
    [DllImport(ObjC)] private static extern void objc_registerClassPair(IntPtr type);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send0(IntPtr target, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send1(IntPtr target, IntPtr selector, IntPtr a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send2(IntPtr target, IntPtr selector, IntPtr a, IntPtr b);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send3(IntPtr target, IntPtr selector, IntPtr a, IntPtr b, IntPtr c);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Tell0(IntPtr target, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Tell1(IntPtr target, IntPtr selector, IntPtr a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Tell2(IntPtr target, IntPtr selector, IntPtr a, IntPtr b);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Tell3(IntPtr target, IntPtr selector, IntPtr a, IntPtr b, IntPtr c);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Tell4(IntPtr target, IntPtr selector, IntPtr a, IntPtr b, IntPtr c, IntPtr d);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte Flag0(IntPtr target, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte Flag1(IntPtr target, IntPtr selector, IntPtr value);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void TellBool(IntPtr target, IntPtr selector, byte value);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr StringWithUtf8(IntPtr target, IntPtr selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr InitWindow(IntPtr target, IntPtr selector, Rect frame, nuint style, nuint backing, byte defer);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr InitBrowser(IntPtr target, IntPtr selector, Rect frame, IntPtr configuration);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr InitScript(IntPtr target, IntPtr selector, IntPtr source, nint injectionTime, byte mainFrameOnly);
    [DllImport(SystemLib)] private static extern ulong dispatch_time(ulong when, long delta);
    [DllImport(SystemLib)] private static extern void dispatch_async_f(IntPtr queue, IntPtr context, DispatchCallback work);
    [DllImport(SystemLib)] private static extern void dispatch_after_f(ulong when, IntPtr queue, IntPtr context, DispatchCallback work);
    [DllImport(SystemLib)] private static extern IntPtr _Block_copy(IntPtr block);
    [DllImport(SystemLib)] private static extern void _Block_release(IntPtr block);
}
