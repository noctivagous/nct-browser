using System.Runtime.InteropServices;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    // ---- FileReader (FileAPI, F3) --------------------------------
    //
    // readAsText / readAsArrayBuffer over the in-memory blob bytes,
    // delivered as a posted task (the file's readAsText-then-onload
    // order requires async delivery). readyState, result, and error
    // follow the spec's three states; abort() during LOADING drops
    // the pending read and fires abort + loadend. Only the handler
    // properties the F3 files use (onload/onerror) plus the abort
    // pair (onabort) and loadend (onloadend) are exposed; progress
    // events are not generated for memory blobs.

    private IntPtr fileReaderClass;

    private sealed class FileReaderState
    {
        public required DomBindings Bindings;
        public IntPtr Self;
        public int ReadyState;
        public bool Loading;
        public bool Aborted;
        public string? TextResult;
        public byte[]? BufferResult;
        public bool AsBuffer;
        public readonly Dictionary<string, IntPtr> Handlers = new(StringComparer.Ordinal);
        public readonly Dictionary<string, List<IntPtr>> Listeners = new(StringComparer.Ordinal);
    }

    private sealed class FileReaderHolder(FileReaderState state) { public FileReaderState State = state; }

    private void InstallFileReader()
    {
        fileReaderClass = CreateClass("NctFileReader",
            [("readyState", GetFileReaderReadyState, null, 2), ("result", GetFileReaderResult, null, 2), ("error", GetFileReaderError, null, 2),
             ("onloadstart", GetFileReaderHandler, SetFileReaderHandler, 0), ("onprogress", GetFileReaderHandler, SetFileReaderHandler, 0),
             ("onload", GetFileReaderHandler, SetFileReaderHandler, 0), ("onabort", GetFileReaderHandler, SetFileReaderHandler, 0),
             ("onerror", GetFileReaderHandler, SetFileReaderHandler, 0), ("onloadend", GetFileReaderHandler, SetFileReaderHandler, 0)],
            [("readAsText", CallFileReaderReadAsText, 0), ("readAsArrayBuffer", CallFileReaderReadAsArrayBuffer, 0),
             ("readAsDataURL", CallFileReaderReadAsDataURL, 0), ("abort", CallFileReaderAbort, 0),
             ("addEventListener", CallFileReaderAddEventListener, 0), ("removeEventListener", CallFileReaderRemoveEventListener, 0)]);
        SetGlobal("__nctMakeFileReader", MakeHostFunction("makeFileReader"));
        var readerFunc = EvaluateFunction("(function FileReader(){"
            + " if (!new.target) throw new TypeError(\"Constructor FileReader requires 'new' operator.\");"
            + " var o = __nctMakeFileReader(); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        var readerIface = ClassProtoOf(fileReaderClass);
        SetProp(readerFunc, "prototype", readerIface);
        SetProp(readerIface, "constructor", readerFunc);
        RunScript("FileReader.prototype[Symbol.toStringTag] = 'FileReader';");
        SetGlobal("FileReader", readerFunc);
    }

    private IntPtr MakeFileReaderObject(IntPtr ctx)
    {
        var state = new FileReaderState { Bindings = this };
        var obj = JSObjectMake(ctx, fileReaderClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FileReaderHolder(state))));
        JSValueProtect(ctx, obj);
        state.Self = obj;
        return obj;
    }

    private static FileReaderState? FileReaderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as FileReaderHolder)?.State;
    }

    private static IntPtr GetFileReaderReadyState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, FileReaderOf(obj)?.ReadyState ?? 0);
    }

    private static IntPtr GetFileReaderResult(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = FileReaderOf(obj);
        if (state is null || state.ReadyState == 0) return JSValueMakeNull(ctx);
        if (state.AsBuffer && state.BufferResult is { } bytes) return state.Bindings.MakeArrayBufferFromBytes(ctx, bytes);
        return state.TextResult is { } text ? MakeString(ctx, text) : JSValueMakeNull(ctx);
    }

    private static IntPtr GetFileReaderError(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetFileReaderHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = FileReaderOf(obj);
        var name = Utf8FromJsString(propertyName);
        if (state is not null && name.StartsWith("on", StringComparison.Ordinal) && state.Handlers.TryGetValue(name[2..], out var fn)) return fn;
        return JSValueMakeNull(ctx);
    }

    private static bool SetFileReaderHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = FileReaderOf(obj);
        var name = Utf8FromJsString(propertyName);
        if (state is null || !name.StartsWith("on", StringComparison.Ordinal)) return true;
        var key = name[2..];
        if (IsFunctionValue(ctx, value)) { JSValueProtect(ctx, value); state.Handlers[key] = value; }
        else state.Handlers.Remove(key);
        return true;
    }

    private static IntPtr CallFileReaderAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = FileReaderOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var type = ToManagedString(ctx, ReadArg(arguments, 0));
        var fn = ReadArg(arguments, 1);
        if (!JSValueIsObject(ctx, fn)) return JSValueMakeUndefined(ctx);
        if (!state.Listeners.TryGetValue(type, out var list)) state.Listeners[type] = list = [];
        if (!list.Contains(fn)) { JSValueProtect(ctx, fn); list.Add(fn); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFileReaderRemoveEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = FileReaderOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var type = ToManagedString(ctx, ReadArg(arguments, 0));
        var fn = ReadArg(arguments, 1);
        if (state.Listeners.TryGetValue(type, out var list)) list.Remove(fn);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFileReaderReadAsText(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        FileReaderRead(ctx, thisObject, count >= 1 ? ReadArg(arguments, 0) : IntPtr.Zero, asBuffer: false, out exception);

    private static IntPtr CallFileReaderReadAsArrayBuffer(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        FileReaderRead(ctx, thisObject, count >= 1 ? ReadArg(arguments, 0) : IntPtr.Zero, asBuffer: true, out exception);

    private static IntPtr CallFileReaderReadAsDataURL(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = FileReaderOf(thisObject);
        if (state is null) return JSValueMakeUndefined(ctx);
        // Not implemented: the F3 files only read text and buffers.
        exception = state.Bindings.MakeNamedError("NotSupportedError", "FileReader.readAsDataURL is not implemented.");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr FileReaderRead(IntPtr ctx, IntPtr thisObject, IntPtr blobValue, bool asBuffer, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = FileReaderOf(thisObject);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (BlobOf(ctx, blobValue) is not { } blob)
        {
            exception = state.Bindings.MakeNamedError("TypeError", "FileReader read requires a Blob argument.");
            return JSValueMakeUndefined(ctx);
        }
        if (state.Loading)
        {
            exception = state.Bindings.MakeNamedError("InvalidStateError", "FileReader is already reading.");
            return JSValueMakeUndefined(ctx);
        }
        state.Loading = true;
        state.Aborted = false;
        state.AsBuffer = asBuffer;
        state.TextResult = null;
        state.BufferResult = null;
        state.ReadyState = 1;
        var bindings = state.Bindings;
        var data = blob.Data;
        bindings.scheduler.Post(() =>
        {
            if (state.Aborted) return;
            state.Loading = false;
            if (asBuffer) state.BufferResult = data;
            else state.TextResult = System.Text.Encoding.UTF8.GetString(data);
            state.ReadyState = 2;
            bindings.FireFileReaderEvent(state, "load");
            bindings.FireFileReaderEvent(state, "loadend");
        });
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFileReaderAbort(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = FileReaderOf(thisObject);
        if (state is null || !state.Loading) return JSValueMakeUndefined(ctx);
        state.Aborted = true;
        state.Loading = false;
        state.TextResult = null;
        state.BufferResult = null;
        state.ReadyState = 2;
        var bindings = state.Bindings;
        bindings.scheduler.Post(() =>
        {
            bindings.FireFileReaderEvent(state, "abort");
            bindings.FireFileReaderEvent(state, "loadend");
        });
        return JSValueMakeUndefined(ctx);
    }

    private void FireFileReaderEvent(FileReaderState state, string type)
    {
        var evState = new EventState { Type = type, TargetObject = state.Self, CurrentObject = state.Self, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(evState)));
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            if (state.Listeners.TryGetValue(type, out var list))
                foreach (var fn in list.ToArray())
                {
                    JSObjectCallAsFunction(context, fn, state.Self, 1, args, out var ex);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                }
            if (state.Handlers.TryGetValue(type, out var handler))
            {
                JSObjectCallAsFunction(context, handler, state.Self, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
            }
        }
        finally { Marshal.FreeHGlobal(args); }
    }
}
