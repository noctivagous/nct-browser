using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Nct.Layout.Browser;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Lexbor;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{

    // ---- text encoding and Blob (API programme, slice 4a) ------------

    //
    // TextEncoder/TextDecoder cover UTF-8 (plus the Latin1 labels
    // the WHATWG encoding standard maps to windows-1252, decoded
    // here as ISO-8859-1). Blob parts accept strings, buffer
    // sources and other Blobs. The constructors are evaluated
    // functions for the same measured reason as the interfaces
    // (JSObjectMakeConstructor reports typeof "object").

    private void InstallTextBlobAndFile()
    {
        textEncoderClass = CreateClass("NctTextEncoder",
            [("encoding", getTextEncoderEncoding, null, 2)],
            [("encode", callTextEncode, 0), ("encodeInto", callTextEncodeInto, 0)]);
        textDecoderClass = CreateClass("NctTextDecoder",
            [("encoding", getTextDecoderEncoding, null, 2), ("fatal", getTextDecoderFatal, null, 2), ("ignoreBOM", getTextDecoderIgnoreBom, null, 2)],
            [("decode", callTextDecode, 0)]);
        // Blob and File follow the MakeInterface pattern: evaluated
        // factory functions (a call without 'new' throws on the
        // new.target guard) whose .prototype is the class's own
        // prototype object, so instances keep their methods and
        // instanceof works through the function chain. File's
        // prototype chains to Blob's; both carry their
        // Symbol.toStringTag. (JSObjectMakeConstructor objects are
        // typeof 'object' on this JavaScriptCore build — measured in
        // section 83 — so the URL-style constructor cannot serve
        // here.)
        blobClass = CreateClass("Blob",
            [("size", getBlobSize, null, 2), ("type", getBlobType, null, 2)],
            [("text", callBlobText, 0), ("arrayBuffer", callBlobArrayBuffer, 0), ("slice", callBlobSlice, 0)]);
        fileClass = CreateClass("File",
            [("size", getBlobSize, null, 2), ("type", getBlobType, null, 2), ("name", getFileName, null, 2), ("lastModified", getFileLastModified, null, 2)],
            [("text", callBlobText, 0), ("arrayBuffer", callBlobArrayBuffer, 0), ("slice", callBlobSlice, 0)]);
        SetGlobal("__nctMakeBlob", MakeHostFunction("makeBlob"));
        SetGlobal("__nctMakeFile", MakeHostFunction("makeFile"));
        InstallFileReader();
        InstallDataTransfer();
        var blobFunc = EvaluateFunction("(function Blob(...args){"
            + " if (!new.target) throw new TypeError(\"Constructor Blob requires 'new' operator.\");"
            + " var o = __nctMakeBlob(args[0], args[1]);"
            + " Object.setPrototypeOf(o, new.target.prototype); return o; })");
        var fileFunc = EvaluateFunction("(function File(bits, name){"
            + " if (!new.target) throw new TypeError(\"Constructor File requires 'new' operator.\");"
            + " var o = __nctMakeFile(bits, name, arguments.length > 2 ? arguments[2] : undefined);"
            + " Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("Blob", blobFunc);
        SetGlobal("File", fileFunc);
        var blobIface = ClassProtoOf(blobClass);
        var fileIface = ClassProtoOf(fileClass);
        SetProp(blobFunc, "prototype", blobIface);
        SetProp(fileFunc, "prototype", fileIface);
        SetProp(blobIface, "constructor", blobFunc);
        SetProp(fileIface, "constructor", fileFunc);
        JSObjectSetPrototype(context, fileIface, blobIface);
        RunScript("Blob.prototype[Symbol.toStringTag] = 'Blob';"
            + "File.prototype[Symbol.toStringTag] = 'File';");
        SetGlobal("__nctMakeTextEncoder", MakeHostFunction("makeTextEncoder"));
        SetGlobal("__nctMakeTextDecoder", MakeHostFunction("makeTextDecoder"));
        SetGlobal("TextEncoder", EvaluateFunction("(function TextEncoder() { return __nctMakeTextEncoder(); })"));
        SetGlobal("TextDecoder", EvaluateFunction("(function TextDecoder(label, options) { return __nctMakeTextDecoder(label, options); })"));
        // The Blob/File sequence helper: iterates the parts argument
        // through the engine's own iterator protocol (custom iterables,
        // live arrays and throwing getters behave as specified) and
        // hands the collected items back for byte conversion.
        blobSeqHelper = EvaluateFunction("(function __nctBlobSeq(parts) {"
            + " if (parts === undefined) return [];"
            + " if ((typeof parts !== 'object' && typeof parts !== 'function') || parts === null)"
            + " throw new TypeError('Blob parts must be a sequence');"
            + " var out = []; for (var item of parts) out.push(item); return out; })");
    }

    private IntPtr MakeTextEncoderObject(IntPtr ctx)
    {
        var obj = JSObjectMake(ctx, textEncoderClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private IntPtr MakeTextDecoderObject(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var label = args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) ? ToManagedString(ctx, args[0]) : "utf-8";
        // Labels resolve through the shared WHATWG table (the same
        // boundary the transport decodes through); an unknown label
        // is a RangeError.
        if (!TextEncodings.TryResolveLabel(label, out var info))
        {
            exception = MakeNamedError("RangeError", $"The encoding label '{label}' is not supported.");
            return JSValueMakeUndefined(ctx);
        }
        var fatal = false;
        var ignoreBom = false;
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            fatal = JSValueToBoolean(ctx, GetNamedProp(ctx, args[1], "fatal"));
            ignoreBom = JSValueToBoolean(ctx, GetNamedProp(ctx, args[1], "ignoreBOM"));
        }
        var state = new TextDecoderState
        {
            Decoder = new IncrementalDecoder(info, fatal, ignoreBom),
            Canonical = info.CanonicalName,
            Fatal = fatal,
            IgnoreBom = ignoreBom,
        };
        var obj = JSObjectMake(ctx, textDecoderClass, GCHandle.ToIntPtr(GCHandle.Alloc(new TextDecoderHolder(state, this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private static TextDecoderState? DecoderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as TextDecoderHolder)?.State;
    }

    private static BlobHolder? BlobHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as BlobHolder;
    }

    private static FileHolder? FileHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as FileHolder;
    }

    private static BlobState? BlobOf(IntPtr ctx, IntPtr obj)
    {
        if (!JSValueIsObject(ctx, obj)) return null;
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero) return null;
        return GCHandle.FromIntPtr(priv).Target switch
        {
            BlobHolder blob => blob.State,
            FileHolder file => file.State,
            _ => null,
        };
    }

    /// <summary>Reads a BufferSource (typed array, ArrayBuffer, or
    /// DataView-shaped object) into managed bytes. Lengths come
    /// from the dedicated ByteLength functions — the BytesPtr
    /// out-parameters read 0 on this JavaScriptCore build.</summary>
    private static byte[]? BytesFromBufferSource(IntPtr ctx, IntPtr value)
    {
        if (!JSValueIsObject(ctx, value)) return null;
        var kind = JSValueGetTypedArrayType(ctx, value);
        IntPtr ptr;
        nuint length;
        if (kind == 9)
        {
            ptr = JSObjectGetArrayBufferBytesPtr(ctx, value, out _);
            length = JSObjectGetArrayBufferByteLength(ctx, value);
        }
        else if (kind is >= 0 and <= 8 or 11 or 12)
        {
            ptr = JSObjectGetTypedArrayBytesPtr(ctx, value, out _);
            length = JSObjectGetTypedArrayByteLength(ctx, value);
        }
        else
        {
            var buffer = GetNamedProp(ctx, value, "buffer");
            if (buffer == IntPtr.Zero || !JSValueIsObject(ctx, buffer)) return null;
            var basePtr = JSObjectGetArrayBufferBytesPtr(ctx, buffer, out _);
            if (basePtr == IntPtr.Zero) return null;
            var offset = (int)JSValueToNumber(ctx, GetNamedProp(ctx, value, "byteOffset"), out _);
            var len = (int)JSValueToNumber(ctx, GetNamedProp(ctx, value, "byteLength"), out _);
            ptr = basePtr + offset;
            length = (nuint)len;
        }
        if (ptr == IntPtr.Zero || length > 256 * 1024 * 1024) return null;
        var bytes = new byte[(int)length];
        if (bytes.Length > 0) Marshal.Copy(ptr, bytes, 0, bytes.Length);
        return bytes;
    }

    private IntPtr MakeUint8Array(IntPtr ctx, byte[] bytes)
    {
        var array = JSObjectMakeTypedArray(ctx, 3, (nuint)bytes.Length, out _);
        if (array == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var ptr = JSObjectGetTypedArrayBytesPtr(ctx, array, out _);
        if (ptr != IntPtr.Zero && bytes.Length > 0) Marshal.Copy(bytes, 0, ptr, bytes.Length);
        JSValueProtect(ctx, array);
        return array;
    }

    private IntPtr MakeArrayBufferFromBytes(IntPtr ctx, byte[] bytes)
    {
        var buffer = CryptoMalloc((nuint)bytes.Length);
        if (bytes.Length > 0) Marshal.Copy(bytes, 0, buffer, bytes.Length);
        return JSObjectMakeArrayBufferWithBytesNoCopy(ctx, buffer, (nuint)bytes.Length, arrayBufferDeallocator, IntPtr.Zero);
    }

    // ---- Blob / File construction (FileAPI) ------------------------

    //
    // Parts iterate through the engine's own iterator protocol (the
    // __nctBlobSeq helper): custom iterables, live arrays and throwing
    // getters behave as specified, and a non-object parts argument is
    // a TypeError. Each item is a Blob (bytes as-is), a buffer source
    // (raw bytes) or stringified to UTF-8; endings:"native" rewrites
    // newlines in the stringified parts. Option getters that throw
    // propagate exactly.

    private IntPtr MakeBlobFromHost(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var parts = args.Length >= 1 ? args[0] : JSValueMakeUndefined(ctx);
        var options = args.Length >= 2 ? args[1] : JSValueMakeUndefined(ctx);
        if (BuildBlobState(ctx, parts, options, out var state, out exception) is not { } built || exception != IntPtr.Zero)
            return JSValueMakeUndefined(ctx);
        var obj = JSObjectMake(ctx, blobClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BlobHolder(built, this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private IntPtr MakeFileFromHost(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 1 || JSValueIsUndefined(ctx, args[0]))
        {
            exception = MakeNamedError("TypeError", "File bits are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (args.Length < 2 || JSValueIsUndefined(ctx, args[1]))
        {
            exception = MakeNamedError("TypeError", "File name is required.");
            return JSValueMakeUndefined(ctx);
        }
        var name = ToManagedStringEx(ctx, args[1], out exception);
        if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var options = args.Length >= 3 ? args[2] : JSValueMakeUndefined(ctx);
        if (BuildBlobState(ctx, args[0], options, out var state, out exception) is not { } built || exception != IntPtr.Zero)
            return JSValueMakeUndefined(ctx);
        built.Name = name;
        built.LastModified = FileLastModifiedOption(ctx, options, out exception);
        if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var obj = JSObjectMake(ctx, fileClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FileHolder(built, this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private BlobState? BuildBlobState(IntPtr ctx, IntPtr partsValue, IntPtr optionsValue, out BlobState? state, out IntPtr exception)
    {
        state = null;
        var endingsNative = BlobEndingsNative(ctx, optionsValue, this, out exception);
        if (exception != IntPtr.Zero) return null;
        var type = BlobTypeOption(ctx, optionsValue, out exception);
        if (exception != IntPtr.Zero) return null;
        var items = BlobPartsArray(ctx, partsValue, out exception);
        if (exception != IntPtr.Zero) return null;
        var length = (int)JSValueToNumber(ctx, GetNamedProp(ctx, items, "length"), out _);
        var chunks = new List<byte[]>();
        for (uint i = 0; i < Math.Min(length, 100000); i++)
        {
            chunks.Add(BlobPartBytesEx(ctx, JSObjectGetPropertyAtIndex(ctx, items, i, out _), endingsNative, out exception));
            if (exception != IntPtr.Zero) return null;
        }
        var total = chunks.Sum(c => c.Length);
        var data = new byte[total];
        var at = 0;
        foreach (var chunk in chunks) { chunk.CopyTo(data, at); at += chunk.Length; }
        state = new BlobState { Data = data, Type = type };
        return state;
    }

    private IntPtr BlobPartsArray(IntPtr ctx, IntPtr parts, out IntPtr exception)
    {
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, parts);
            return JSObjectCallAsFunction(ctx, blobSeqHelper, JSContextGetGlobalObject(ctx), 1, buffer, out exception);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static byte[] BlobPartBytesEx(IntPtr ctx, IntPtr part, bool endingsNative, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BlobOf(ctx, part) is { } blob) return blob.Data;
        if (BytesFromBufferSource(ctx, part) is { } buffer) return buffer;
        var text = ToManagedStringEx(ctx, part, out exception);
        if (exception != IntPtr.Zero) return [];
        return System.Text.Encoding.UTF8.GetBytes(ApplyEndings(text, endingsNative));
    }

    /// <summary>F3: endings:"native" rewrites every line break --
    /// CR, LF, and CRLF each become one native break (CRLF on
    /// Windows, LF elsewhere). The old two-Replace chain missed
    /// lone CRs.</summary>
    private static string ApplyEndings(string text, bool native)
    {
        if (!native) return text;
        var breaks = OperatingSystem.IsWindows() ? "\r\n" : "\n";
        if (text.IndexOfAny(['\r', '\n']) < 0) return text;
        var out_ = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r')
            {
                out_.Append(breaks);
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
            }
            else if (c == '\n') out_.Append(breaks);
            else out_.Append(c);
        }
        return out_.ToString();
    }

    private static string BlobTypeOption(IntPtr ctx, IntPtr options, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (options == IntPtr.Zero || !JSValueIsObject(ctx, options)) return "";
        var raw = GetPropEx(ctx, options, "type", out exception);
        if (exception != IntPtr.Zero || raw == IntPtr.Zero || JSValueIsUndefined(ctx, raw)) return "";
        var text = ToManagedStringEx(ctx, raw, out exception);
        if (exception != IntPtr.Zero) return "";
        return text.All(c => c is >= ' ' and <= '~') ? text.ToLowerInvariant() : "";
    }

    private static bool BlobEndingsNative(IntPtr ctx, IntPtr options, DomBindings bindings, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (options == IntPtr.Zero || !JSValueIsObject(ctx, options)) return false;
        var raw = GetPropEx(ctx, options, "endings", out exception);
        if (exception != IntPtr.Zero || raw == IntPtr.Zero || JSValueIsUndefined(ctx, raw)) return false;
        var text = ToManagedStringEx(ctx, raw, out exception);
        if (exception != IntPtr.Zero) return false;
        if (text is "transparent") return false;
        if (text is "native") return true;
        exception = bindings.MakeNamedError("TypeError", "Blob endings must be 'transparent' or 'native'.");
        return false;
    }

    private static long FileLastModifiedOption(IntPtr ctx, IntPtr options, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (options == IntPtr.Zero || !JSValueIsObject(ctx, options)) return now;
        var raw = GetPropEx(ctx, options, "lastModified", out exception);
        if (exception != IntPtr.Zero || raw == IntPtr.Zero || JSValueIsUndefined(ctx, raw)) return now;
        var number = JSValueToNumber(ctx, raw, out _);
        if (double.IsNaN(number)) return 0;
        if (number >= long.MaxValue) return long.MaxValue;
        if (number <= long.MinValue) return long.MinValue;
        return (long)Math.Truncate(number);
    }

    private static DomBindings? BindingsOfBlobObject(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target switch
        {
            BlobHolder blob => blob.Bindings,
            FileHolder file => file.Bindings,
            _ => null,
        };
    }

    private static IntPtr GetTextEncoderEncoding(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, "utf-8");
    }

    private static IntPtr CallTextEncode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(thisObject);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var text = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) : "";
        return bindings.MakeUint8Array(ctx, System.Text.Encoding.UTF8.GetBytes(text));
    }

    /// <summary>TextEncoder.encodeInto: writes the UTF-8 bytes into a
    /// Uint8Array destination, stopping at the first code point that
    /// would overflow, and reports {read, written}. Bytes past
    /// 'written' are never touched. A lone surrogate encodes as
    /// U+FFFD and consumes one unit; a pair consumes two.</summary>
    private static IntPtr CallTextEncodeInto(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(thisObject);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var text = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) : "";
        // JSTypedArrayType 3 is Uint8Array; anything else (clamped
        // arrays, buffers, views) is a TypeError.
        if (count < 2 || JSValueGetTypedArrayType(ctx, ReadArg(arguments, 1)) != 3)
        {
            exception = bindings.MakeNamedError("TypeError", "encodeInto requires a Uint8Array destination.");
            return JSValueMakeUndefined(ctx);
        }
        var dest = ReadArg(arguments, 1);
        var ptr = JSObjectGetTypedArrayBytesPtr(ctx, dest, out _);
        var capacity = (long)JSObjectGetTypedArrayByteLength(ctx, dest);
        var read = 0;
        var written = 0;
        var at = 0;
        while (at < text.Length)
        {
            byte[] encoded;
            int units;
            var c = text[at];
            if (char.IsHighSurrogate(c) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]))
            {
                encoded = System.Text.Encoding.UTF8.GetBytes(text.Substring(at, 2));
                units = 2;
            }
            else if (char.IsSurrogate(c))
            {
                encoded = [0xEF, 0xBF, 0xBD];
                units = 1;
            }
            else
            {
                encoded = System.Text.Encoding.UTF8.GetBytes(text.Substring(at, 1));
                units = 1;
            }
            if (written + encoded.Length > capacity) break;
            if (encoded.Length > 0) Marshal.Copy(encoded, 0, ptr + written, encoded.Length);
            written += encoded.Length;
            read += units;
            at += units;
        }
        return bindings.JsonParse(ctx, "{\"read\":" + read + ",\"written\":" + written + "}");
    }

    private static IntPtr GetTextDecoderEncoding(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, DecoderOf(obj)?.Canonical ?? "utf-8");
    }

    private static IntPtr GetTextDecoderFatal(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, DecoderOf(obj)?.Fatal ?? false);
    }

    private static IntPtr GetTextDecoderIgnoreBom(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, DecoderOf(obj)?.IgnoreBom ?? false);
    }

    private static IntPtr CallTextDecode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var priv = JSObjectGetPrivate(thisObject);
        var holder = priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as TextDecoderHolder;
        var state = holder?.State;
        if (state is null) return MakeString(ctx, "");
        var bytes = count >= 1 ? BytesFromBufferSource(ctx, ReadArg(arguments, 0)) ?? [] : [];
        // The stream option keeps an incomplete trailing sequence
        // buffered in the decoder; a plain call flushes and resets.
        var stream = count >= 2 && JSValueIsObject(ctx, ReadArg(arguments, 1))
            && JSValueToBoolean(ctx, GetNamedProp(ctx, ReadArg(arguments, 1), "stream"));
        try
        {
            return MakeString(ctx, state.Decoder.Decode(bytes, stream));
        }
        catch (TextDecodeException)
        {
            exception = holder!.Bindings.MakeNamedError("TypeError", "The encoded data was not valid for the decoder's encoding.");
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr GetBlobSize(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, BlobOf(ctx, obj)?.Data.Length ?? 0);
    }

    private static IntPtr GetBlobType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, BlobOf(ctx, obj)?.Type ?? "");
    }

    private static IntPtr GetFileName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, FileHolderOf(obj)?.State.Name ?? "");
    }

    private static IntPtr GetFileLastModified(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, FileHolderOf(obj)?.State.LastModified ?? 0);
    }

    private static IntPtr CallBlobText(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BlobOf(ctx, thisObject) is not { } state || BindingsOfBlobObject(thisObject) is not { } bindings)
            return JSValueMakeUndefined(ctx);
        return bindings.ResolvedPromise(ctx, MakeString(ctx, System.Text.Encoding.UTF8.GetString(state.Data)));
    }

    private static IntPtr CallBlobArrayBuffer(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BlobOf(ctx, thisObject) is not { } state || BindingsOfBlobObject(thisObject) is not { } bindings)
            return JSValueMakeUndefined(ctx);
        return bindings.ResolvedPromise(ctx, bindings.MakeArrayBufferFromBytes(ctx, state.Data));
    }

    private static long BlobSliceIndex(IntPtr ctx, IntPtr value, bool isStart, long size)
    {
        if (JSValueIsUndefined(ctx, value)) return isStart ? 0 : size;
        var number = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(number)) return 0;
        var clamped = number >= long.MaxValue ? long.MaxValue : number <= long.MinValue ? long.MinValue : (long)Math.Truncate(number);
        return clamped < 0 ? Math.Max(size + clamped, 0) : Math.Min(clamped, size);
    }

    private static IntPtr CallBlobSlice(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BlobOf(ctx, thisObject) is not { } state || BindingsOfBlobObject(thisObject) is not { } bindings)
            return JSValueMakeUndefined(ctx);
        var size = (long)state.Data.Length;
        var start = count >= 1 ? BlobSliceIndex(ctx, ReadArg(arguments, 0), isStart: true, size) : 0;
        var end = count >= 2 ? BlobSliceIndex(ctx, ReadArg(arguments, 1), isStart: false, size) : size;
        var span = (int)Math.Max(end - start, 0);
        var type = "";
        if (count >= 3 && !JSValueIsUndefined(ctx, ReadArg(arguments, 2)))
        {
            var raw = ToManagedStringEx(ctx, ReadArg(arguments, 2), out exception);
            if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
            if (raw.All(c => c is >= ' ' and <= '~')) type = raw.ToLowerInvariant();
        }
        var sliced = new BlobState { Data = state.Data.AsSpan((int)start, span).ToArray(), Type = type };
        var obj = JSObjectMake(ctx, bindings.blobClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BlobHolder(sliced, bindings))));
        JSValueProtect(ctx, obj);
        return obj;
    }
}
