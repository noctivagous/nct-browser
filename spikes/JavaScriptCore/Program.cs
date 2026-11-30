using System.Runtime.InteropServices;
using System.Text;

// S0 spike: can C# drive JavaScriptCore's C API from the WinCairo-family build
// shipped in Playwright's WebKit bundle? Gates: evaluate, string conversion,
// a C# callback exposed as a JS function, exception reporting, GC protection.
// Run with the WebKit bundle directory on PATH (its DLLs are JSC's dependencies).
internal static class Program
{
    private const string Lib = "JavaScriptCore";

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSContextGroupCreate();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSContextGroupRelease(IntPtr group);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSGlobalContextCreateInGroup(IntPtr group, IntPtr globalObjectClass);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSGlobalContextRelease(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSContextGetGlobalObject(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSStringCreateWithUTF8CString(string str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSStringRelease(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetUTF8CString(IntPtr str, byte[] buffer, nuint size);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSEvaluateScript(IntPtr ctx, IntPtr script, IntPtr thisObject, IntPtr sourceURL, int startingLineNumber, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern double JSValueToNumber(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueToStringCopy(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern bool JSValueIsString(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern bool JSValueIsNumber(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueProtect(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueUnprotect(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSGarbageCollect(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeFunctionWithCallback(IntPtr ctx, IntPtr name, IntPtr callback);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSObjectSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, uint attributes, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeNumber(IntPtr ctx, double number);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr JsCallback(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint argumentCount, IntPtr arguments, out IntPtr exception);

    private static IntPtr JsString(string s) => JSStringCreateWithUTF8CString(s);

    private static string FromJsString(IntPtr jsString)
    {
        var buffer = new byte[4096];
        var length = JSStringGetUTF8CString(jsString, buffer, (nuint)buffer.Length);
        return Encoding.UTF8.GetString(buffer, 0, (int)length - 1);
    }

    private static string ValueToString(IntPtr ctx, IntPtr value)
    {
        var copy = JSValueToStringCopy(ctx, value, out _);
        try { return FromJsString(copy); } finally { JSStringRelease(copy); }
    }

    private static IntPtr EvalRaw(IntPtr ctx, string script)
    {
        var jsScript = JsString(script);
        try
        {
            var result = JSEvaluateScript(ctx, jsScript, IntPtr.Zero, IntPtr.Zero, 1, out var ex);
            if (ex != IntPtr.Zero) throw new InvalidOperationException(ValueToString(ctx, ex));
            return result;
        }
        finally { JSStringRelease(jsScript); }
    }

    private static int Main()
    {
        var callback = new JsCallback((ctx, function, thisObject, count, arguments, out exception) =>
        {
            exception = IntPtr.Zero;
            double Arg(int index) => JSValueToNumber(ctx, Marshal.ReadIntPtr(arguments, index * IntPtr.Size), out _);
            return JSValueMakeNumber(ctx, (count > 0 ? Arg(0) : 0) + (count > 1 ? Arg(1) : 0));
        });
        var callbackPtr = Marshal.GetFunctionPointerForDelegate(callback);

        var group = JSContextGroupCreate();
        var ctx = JSGlobalContextCreateInGroup(group, IntPtr.Zero);
        try
        {
            var sum = EvalRaw(ctx, "1 + 2");
            Console.WriteLine($"eval 1+2: isNumber={JSValueIsNumber(ctx, sum)} value={JSValueToNumber(ctx, sum, out _)}");

            var text = EvalRaw(ctx, "'abc' + 'def'");
            Console.WriteLine($"eval string concat: isString={JSValueIsString(ctx, text)} value={ValueToString(ctx, text)}");

            var global = JSContextGetGlobalObject(ctx);
            var fnName = JsString("nctAdd");
            var fn = JSObjectMakeFunctionWithCallback(ctx, fnName, callbackPtr);
            JSObjectSetProperty(ctx, global, fnName, fn, 0, out _);
            JSStringRelease(fnName);
            var viaCallback = EvalRaw(ctx, "nctAdd(20, 22)");
            Console.WriteLine($"callback nctAdd(20,22): value={JSValueToNumber(ctx, viaCallback, out _)}");

            var kept = EvalRaw(ctx, "'kept-alive'");
            JSValueProtect(ctx, kept);
            GC.Collect();
            JSGarbageCollect(ctx);
            Console.WriteLine($"gc protect: value after collect={ValueToString(ctx, kept)}");
            JSValueUnprotect(ctx, kept);

            try { EvalRaw(ctx, "throw new Error('boom')"); Console.WriteLine("exception: NOT THROWN (bad)"); }
            catch (InvalidOperationException ex) { Console.WriteLine($"exception: text={ex.Message}"); }

            Console.WriteLine("SPIKE PASS");
            return 0;
        }
        finally
        {
            JSGlobalContextRelease(ctx);
            JSContextGroupRelease(group);
            GC.KeepAlive(callback);
        }
    }
}
