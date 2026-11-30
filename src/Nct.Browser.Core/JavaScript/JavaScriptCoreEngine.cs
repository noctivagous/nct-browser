using System.Runtime.InteropServices;
using System.Text;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

/// <summary>A script evaluation failed; Message carries the JS exception's string form.</summary>
public sealed class JavaScriptException(string message) : Exception(message);

/// <summary>
/// JavaScriptCore (WinCairo-family build) behind IJsEngine, via the flat C API.
/// Verified end to end by spikes/JavaScriptCore (evaluate, callbacks, GC
/// protection, exceptions). v1 scope: Evaluate with primitive results —
/// numbers, strings, booleans, null/undefined; objects come back as their
/// string form until DOM bindings give them somewhere to live. One context per
/// engine, calls serialized; values are converted immediately, none are held
/// across calls, so no JSValueProtect bookkeeping is needed yet.
/// The native DLLs are not committed (JavaScriptCore.dll alone is ~35 MB);
/// see JavaScript/native/README.md for how to obtain them.
/// </summary>
public sealed class JavaScriptCoreEngine : IJsEngine
{
    private const string Lib = "JavaScriptCore";

    private static readonly Lazy<bool> available = new(() =>
        NativeLibrary.TryLoad(Lib, typeof(JavaScriptCoreEngine).Assembly, null, out _));
    public static bool IsAvailable => available.Value;

    private readonly object gate = new();
    private IntPtr group;
    private IntPtr context;
    private DomBindings? dom;
    private bool disposed;

    /// <summary>Installs (or replaces) the `document` global, bound to the given
    /// managed document. Script mutations go through the document façade and its
    /// mutation journal, like any other edit.</summary>
    public void BindDocument(BrowserDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            dom?.Dispose();
            dom = new DomBindings(context, document);
        }
    }

    /// <summary>Dispatches a bubbling click event from the given node through the
    /// DOM bindings. Returns true when a listener called preventDefault.</summary>
    public bool DispatchClick(BrowserDocument.Node target)
    {
        ArgumentNullException.ThrowIfNull(target);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return dom?.DispatchEvent(target, "click") ?? false;
        }
    }

    /// <summary>Errors thrown by event listeners during dispatch (diagnostics).</summary>
    public IReadOnlyList<string> DispatchErrors
    {
        get { lock (gate) { return dom?.DispatchErrors.ToArray() ?? []; } }
    }

    public JavaScriptCoreEngine()
    {
        if (!IsAvailable)
            throw new NotSupportedException("The JavaScriptCore native library is not present in this build. See src/Nct.Browser.Core/JavaScript/native/README.md.");
        group = JSContextGroupCreate();
        context = JSGlobalContextCreateInGroup(group, IntPtr.Zero);
        if (group == IntPtr.Zero || context == IntPtr.Zero)
            throw new InvalidOperationException("JavaScriptCore failed to create a script context.");
    }

    public object? Evaluate(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var jsScript = JSStringCreateWithUTF8CString(script);
            // A zero string means the UTF-8 conversion failed; evaluating a
            // null script would silently no-op (the U+2019 bug — any script
            // containing a right single quote vanished without a trace).
            if (jsScript == IntPtr.Zero) throw new InvalidOperationException("JavaScriptCore could not convert the script text to UTF-8.");
            try
            {
                var result = JSEvaluateScript(context, jsScript, IntPtr.Zero, IntPtr.Zero, 1, out var exception);
                if (exception != IntPtr.Zero) throw new JavaScriptException(ValueToString(exception));
                return Convert(result);
            }
            finally { JSStringRelease(jsScript); }
        }
    }

    private object? Convert(IntPtr value)
    {
        if (value == IntPtr.Zero) return null;
        return JSValueGetType(context, value) switch
        {
            1 or 0 => null,                                     // null, undefined
            2 => JSValueToBoolean(context, value),              // boolean
            3 => JSValueToNumber(context, value, out _),        // number
            4 => ValueToString(value),                          // string
            _ => ValueToString(value)                           // object/symbol/bigint: string form in v1
        };
    }

    private string ValueToString(IntPtr value)
    {
        var copy = JSValueToStringCopy(context, value, out _);
        if (copy == IntPtr.Zero) return "";
        try
        {
            var buffer = new byte[8192];
            var length = JSStringGetUTF8CString(copy, buffer, (nuint)buffer.Length);
            if (length > (nuint)buffer.Length)
            {
                buffer = new byte[length];
                length = JSStringGetUTF8CString(copy, buffer, (nuint)buffer.Length);
            }
            return Encoding.UTF8.GetString(buffer, 0, (int)length - 1);
        }
        finally { JSStringRelease(copy); }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            dom?.Dispose();
            dom = null;
            if (context != IntPtr.Zero) JSGlobalContextRelease(context);
            if (group != IntPtr.Zero) JSContextGroupRelease(group);
            context = group = IntPtr.Zero;
        }
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSContextGroupCreate();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSContextGroupRelease(IntPtr group);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSGlobalContextCreateInGroup(IntPtr group, IntPtr globalObjectClass);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSGlobalContextRelease(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSStringCreateWithUTF8CString([MarshalAs(UnmanagedType.LPUTF8Str)] string str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSStringRelease(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetUTF8CString(IntPtr str, byte[] buffer, nuint size);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSEvaluateScript(IntPtr ctx, IntPtr script, IntPtr thisObject, IntPtr sourceURL, int startingLineNumber, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern uint JSValueGetType(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern bool JSValueToBoolean(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern double JSValueToNumber(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueToStringCopy(IntPtr ctx, IntPtr value, out IntPtr exception);
}
