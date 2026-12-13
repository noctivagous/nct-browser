using System;
using System.Runtime.InteropServices;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    // W1 3D texture uploads. texImage3D takes the typed-array, null,
    // pixel-unpack-buffer and srcOffset forms; the TexImageSource form
    // is a named gap (slice-versus-volume semantics plus the sized
    // conversion matrix need the gates-phase verdict first).

    private int WebGlDrainDriver(WebGlState s)
    {
        if (gl is null) return 0;
        var e = gl.GetError(s.BridgeContextId);
        if (e != 0) WebGlError(s, e);
        return e;
    }

    private static int WebGlSizedBase(int internalformat) => internalformat switch
    {
        0x8229 or 0x8F94 or 0x822D or 0x822E or 0x8232 or 0x8231 or 0x8234 or 0x8233 or 0x8236 or 0x8235 => 0x1903,
        0x822B or 0x8F95 or 0x822F or 0x8230 or 0x8238 or 0x8237 or 0x823A or 0x8239 or 0x823C or 0x823B => 0x8227,
        0x8051 or 0x8C41 or 0x8D62 or 0x8F96 or 0x8C3A or 0x8C3B or 0x881B or 0x8815 => 0x1907,
        0x8D7D or 0x8D8F or 0x8D77 or 0x8D89 or 0x8D71 or 0x8D83 => 0x8D98,
        0x8058 or 0x8C43 or 0x8057 or 0x8056 or 0x8059 or 0x8F97 or 0x881A or 0x8814 => 0x1908,
        0x906F or 0x8D7C or 0x8D8E or 0x8D76 or 0x8D88 or 0x8D70 or 0x8D82 => 0x8D99,
        0x81A5 or 0x81A6 or 0x8CAC => 0x1902,
        0x88F0 or 0x8CAD => 0x84F9,
        0x8D48 => 0x1901,
        _ => 0,
    };

    // Legal upload types per sized internalformat (ES Table 3.2,
    // strict: 16F takes HALF_FLOAT only). The 16F-plus-FLOAT question
    // is a named judgment for the gates phase.
    private static bool WebGlSizedTypeOk(int internalformat, int type) => internalformat switch
    {
        0x8229 or 0x822B or 0x8051 or 0x8C41 or 0x8058 or 0x8C43 => type == 0x1401,
        0x8232 or 0x8238 or 0x8D7D or 0x8D7C => type == 0x1401,
        0x8231 or 0x8237 or 0x8D8F or 0x8D8E => type == 0x1400,
        0x8234 or 0x823A or 0x8D77 or 0x8D76 => type == 0x1403,
        0x8233 or 0x8239 or 0x8D89 or 0x8D88 => type == 0x1402,
        0x8236 or 0x823C or 0x8D71 or 0x8D70 => type == 0x1405,
        0x8235 or 0x823B or 0x8D83 or 0x8D82 => type == 0x1404,
        0x8F94 or 0x8F95 or 0x8F96 or 0x8F97 => type == 0x1400,
        0x822D or 0x822F or 0x881B or 0x881A => type == 0x140B,
        0x822E or 0x8230 or 0x8815 or 0x8814 => type == 0x1406,
        0x8056 => type is 0x1401 or 0x8033,
        0x8057 => type is 0x1401 or 0x8034,
        0x8D62 => type is 0x1401 or 0x8363,
        0x8059 => type == 0x8368,
        0x906F => type == 0x8368,
        0x8C3A or 0x8C3B => type is 0x140B or 0x1406 or 0x8C3B or 0x8C3E,
        0x81A5 => type is 0x1403 or 0x1405,
        0x81A6 => type == 0x1405,
        0x8CAC => type == 0x1406,
        0x88F0 => type == 0x84FA,
        0x8CAD => type == 0x8DAD,
        0x8D48 => type == 0x1401,
        _ => false,
    };

    // Exact byte width of one texel for a validated triple. Packed
    // types have fixed widths; the rest is components times size.
    private static long WebGlUploadPixelBytes(int format, int type) => type switch
    {
        0x8363 or 0x8033 or 0x8034 => 2,
        0x8368 or 0x8C3B or 0x8C3E or 0x84FA => 4,
        0x8DAD => 8,
        _ => (long)WebGlFormatComponents(format) * WebGlTypeSize(type),
    };

    // Required client bytes under the page unpack state. Skips offset
    // the first image only; later images advance by whole slices.
    private static long WebGlUnpackNeed(WebGlState s, int width, int height, int depth, long pixelBytes)
    {
        if (width == 0 || height == 0 || depth == 0 || pixelBytes <= 0) return 0;
        var rowLen = s.UnpackRowLength > 0 ? (long)s.UnpackRowLength : width;
        var rowBytes = rowLen * pixelBytes;
        var stride = ((rowBytes + s.UnpackAlignment - 1) / s.UnpackAlignment) * s.UnpackAlignment;
        var imageH = s.UnpackImageHeight > 0 ? (long)s.UnpackImageHeight : height;
        var slice = imageH * stride;
        var start = (long)s.UnpackSkipImages * slice + (long)s.UnpackSkipRows * stride + (long)s.UnpackSkipPixels * pixelBytes;
        return start + (depth - 1) * slice + (height - 1) * stride + (long)width * pixelBytes;
    }

    private void WebGlApplyUnpack(WebGlState s)
    {
        if (gl is null) return;
        gl.PixelStore(s.BridgeContextId, 0x0CF5, s.UnpackAlignment);
        gl.PixelStore(s.BridgeContextId, 0x0CF2, s.UnpackRowLength);
        gl.PixelStore(s.BridgeContextId, 0x806E, s.UnpackImageHeight);
        gl.PixelStore(s.BridgeContextId, 0x0CF4, s.UnpackSkipPixels);
        gl.PixelStore(s.BridgeContextId, 0x0CF3, s.UnpackSkipRows);
        gl.PixelStore(s.BridgeContextId, 0x806D, s.UnpackSkipImages);
    }

    private void WebGlRestoreUnpack(WebGlState s)
    {
        if (gl is null) return;
        gl.PixelStore(s.BridgeContextId, 0x0CF5, 4);
        gl.PixelStore(s.BridgeContextId, 0x0CF2, 0);
        gl.PixelStore(s.BridgeContextId, 0x806E, 0);
        gl.PixelStore(s.BridgeContextId, 0x0CF4, 0);
        gl.PixelStore(s.BridgeContextId, 0x0CF3, 0);
        gl.PixelStore(s.BridgeContextId, 0x806D, 0);
    }

    private void WebGlNoteTexture3D(WebGlState s, int textarget, int level, int width, int height, int depth, int internalformat)
    {
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, textarget));
        if (tex is null) return;
        tex.TexDefined = true;
        if (level == 0)
        {
            tex.TexWidth = width;
            tex.TexHeight = height;
            tex.TexDepth = depth;
            tex.TexFormat = WebGlSizedBase(internalformat);
            tex.TexInternal = internalformat;
        }
    }

    // Largest level count for the 3D and array dimension caps.
    private static int WebGlMaxLevel(int cap)
    {
        var level = 0;
        var bound = 1;
        while (bound <= cap / 2) { bound *= 2; level++; }
        return level;
    }

    private int WebGlMaxTextureSize(WebGlState s, int pname)
    {
        if (gl is null) return 0;
        var value = gl.GetParameter(s.BridgeContextId, pname);
        return value is null ? 0 : unchecked((int)value.Int);
    }

    // WebGL2 sized 2D texture define. Mirrors the 3D path with a
    // single slice: the same base-format, type, bound-texture and
    // unpack checks, plus the cube square rule.
    private IntPtr WebGlTexImage2DSized(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 9 || args.Length > 10)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D requires 9 or 10 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x0DE1 or 0x8513 or (>= 0x8515 and <= 0x851A))) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var internalformat = WebGlInt(ctx, args, 2);
        var baseFormat = WebGlSizedBase(internalformat);
        if (baseFormat == 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 3);
        var height = WebGlInt(ctx, args, 4);
        if (width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (target != 0x0DE1 && width != height) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var maxTex = WebGlMaxTextureSize(s, 0x0D33);
        if (maxTex > 0 && (width > maxTex || height > maxTex)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (maxTex > 0 && level > WebGlMaxLevel(maxTex)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 5) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var format = WebGlInt(ctx, args, 6);
        if (format != baseFormat) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var type = WebGlInt(ctx, args, 7);
        if (!WebGlSizedTypeOk(internalformat, type)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var src = args[8];
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            if (args.Length > 9)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D: a null source takes no offset.");
                return JSValueMakeUndefined(ctx);
            }
            gl.TexImage2D(s.BridgeContextId, target, level, internalformat, width, height, 0, format, type, null);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, baseFormat, internalformat);
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNumber(ctx, src))
        {
            if (args.Length > 9)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D: an unpack offset takes no source offset.");
                return JSValueMakeUndefined(ctx);
            }
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            WebGlApplyUnpack(s);
            gl.TexImage2DOffset(s.BridgeContextId, target, level, internalformat, width, height, 0, format, type, (long)unpack);
            WebGlRestoreUnpack(s);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, baseFormat, internalformat);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 9)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 9), -1, out var sliceError);
            if (sliceError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        var pixelBytes = WebGlUploadPixelBytes(format, type);
        if (pixelBytes <= 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlUnpackNeed(s, width, height, 1, pixelBytes) > bytes.Length) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        WebGlApplyUnpack(s);
        gl.TexImage2D(s.BridgeContextId, target, level, internalformat, width, height, 0, format, type, bytes);
        WebGlRestoreUnpack(s);
        if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, baseFormat, internalformat);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlTexImage3D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 10 || args.Length > 11)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage3D requires 10 or 11 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x806F or 0x8C1A)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var internalformat = WebGlInt(ctx, args, 2);
        var baseFormat = WebGlSizedBase(internalformat);
        if (baseFormat == 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 3);
        var height = WebGlInt(ctx, args, 4);
        var depth = WebGlInt(ctx, args, 5);
        if (width < 0 || height < 0 || depth < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var maxTex = WebGlMaxTextureSize(s, 0x0D33);
        var max3d = WebGlMaxTextureSize(s, 0x8073);
        var maxLayers = WebGlMaxTextureSize(s, 0x88FF);
        var limitW = target == 0x806F ? max3d : maxTex;
        var limitD = target == 0x806F ? max3d : maxLayers;
        if ((maxTex > 0 && width > limitW) || (maxTex > 0 && height > limitW) || (maxLayers > 0 && depth > limitD)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (maxTex > 0 && level > WebGlMaxLevel(limitW)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 6) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var format = WebGlInt(ctx, args, 7);
        if (format != baseFormat) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var type = WebGlInt(ctx, args, 8);
        if (!WebGlSizedTypeOk(internalformat, type)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var src = args[9];
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            if (args.Length > 10)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage3D: a null source takes no offset.");
                return JSValueMakeUndefined(ctx);
            }
            gl.TexImage3D(s.BridgeContextId, target, level, internalformat, width, height, depth, 0, format, type, null);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture3D(s, target, level, width, height, depth, internalformat);
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNumber(ctx, src))
        {
            if (args.Length > 10)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage3D: an unpack offset takes no source offset.");
                return JSValueMakeUndefined(ctx);
            }
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            WebGlApplyUnpack(s);
            gl.TexImage3DOffset(s.BridgeContextId, target, level, internalformat, width, height, depth, 0, format, type, (long)unpack);
            WebGlRestoreUnpack(s);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture3D(s, target, level, width, height, depth, internalformat);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 10)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 10), -1, out var typeError);
            if (typeError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage3D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage3D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        var pixelBytes = WebGlUploadPixelBytes(format, type);
        if (pixelBytes <= 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlUnpackNeed(s, width, height, depth, pixelBytes) > bytes.Length) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        WebGlApplyUnpack(s);
        gl.TexImage3D(s.BridgeContextId, target, level, internalformat, width, height, depth, 0, format, type, bytes);
        WebGlRestoreUnpack(s);
        if (WebGlDrainDriver(s) == 0) WebGlNoteTexture3D(s, target, level, width, height, depth, internalformat);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlTexSubImage3D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 11 || args.Length > 12)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage3D requires 11 or 12 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x806F or 0x8C1A)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var xoffset = WebGlInt(ctx, args, 2);
        var yoffset = WebGlInt(ctx, args, 3);
        var zoffset = WebGlInt(ctx, args, 4);
        var width = WebGlInt(ctx, args, 5);
        var height = WebGlInt(ctx, args, 6);
        var depth = WebGlInt(ctx, args, 7);
        if (xoffset < 0 || yoffset < 0 || zoffset < 0 || width < 0 || height < 0 || depth < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, target));
        if (tex is null || !WebGlLevelSize3D(tex, level, out var levelWidth, out var levelHeight, out var levelDepth)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var format = WebGlInt(ctx, args, 8);
        if (format != tex.TexFormat) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var type = WebGlInt(ctx, args, 9);
        if (tex.TexInternal != 0 && !WebGlSizedTypeOk(tex.TexInternal, type)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (xoffset + width > levelWidth || yoffset + height > levelHeight || zoffset + depth > levelDepth) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var src = args[10];
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage3D: data is required.");
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNumber(ctx, src))
        {
            if (args.Length > 11)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage3D: an unpack offset takes no source offset.");
                return JSValueMakeUndefined(ctx);
            }
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            WebGlApplyUnpack(s);
            gl.TexSubImage3DOffset(s.BridgeContextId, target, level, xoffset, yoffset, zoffset, width, height, depth, format, type, (long)unpack);
            WebGlRestoreUnpack(s);
            WebGlDrainDriver(s);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 11)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 11), -1, out var typeError);
            if (typeError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage3D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage3D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        var pixelBytes = WebGlUploadPixelBytes(format, type);
        if (pixelBytes <= 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlUnpackNeed(s, width, height, depth, pixelBytes) > bytes.Length) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        WebGlApplyUnpack(s);
        gl.TexSubImage3D(s.BridgeContextId, target, level, xoffset, yoffset, zoffset, width, height, depth, format, type, bytes);
        WebGlRestoreUnpack(s);
        WebGlDrainDriver(s);
        return JSValueMakeUndefined(ctx);
    }

    // Block bytes for the ETC2/EAC family, all 4x4 blocks. The S3TC
    // family joins this table in W2; the per-format gate below names
    // each family's extension.
    private static int WebGlCompressedBlockBytes(int internalformat) => internalformat switch
    {
        0x9270 or 0x9271 or 0x9274 or 0x9275 or 0x9276 or 0x9277 => 8,
        0x9272 or 0x9273 or 0x9278 or 0x9279 => 16,
        0x83F0 or 0x83F1 or 0x8C4C or 0x8C4D => 8,
        0x83F2 or 0x83F3 or 0x8C4E or 0x8C4F => 16,
        _ => 0,
    };

    private static string? WebGlCompressedExtension(int internalformat) => internalformat switch
    {
        0x9270 or 0x9271 or 0x9272 or 0x9273 or 0x9274 or 0x9275 or 0x9276 or 0x9277 or 0x9278 or 0x9279 => "WEBGL_compressed_texture_etc",
        0x83F0 or 0x83F1 or 0x83F2 or 0x83F3 or 0x8C4C or 0x8C4D or 0x8C4E or 0x8C4F => "WEBGL_compressed_texture_s3tc",
        _ => null,
    };

    private static long WebGlCompressedNeed(int internalformat, int width, int height, int depth)
    {
        var block = WebGlCompressedBlockBytes(internalformat);
        if (block == 0 || width < 0 || height < 0 || depth < 0) return -1;
        return ((width + 3) / 4L) * ((height + 3) / 4L) * ((depth + 3) / 4L) * block;
    }

    private IntPtr WebGlCompressedTexImage3D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 9 || args.Length > 10)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage3D requires 9 or 10 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x806F or 0x8C1A)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var internalformat = WebGlInt(ctx, args, 2);
        if (WebGlCompressedBlockBytes(internalformat) == 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var required = WebGlCompressedExtension(internalformat);
        if (required is null || !s.Extensions.ContainsKey(required)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 3);
        var height = WebGlInt(ctx, args, 4);
        var depth = WebGlInt(ctx, args, 5);
        if (width < 0 || height < 0 || depth < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 6) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var imageSize = WebGlInt(ctx, args, 7);
        if (imageSize != WebGlCompressedNeed(internalformat, width, height, depth)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var src = args[8];
        if (args.Length > 9 && JSValueIsNull(ctx, src))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage3D: a null source takes no offset.");
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            gl.CompressedTexImage3D(s.BridgeContextId, target, level, internalformat, width, height, depth, 0, imageSize, null);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture3D(s, target, level, width, height, depth, internalformat);
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNumber(ctx, src))
        {
            if (args.Length > 9)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage3D: an unpack offset takes no source offset.");
                return JSValueMakeUndefined(ctx);
            }
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            gl.CompressedTexImage3DOffset(s.BridgeContextId, target, level, internalformat, width, height, depth, 0, imageSize, (long)unpack);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture3D(s, target, level, width, height, depth, internalformat);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 9)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 9), -1, out var typeError);
            if (typeError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage3D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage3D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        if (bytes.Length < imageSize) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.CompressedTexImage3D(s.BridgeContextId, target, level, internalformat, width, height, depth, 0, imageSize, bytes);
        if (WebGlDrainDriver(s) == 0) WebGlNoteTexture3D(s, target, level, width, height, depth, internalformat);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCompressedTexSubImage3D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 10 || args.Length > 11)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage3D requires 10 or 11 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x806F or 0x8C1A)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var xoffset = WebGlInt(ctx, args, 2);
        var yoffset = WebGlInt(ctx, args, 3);
        var zoffset = WebGlInt(ctx, args, 4);
        var width = WebGlInt(ctx, args, 5);
        var height = WebGlInt(ctx, args, 6);
        var depth = WebGlInt(ctx, args, 7);
        if (xoffset < 0 || yoffset < 0 || zoffset < 0 || width < 0 || height < 0 || depth < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, target));
        if (tex is null || !WebGlLevelSize3D(tex, level, out var levelWidth, out var levelHeight, out var levelDepth)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (xoffset + width > levelWidth || yoffset + height > levelHeight || zoffset + depth > levelDepth) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var block = WebGlCompressedBlockBytes(tex.TexInternal);
        var required = WebGlCompressedExtension(tex.TexInternal);
        if (block == 0 || required is null || !s.Extensions.ContainsKey(required)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var imageSize = WebGlInt(ctx, args, 8);
        if (imageSize != WebGlCompressedNeed(tex.TexInternal, width, height, depth)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var src = args[9];
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage3D: data is required.");
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNumber(ctx, src))
        {
            if (args.Length > 10)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage3D: an unpack offset takes no source offset.");
                return JSValueMakeUndefined(ctx);
            }
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            gl.CompressedTexSubImage3DOffset(s.BridgeContextId, target, level, xoffset, yoffset, zoffset, width, height, depth, imageSize, (long)unpack);
            WebGlDrainDriver(s);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 10)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 10), -1, out var typeError);
            if (typeError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage3D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage3D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        if (bytes.Length < imageSize) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.CompressedTexSubImage3D(s.BridgeContextId, target, level, xoffset, yoffset, zoffset, width, height, depth, imageSize, bytes);
        WebGlDrainDriver(s);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCopyTexSubImage3D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 9)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "copyTexSubImage3D requires 9 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x806F or 0x8C1A)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var xoffset = WebGlInt(ctx, args, 2);
        var yoffset = WebGlInt(ctx, args, 3);
        var zoffset = WebGlInt(ctx, args, 4);
        var width = WebGlInt(ctx, args, 7);
        var height = WebGlInt(ctx, args, 8);
        if (xoffset < 0 || yoffset < 0 || zoffset < 0 || width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, target));
        if (tex is null || !WebGlLevelSize3D(tex, level, out var levelWidth, out var levelHeight, out var levelDepth)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (xoffset + width > levelWidth || yoffset + height > levelHeight || zoffset + 1 > levelDepth) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (gl.CheckFramebufferStatus(s.BridgeContextId, 0x8D40) != 0x8CD5) { WebGlError(s, WebGlInvalidFramebufferOperation); return JSValueMakeUndefined(ctx); }
        gl.CopyTexSubImage3D(s.BridgeContextId, target, level, xoffset, yoffset, zoffset, WebGlInt(ctx, args, 5), WebGlInt(ctx, args, 6), width, height);
        WebGlDrainDriver(s);
        return JSValueMakeUndefined(ctx);
    }

    private static void WebGlCanvasSize(BrowserDocument.Node node, out int width, out int height)
    {
        width = 300;
        height = 150;
        if (node.GetAttribute("width") is { } w && int.TryParse(w, out var wv) && wv >= 0) width = wv;
        if (node.GetAttribute("height") is { } h && int.TryParse(h, out var hv) && hv >= 0) height = hv;
    }


    // B1 acquisition. Returns the cached context object when the canvas
    // already holds one; otherwise parses the attributes, asks the GL
    // bridge for a backing surface, and on any failure takes the spec
    // path: a webglcontextcreationerror event at the canvas plus null.
    // With no backend wired yet every call lands on the failure path.
    private IntPtr GetOrCreateWebGlContext(IntPtr ctx, BrowserDocument.Node node, IntPtr options, ref IntPtr exception, int minMajorVersion = 2)
    {
        if (webGlStates.TryGetValue(node.Id, out var existing))
        {
            // A canvas holds one context version: asking for the
            // other one returns null, like a mode conflict.
            if (existing.IsWebGL2 != (minMajorVersion >= 3)) return JSValueMakeNull(ctx);
            return existing.ContextObject != IntPtr.Zero ? existing.ContextObject : existing.ContextObject = BuildWebGlContext(existing);
        }
        if (!TryParseWebGlAttributes(ctx, options, out var attributes, out var error))
        {
            exception = MakeNamedError("TypeError", error);
            return JSValueMakeNull(ctx);
        }
        // A canvas that already holds a 2d context cannot provide WebGL.
        // Mode conflict returns null with no event; the creationerror
        // event belongs to failed creation, not to a held other mode.
        if (canvasStates.ContainsKey(node.Id)) return JSValueMakeNull(ctx);
        var state = new WebGlState { Node = node, Attributes = attributes, IsWebGL2 = minMajorVersion >= 3 };
        WebGlCanvasSize(node, out var width, out var height);
        if (gl is null || !gl.IsAvailable || !gl.TryCreateContext(node.Id, width, height, attributes, minMajorVersion))
        {
            DispatchEvent(node, "webglcontextcreationerror");
            return JSValueMakeNull(ctx);
        }
        state.BridgeContextId = node.Id;
        var maxAttribs = gl.GetParameter(node.Id, 0x8869);
        if (maxAttribs is null || maxAttribs.Int <= 0)
        {
            gl.DestroyContext(node.Id);
            DispatchEvent(node, "webglcontextcreationerror");
            return JSValueMakeNull(ctx);
        }
        state.MaxVertexAttribs = unchecked((int)maxAttribs.Int);
        state.StoreWidth = width;
        state.StoreHeight = height;
        webGlStates[node.Id] = state;
        return state.ContextObject = BuildWebGlContext(state);
    }

    // WebIDL conversions: only undefined means absent (the spec
    // default); null converts through ToBoolean/ToString, so
    // { alpha: null } is false and { powerPreference: null } is a
    // TypeError, exactly as the dictionary conversion requires.
    private static bool TryParseWebGlAttributes(IntPtr ctx, IntPtr options, out WebGlContextAttributes attributes, out string error)
    {
        attributes = WebGlContextAttributes.Defaults();
        error = "";
        if (options == IntPtr.Zero || !JSValueIsObject(ctx, options)) return true;
        bool Flag(string name, bool fallback)
        {
            var value = GetNamedProp(ctx, options, name);
            if (value == IntPtr.Zero || JSValueIsUndefined(ctx, value)) return fallback;
            return JSValueToBoolean(ctx, value);
        }
        attributes = new WebGlContextAttributes
        {
            Alpha = Flag("alpha", true),
            Depth = Flag("depth", true),
            Stencil = Flag("stencil", false),
            Antialias = Flag("antialias", true),
            PremultipliedAlpha = Flag("premultipliedAlpha", true),
            PreserveDrawingBuffer = Flag("preserveDrawingBuffer", false),
            FailIfMajorPerformanceCaveat = Flag("failIfMajorPerformanceCaveat", false),
            Desynchronized = Flag("desynchronized", false),
        };
        var power = GetNamedProp(ctx, options, "powerPreference");
        if (power != IntPtr.Zero && !JSValueIsUndefined(ctx, power))
        {
            var text = ToManagedString(ctx, power);
            if (!string.Equals(text, "default", StringComparison.Ordinal)
                && !string.Equals(text, "low-power", StringComparison.Ordinal)
                && !string.Equals(text, "high-performance", StringComparison.Ordinal))
            {
                error = "powerPreference must be \"default\", \"low-power\" or \"high-performance\".";
                return false;
            }
            attributes.PowerPreference = text ?? "default";
        }
        return true;
    }

    private static WebGlObjectState? WebGlObjectStateOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as WebGlObjectState;
    }

    private static bool WebGlObjectHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        return FromName(name) == "label" && WebGlObjectStateOf(obj) is not null;
    }

    private static IntPtr WebGlObjectGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FromName(name) == "label" && WebGlObjectStateOf(obj) is { } state) return MakeString(ctx, state.Label);
        return IntPtr.Zero;
    }

    private static bool WebGlObjectSetProperty(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FromName(name) == "label" && WebGlObjectStateOf(obj) is { } state)
        {
            state.Label = ToManagedString(ctx, value) ?? "";
            return true;
        }
        return false;
    }

    private IntPtr CreateWebGlObjectClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            attributes = 1,
            className = AllocUtf8("WebGLObject"),
            hasProperty = Marshal.GetFunctionPointerForDelegate(hasWebGlObjectProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(getWebGlObjectProperty),
            setProperty = Marshal.GetFunctionPointerForDelegate(setWebGlObjectProperty),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr WrapWebGlObject(WebGlState owner, GlObjectKind kind, int handle)
    {
        var state = new WebGlObjectState { Owner = owner, Kind = kind, Handle = handle };
        var hold = GCHandle.Alloc(state);
        var obj = JSObjectMake(context, webglObjectClass, GCHandle.ToIntPtr(hold));
        state.Wrapper = obj;
        owner.Objects.Add(state);
        owner.Wrappers.Add(obj);
        JSValueProtect(context, obj);
        return obj;
    }

    private IntPtr WrapWebGlShader(WebGlState owner, int handle, int shaderType)
    {
        var state = new WebGlObjectState { Owner = owner, IsShader = true, Handle = handle, ShaderType = shaderType };
        var hold = GCHandle.Alloc(state);
        var obj = JSObjectMake(context, webglObjectClass, GCHandle.ToIntPtr(hold));
        state.Wrapper = obj;
        owner.Objects.Add(state);
        owner.Wrappers.Add(obj);
        JSValueProtect(context, obj);
        return obj;
    }

    // B4 constant groups used by the B3a surface, installed on every
    // context object. Later groups extend this table with their rows.
    private static readonly (string Name, int Value)[] WebGlConstants =
    [
        ("NO_ERROR", 0), ("INVALID_ENUM", 0x0500), ("INVALID_VALUE", 0x0501),
        ("INVALID_OPERATION", 0x0502), ("OUT_OF_MEMORY", 0x0505),
        ("CULL_FACE", 0x0B44), ("BLEND", 0x0BE2), ("DITHER", 0x0BD0),
        ("STENCIL_TEST", 0x0B90), ("DEPTH_TEST", 0x0B71), ("SCISSOR_TEST", 0x0C11),
        ("POLYGON_OFFSET_FILL", 0x8037), ("SAMPLE_ALPHA_TO_COVERAGE", 0x809E),
        ("SAMPLE_COVERAGE", 0x80A0),
        ("VENDOR", 0x1F00), ("RENDERER", 0x1F01), ("VERSION", 0x1F02),
        ("SHADING_LANGUAGE_VERSION", 0x8B8C),
        ("UNPACK_FLIP_Y_WEBGL", 0x9240), ("UNPACK_PREMULTIPLY_ALPHA_WEBGL", 0x9241),
        ("CONTEXT_LOST_WEBGL", 0x9242), ("UNPACK_COLORSPACE_CONVERSION_WEBGL", 0x9243),
        ("BROWSER_DEFAULT_WEBGL", 0x9244),
        ("ZERO", 0), ("ONE", 1),
        ("SRC_COLOR", 0x0300), ("ONE_MINUS_SRC_COLOR", 0x0301),
        ("SRC_ALPHA", 0x0302), ("ONE_MINUS_SRC_ALPHA", 0x0303),
        ("DST_ALPHA", 0x0304), ("ONE_MINUS_DST_ALPHA", 0x0305),
        ("DST_COLOR", 0x0306), ("ONE_MINUS_DST_COLOR", 0x0307),
        ("SRC_ALPHA_SATURATE", 0x0308),
        ("CONSTANT_COLOR", 0x8001), ("ONE_MINUS_CONSTANT_COLOR", 0x8002),
        ("CONSTANT_ALPHA", 0x8003), ("ONE_MINUS_CONSTANT_ALPHA", 0x8004),
        ("FUNC_ADD", 0x8006), ("FUNC_SUBTRACT", 0x800A), ("FUNC_REVERSE_SUBTRACT", 0x800B),
        ("BLEND_EQUATION", 0x8009), ("BLEND_EQUATION_RGB", 0x8009),
        ("BLEND_EQUATION_ALPHA", 0x883D),
        ("BLEND_DST_RGB", 0x80C8), ("BLEND_SRC_RGB", 0x80C9),
        ("BLEND_DST_ALPHA", 0x80CA), ("BLEND_SRC_ALPHA", 0x80CB),
        ("BLEND_COLOR", 0x8007),
        ("DEPTH_BUFFER_BIT", 0x0100), ("STENCIL_BUFFER_BIT", 0x0400), ("COLOR_BUFFER_BIT", 0x4000),
        ("NEVER", 0x0200), ("LESS", 0x0201), ("EQUAL", 0x0202), ("LEQUAL", 0x0203),
        ("GREATER", 0x0204), ("NOTEQUAL", 0x0205), ("GEQUAL", 0x0206), ("ALWAYS", 0x0207),
        ("KEEP", 0x1E00), ("REPLACE", 0x1E01), ("INCR", 0x1E02), ("DECR", 0x1E03),
        ("INVERT", 0x150A), ("INCR_WRAP", 0x8507), ("DECR_WRAP", 0x8508),
        ("FRONT", 0x0404), ("BACK", 0x0405), ("FRONT_AND_BACK", 0x0408),
        ("CW", 0x0900), ("CCW", 0x0901),
        ("DONT_CARE", 0x1100), ("FASTEST", 0x1101), ("NICEST", 0x1102),
        ("GENERATE_MIPMAP_HINT", 0x8192),
        ("FRAGMENT_SHADER", 0x8B30), ("VERTEX_SHADER", 0x8B31),
        ("ACTIVE_TEXTURE", 0x84E0), ("ALIASED_LINE_WIDTH_RANGE", 0x846E),
        ("ALIASED_POINT_SIZE_RANGE", 0x846D), ("ALPHA_BITS", 0x0D55),
        ("ARRAY_BUFFER_BINDING", 0x8894), ("BLUE_BITS", 0x0D54),
        ("COLOR_CLEAR_VALUE", 0x0C22), ("COLOR_WRITEMASK", 0x0C23),
        ("COMPRESSED_TEXTURE_FORMATS", 0x86A3), ("CURRENT_PROGRAM", 0x8B8D),
        ("DEPTH_BITS", 0x0D56), ("DEPTH_CLEAR_VALUE", 0x0B73),
        ("DEPTH_FUNC", 0x0B64), ("DEPTH_RANGE", 0x0B70),
        ("DEPTH_WRITEMASK", 0x0B72),
        ("ELEMENT_ARRAY_BUFFER_BINDING", 0x8895),
        ("FRAMEBUFFER_BINDING", 0x8CA6), ("FRONT_FACE", 0x0B46),
        ("GREEN_BITS", 0x0D53), ("LINE_WIDTH", 0x0B21),
        ("MAX_COMBINED_TEXTURE_IMAGE_UNITS", 0x8B4D),
        ("MAX_CUBE_MAP_TEXTURE_SIZE", 0x851C),
        ("MAX_FRAGMENT_UNIFORM_VECTORS", 0x8DFD),
        ("MAX_RENDERBUFFER_SIZE", 0x84E8),
        ("MAX_TEXTURE_IMAGE_UNITS", 0x8872), ("MAX_TEXTURE_SIZE", 0x0D33),
        ("MAX_VARYING_VECTORS", 0x8DFC), ("MAX_VERTEX_ATTRIBS", 0x8869),
        ("MAX_VERTEX_TEXTURE_IMAGE_UNITS", 0x8B4C),
        ("MAX_VERTEX_UNIFORM_VECTORS", 0x8DFB),
        ("MAX_VIEWPORT_DIMS", 0x0D3A),
        ("NUM_COMPRESSED_TEXTURE_FORMATS", 0x86A2),
        ("PACK_ALIGNMENT", 0x0D05), ("POLYGON_OFFSET_FACTOR", 0x8038),
        ("POLYGON_OFFSET_UNITS", 0x2A00), ("RED_BITS", 0x0D52),
        ("RENDERBUFFER_BINDING", 0x8CA7), ("SAMPLE_BUFFERS", 0x80A8),
        ("SAMPLE_COVERAGE_INVERT", 0x80AB), ("SAMPLE_COVERAGE_VALUE", 0x80AA),
        ("SAMPLES", 0x80A9), ("SCISSOR_BOX", 0x0C10),
        ("STENCIL_BACK_FAIL", 0x8801), ("STENCIL_BACK_FUNC", 0x8800),
        ("STENCIL_BACK_PASS_DEPTH_FAIL", 0x8802),
        ("STENCIL_BACK_PASS_DEPTH_PASS", 0x8803), ("STENCIL_BACK_REF", 0x8CA3),
        ("STENCIL_BACK_VALUE_MASK", 0x8CA4), ("STENCIL_BACK_WRITEMASK", 0x8CA5),
        ("STENCIL_BITS", 0x0D57), ("STENCIL_CLEAR_VALUE", 0x0B91),
        ("STENCIL_FAIL", 0x0B94), ("STENCIL_FUNC", 0x0B92),
        ("STENCIL_PASS_DEPTH_FAIL", 0x0B95), ("STENCIL_PASS_DEPTH_PASS", 0x0B96),
        ("STENCIL_REF", 0x0B97), ("STENCIL_VALUE_MASK", 0x0B93),
        ("STENCIL_WRITEMASK", 0x0B98), ("SUBPIXEL_BITS", 0x0D50),
        ("TEXTURE_BINDING_2D", 0x8069), ("TEXTURE_BINDING_CUBE_MAP", 0x8514),
        ("UNPACK_ALIGNMENT", 0x0CF5), ("VIEWPORT", 0x0BA2),
        ("ARRAY_BUFFER", 0x8892), ("ELEMENT_ARRAY_BUFFER", 0x8893),
        ("STREAM_DRAW", 0x88E0), ("STATIC_DRAW", 0x88E4), ("DYNAMIC_DRAW", 0x88E8),
        ("BUFFER_SIZE", 0x8764), ("BUFFER_USAGE", 0x8765),
        ("BYTE", 0x1400), ("UNSIGNED_BYTE", 0x1401), ("SHORT", 0x1402),
        ("UNSIGNED_SHORT", 0x1403), ("INT", 0x1404), ("UNSIGNED_INT", 0x1405),
        ("FLOAT", 0x1406),
        ("CURRENT_VERTEX_ATTRIB", 0x8626),
        ("VERTEX_ATTRIB_ARRAY_BUFFER_BINDING", 0x889F),
        ("VERTEX_ATTRIB_ARRAY_ENABLED", 0x8622),
        ("VERTEX_ATTRIB_ARRAY_SIZE", 0x8623),
        ("VERTEX_ATTRIB_ARRAY_STRIDE", 0x8624),
        ("VERTEX_ATTRIB_ARRAY_TYPE", 0x8625),
        ("VERTEX_ATTRIB_ARRAY_NORMALIZED", 0x886A),
        ("VERTEX_ATTRIB_ARRAY_POINTER", 0x8645),
        ("FRAMEBUFFER", 0x8D40), ("RENDERBUFFER", 0x8D41),
        ("RGBA4", 0x8056), ("RGB5_A1", 0x8057), ("RGB565", 0x8D62),
        ("DEPTH_COMPONENT16", 0x81A5), ("STENCIL_INDEX8", 0x8D48),
        ("COLOR_ATTACHMENT0", 0x8CE0), ("DEPTH_ATTACHMENT", 0x8D00),
        ("STENCIL_ATTACHMENT", 0x8D20), ("DEPTH_STENCIL_ATTACHMENT", 0x821A),
        ("NONE", 0), ("TEXTURE", 0x1702),
        ("TEXTURE_2D", 0x0DE1), ("TEXTURE_CUBE_MAP", 0x8513),
        ("TEXTURE_CUBE_MAP_POSITIVE_X", 0x8515), ("TEXTURE_CUBE_MAP_NEGATIVE_X", 0x8516),
        ("TEXTURE_CUBE_MAP_POSITIVE_Y", 0x8517), ("TEXTURE_CUBE_MAP_NEGATIVE_Y", 0x8518),
        ("TEXTURE_CUBE_MAP_POSITIVE_Z", 0x8519), ("TEXTURE_CUBE_MAP_NEGATIVE_Z", 0x851A),
        ("FRAMEBUFFER_COMPLETE", 0x8CD5),
        ("FRAMEBUFFER_INCOMPLETE_ATTACHMENT", 0x8CD6),
        ("FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT", 0x8CD7),
        ("FRAMEBUFFER_INCOMPLETE_DIMENSIONS", 0x8CD9),
        ("FRAMEBUFFER_UNSUPPORTED", 0x8CDD),
        ("FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE", 0x8CD0),
        ("FRAMEBUFFER_ATTACHMENT_OBJECT_NAME", 0x8CD1),
        ("FRAMEBUFFER_ATTACHMENT_TEXTURE_LEVEL", 0x8CD2),
        ("FRAMEBUFFER_ATTACHMENT_TEXTURE_CUBE_MAP_FACE", 0x8CD3),
        ("RENDERBUFFER_WIDTH", 0x8D42), ("RENDERBUFFER_HEIGHT", 0x8D43),
        ("RENDERBUFFER_INTERNAL_FORMAT", 0x8D44),
        ("RENDERBUFFER_RED_SIZE", 0x8D50), ("RENDERBUFFER_GREEN_SIZE", 0x8D51),
        ("RENDERBUFFER_BLUE_SIZE", 0x8D52), ("RENDERBUFFER_ALPHA_SIZE", 0x8D53),
        ("RENDERBUFFER_DEPTH_SIZE", 0x8D54), ("RENDERBUFFER_STENCIL_SIZE", 0x8D55),
        ("INVALID_FRAMEBUFFER_OPERATION", 0x0506),
        ("TEXTURE0", 0x84C0), ("TEXTURE1", 0x84C1), ("TEXTURE2", 0x84C2), ("TEXTURE3", 0x84C3),
        ("TEXTURE4", 0x84C4), ("TEXTURE5", 0x84C5), ("TEXTURE6", 0x84C6), ("TEXTURE7", 0x84C7),
        ("TEXTURE8", 0x84C8), ("TEXTURE9", 0x84C9), ("TEXTURE10", 0x84CA), ("TEXTURE11", 0x84CB),
        ("TEXTURE12", 0x84CC), ("TEXTURE13", 0x84CD), ("TEXTURE14", 0x84CE), ("TEXTURE15", 0x84CF),
        ("TEXTURE16", 0x84D0), ("TEXTURE17", 0x84D1), ("TEXTURE18", 0x84D2), ("TEXTURE19", 0x84D3),
        ("TEXTURE20", 0x84D4), ("TEXTURE21", 0x84D5), ("TEXTURE22", 0x84D6), ("TEXTURE23", 0x84D7),
        ("TEXTURE24", 0x84D8), ("TEXTURE25", 0x84D9), ("TEXTURE26", 0x84DA), ("TEXTURE27", 0x84DB),
        ("TEXTURE28", 0x84DC), ("TEXTURE29", 0x84DD), ("TEXTURE30", 0x84DE), ("TEXTURE31", 0x84DF),
        ("ACTIVE_TEXTURE", 0x84E0),
        ("TEXTURE_MIN_FILTER", 0x2801), ("TEXTURE_MAG_FILTER", 0x2800),
        ("TEXTURE_WRAP_S", 0x2802), ("TEXTURE_WRAP_T", 0x2803),
        ("NEAREST", 0x2600), ("LINEAR", 0x2601),
        ("NEAREST_MIPMAP_NEAREST", 0x2700), ("LINEAR_MIPMAP_NEAREST", 0x2701),
        ("NEAREST_MIPMAP_LINEAR", 0x2702), ("LINEAR_MIPMAP_LINEAR", 0x2703),
        ("REPEAT", 0x2901), ("CLAMP_TO_EDGE", 0x812F), ("MIRRORED_REPEAT", 0x8370),
        ("ALPHA", 0x1906), ("LUMINANCE", 0x1909), ("LUMINANCE_ALPHA", 0x190A),
        ("RGB", 0x1907), ("RGBA", 0x1908),
        ("DEPTH_COMPONENT", 0x1902), ("DEPTH_STENCIL", 0x84F9),
        ("UNSIGNED_SHORT_5_6_5", 0x8363), ("UNSIGNED_SHORT_4_4_4_4", 0x8033),
        ("UNSIGNED_SHORT_5_5_5_1", 0x8034), ("HALF_FLOAT_OES", 0x8D61),
        ("POINTS", 0x0000), ("LINES", 0x0001), ("LINE_LOOP", 0x0002),
        ("LINE_STRIP", 0x0003), ("TRIANGLES", 0x0004), ("TRIANGLE_STRIP", 0x0005),
        ("TRIANGLE_FAN", 0x0006),
        ("OUT_OF_MEMORY", 0x0505), ("CONTEXT_LOST_WEBGL", 0x9242),
        ("PACK_ALIGNMENT", 0x0D05), ("UNPACK_ALIGNMENT", 0x0CF5),
        ("UNPACK_FLIP_Y_WEBGL", 0x9240), ("UNPACK_PREMULTIPLY_ALPHA_WEBGL", 0x9241),
        ("UNPACK_COLORSPACE_CONVERSION_WEBGL", 0x9243),
        ("COMPILE_STATUS", 0x8B81), ("DELETE_STATUS", 0x8B80),
        ("LINK_STATUS", 0x8B82), ("VALIDATE_STATUS", 0x8B83),
        ("ATTACHED_SHADERS", 0x8B85), ("ACTIVE_ATTRIBUTES", 0x8B89),
        ("ACTIVE_UNIFORMS", 0x8B86), ("SHADER_TYPE", 0x8B4F),
        ("FLOAT_VEC2", 0x8B50), ("FLOAT_VEC3", 0x8B51), ("FLOAT_VEC4", 0x8B52),
        ("INT_VEC2", 0x8B53), ("INT_VEC3", 0x8B54), ("INT_VEC4", 0x8B55),
        ("BOOL", 0x8B56), ("BOOL_VEC2", 0x8B57), ("BOOL_VEC3", 0x8B58),
        ("BOOL_VEC4", 0x8B59),
        ("FLOAT_MAT2", 0x8B5A), ("FLOAT_MAT3", 0x8B5B), ("FLOAT_MAT4", 0x8B5C),
        ("SAMPLER_2D", 0x8D90), ("SAMPLER_CUBE", 0x8D93),
        ("LOW_FLOAT", 0x8DF0), ("MEDIUM_FLOAT", 0x8DF1), ("HIGH_FLOAT", 0x8DF2),
        ("LOW_INT", 0x8DF3), ("MEDIUM_INT", 0x8DF4), ("HIGH_INT", 0x8DF5),
    ];

    private static void InstallWebGlConstants(IntPtr obj, IntPtr ctx)
    {
        foreach (var (name, value) in WebGlConstants) SetProp(ctx, obj, name, JSValueMakeNumber(ctx, value));
    }

    // C3 Phase 2 constants: the webgl2.idl comment-group heads, in
    // IDL order. Installed only on webgl2 contexts.
    private static readonly (string Name, long Value)[] WebGl2Constants =
    [
        ("READ_BUFFER", 0x0C02),
        ("UNPACK_ROW_LENGTH", 0x0CF2), ("UNPACK_SKIP_ROWS", 0x0CF3), ("UNPACK_SKIP_PIXELS", 0x0CF4),
        ("PACK_ROW_LENGTH", 0x0D02), ("PACK_SKIP_ROWS", 0x0D03), ("PACK_SKIP_PIXELS", 0x0D04),
        ("COLOR", 0x1800), ("DEPTH", 0x1801), ("STENCIL", 0x1802), ("RED", 0x1903),
        ("RGB8", 0x8051), ("SRGB8", 0x8C41), ("RGB565", 0x8D62),
        ("RGBA8", 0x8058), ("SRGB8_ALPHA8", 0x8C43), ("RGB5_A1", 0x8057),
        ("RGB10_A2", 0x8059), ("RGBA4", 0x8056),
        ("R8", 0x8229), ("R16F", 0x822D), ("R32F", 0x822E),
        ("R8I", 0x8231), ("R8UI", 0x8232), ("R16I", 0x8233), ("R16UI", 0x8234),
        ("R32I", 0x8235), ("R32UI", 0x8236),
        ("RG8", 0x822B), ("RG16F", 0x822F), ("RG32F", 0x8230),
        ("RG8I", 0x8237), ("RG8UI", 0x8238), ("RG16I", 0x8239), ("RG16UI", 0x823A),
        ("RG32I", 0x823B), ("RG32UI", 0x823C),
        ("RGB8I", 0x8D8F), ("RGB8UI", 0x8D7D), ("RGB16I", 0x8D89), ("RGB16UI", 0x8D77),
        ("RGB32I", 0x8D83), ("RGB32UI", 0x8D71),
        ("RGBA8I", 0x8D8E), ("RGBA8UI", 0x8D7C), ("RGBA16I", 0x8D88), ("RGBA16UI", 0x8D76),
        ("RGBA32I", 0x8D82), ("RGBA32UI", 0x8D70),
        ("COMPRESSED_R11_EAC", 0x9270), ("COMPRESSED_SIGNED_R11_EAC", 0x9271),
        ("COMPRESSED_RG11_EAC", 0x9272), ("COMPRESSED_SIGNED_RG11_EAC", 0x9273),
        ("COMPRESSED_RGB8_ETC2", 0x9274), ("COMPRESSED_SRGB8_ETC2", 0x9275),
        ("COMPRESSED_RGB8_PUNCHTHROUGH_ALPHA1_ETC2", 0x9276), ("COMPRESSED_SRGB8_PUNCHTHROUGH_ALPHA1_ETC2", 0x9277),
        ("COMPRESSED_RGBA8_ETC2_EAC", 0x9278), ("COMPRESSED_SRGB8_ALPHA8_ETC2_EAC", 0x9279),
        ("R8_SNORM", 0x8F94), ("RG8_SNORM", 0x8F95), ("RGB8_SNORM", 0x8F96), ("RGBA8_SNORM", 0x8F97),
        ("RGB10_A2UI", 0x906F), ("R11F_G11F_B10F", 0x8C3A), ("RGB9_E5", 0x8C3D),
        ("RGB16F", 0x881B), ("RGB32F", 0x8815), ("RGBA16F", 0x881A), ("RGBA32F", 0x8814),
        ("RED_INTEGER", 0x8D94), ("RG_INTEGER", 0x8228), ("RGB_INTEGER", 0x8D98), ("RGBA_INTEGER", 0x8D99),
        ("INT_2_10_10_10_REV", 0x8D9F),
        ("DEPTH_COMPONENT24", 0x81A6), ("DEPTH_COMPONENT32F", 0x8CAC),
        ("DEPTH24_STENCIL8", 0x88F0), ("DEPTH32F_STENCIL8", 0x8CAD),
        ("TEXTURE_3D", 0x806F), ("TEXTURE_2D_ARRAY", 0x8C1A),
        ("TEXTURE_BINDING_3D", 0x806A), ("TEXTURE_BINDING_2D_ARRAY", 0x8C1D),
        ("MAX_3D_TEXTURE_SIZE", 0x8073), ("MAX_ARRAY_TEXTURE_LAYERS", 0x88FF),
        ("TEXTURE_WRAP_R", 0x8072),
        ("SAMPLER_3D", 0x8B5F), ("SAMPLER_2D_SHADOW", 0x8B62),
        ("SAMPLER_2D_ARRAY", 0x8DC1), ("SAMPLER_2D_ARRAY_SHADOW", 0x8DC4), ("SAMPLER_CUBE_SHADOW", 0x8DC5),
        ("INT_SAMPLER_2D", 0x8DCA), ("INT_SAMPLER_3D", 0x8DCB), ("INT_SAMPLER_CUBE", 0x8DCC),
        ("INT_SAMPLER_2D_ARRAY", 0x8DCF),
        ("UNSIGNED_INT_SAMPLER_2D", 0x8DD2), ("UNSIGNED_INT_SAMPLER_3D", 0x8DD3),
        ("UNSIGNED_INT_SAMPLER_CUBE", 0x8DD4), ("UNSIGNED_INT_SAMPLER_2D_ARRAY", 0x8DD7),
        ("MAX_DRAW_BUFFERS", 0x8824), ("MAX_COLOR_ATTACHMENTS", 0x8CDF),
        ("DRAW_BUFFER0", 0x8825), ("DRAW_BUFFER1", 0x8826), ("DRAW_BUFFER2", 0x8827),
        ("DRAW_BUFFER3", 0x8828), ("DRAW_BUFFER4", 0x8829), ("DRAW_BUFFER5", 0x882A),
        ("DRAW_BUFFER6", 0x882B), ("DRAW_BUFFER7", 0x882C), ("DRAW_BUFFER8", 0x882D),
        ("DRAW_BUFFER9", 0x882E), ("DRAW_BUFFER10", 0x882F), ("DRAW_BUFFER11", 0x8830),
        ("DRAW_BUFFER12", 0x8831), ("DRAW_BUFFER13", 0x8832), ("DRAW_BUFFER14", 0x8833),
        ("DRAW_BUFFER15", 0x8834),
        ("COLOR_ATTACHMENT1", 0x8CE1), ("COLOR_ATTACHMENT2", 0x8CE2), ("COLOR_ATTACHMENT3", 0x8CE3),
        ("COLOR_ATTACHMENT4", 0x8CE4), ("COLOR_ATTACHMENT5", 0x8CE5), ("COLOR_ATTACHMENT6", 0x8CE6),
        ("COLOR_ATTACHMENT7", 0x8CE7), ("COLOR_ATTACHMENT8", 0x8CE8), ("COLOR_ATTACHMENT9", 0x8CE9),
        ("COLOR_ATTACHMENT10", 0x8CEA), ("COLOR_ATTACHMENT11", 0x8CEB), ("COLOR_ATTACHMENT12", 0x8CEC),
        ("COLOR_ATTACHMENT13", 0x8CED), ("COLOR_ATTACHMENT14", 0x8CEE), ("COLOR_ATTACHMENT15", 0x8CEF),
        ("DRAW_FRAMEBUFFER", 0x8CA9), ("READ_FRAMEBUFFER", 0x8CA8),
        ("DRAW_FRAMEBUFFER_BINDING", 0x8CA6), ("READ_FRAMEBUFFER_BINDING", 0x8CAA),
        ("RENDERBUFFER_SAMPLES", 0x8CAB), ("MAX_SAMPLES", 0x8D57),
        ("FRAMEBUFFER_INCOMPLETE_MULTISAMPLE", 0x8D56),
        ("FRAMEBUFFER_ATTACHMENT_TEXTURE_LAYER", 0x8CD4), ("FRAMEBUFFER_DEFAULT", 0x8218),
        ("CURRENT_QUERY", 0x8865), ("QUERY_RESULT", 0x8866), ("QUERY_RESULT_AVAILABLE", 0x8867),
        ("ANY_SAMPLES_PASSED", 0x8C2F), ("ANY_SAMPLES_PASSED_CONSERVATIVE", 0x8D6A),
        ("MAX_SERVER_WAIT_TIMEOUT", 0x9111),
        ("OBJECT_TYPE", 0x9112), ("SYNC_CONDITION", 0x9113), ("SYNC_STATUS", 0x9114), ("SYNC_FLAGS", 0x9115),
        ("SYNC_FENCE", 0x9116), ("SYNC_GPU_COMMANDS_COMPLETE", 0x9117),
        ("SIGNALED", 0x9119), ("UNSIGNALED", 0x9118),
        ("ALREADY_SIGNALED", 0x911A), ("TIMEOUT_EXPIRED", 0x911B),
        ("CONDITION_SATISFIED", 0x911C), ("WAIT_FAILED", 0x911D),
        ("SYNC_FLUSH_COMMANDS_BIT", 0x00000001),
        ("TRANSFORM_FEEDBACK", 0x8E22), ("TRANSFORM_FEEDBACK_PAUSED", 0x8E23),
        ("TRANSFORM_FEEDBACK_ACTIVE", 0x8E24), ("TRANSFORM_FEEDBACK_BINDING", 0x8E25),
        ("TRANSFORM_FEEDBACK_BUFFER", 0x8C8E), ("TRANSFORM_FEEDBACK_BUFFER_MODE", 0x8C7F),
        ("TRANSFORM_FEEDBACK_BUFFER_START", 0x8C84), ("TRANSFORM_FEEDBACK_BUFFER_SIZE", 0x8C85),
        ("TRANSFORM_FEEDBACK_BUFFER_BINDING", 0x8C8F),
        ("TRANSFORM_FEEDBACK_VARYINGS", 0x8C83), ("TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN", 0x8C88),
        ("MAX_TRANSFORM_FEEDBACK_INTERLEAVED_COMPONENTS", 0x8C8A),
        ("MAX_TRANSFORM_FEEDBACK_SEPARATE_ATTRIBS", 0x8C8B),
        ("MAX_TRANSFORM_FEEDBACK_SEPARATE_COMPONENTS", 0x8C80),
        ("INTERLEAVED_ATTRIBS", 0x8C8C), ("SEPARATE_ATTRIBS", 0x8C8D),
        ("UNIFORM_BUFFER", 0x8A11), ("UNIFORM_BUFFER_BINDING", 0x8A28),
        ("UNIFORM_BUFFER_START", 0x8A29), ("UNIFORM_BUFFER_SIZE", 0x8A2A),
        ("MAX_VERTEX_UNIFORM_BLOCKS", 0x8A2B), ("MAX_FRAGMENT_UNIFORM_BLOCKS", 0x8A2D),
        ("MAX_COMBINED_UNIFORM_BLOCKS", 0x8A2E), ("MAX_UNIFORM_BUFFER_BINDINGS", 0x8A2F),
        ("MAX_UNIFORM_BLOCK_SIZE", 0x8A30),
        ("MAX_COMBINED_VERTEX_UNIFORM_COMPONENTS", 0x8A31),
        ("MAX_COMBINED_FRAGMENT_UNIFORM_COMPONENTS", 0x8A33),
        ("UNIFORM_BUFFER_OFFSET_ALIGNMENT", 0x8A34), ("ACTIVE_UNIFORM_BLOCKS", 0x8A36),
        ("UNIFORM_TYPE", 0x8A37), ("UNIFORM_SIZE", 0x8A38), ("UNIFORM_BLOCK_INDEX", 0x8A3A),
        ("UNIFORM_OFFSET", 0x8A3B), ("UNIFORM_ARRAY_STRIDE", 0x8A3C),
        ("UNIFORM_MATRIX_STRIDE", 0x8A3D), ("UNIFORM_IS_ROW_MAJOR", 0x8A3E),
        ("UNIFORM_BLOCK_BINDING", 0x8A3F), ("UNIFORM_BLOCK_DATA_SIZE", 0x8A40),
        ("UNIFORM_BLOCK_ACTIVE_UNIFORMS", 0x8A42),
        ("UNIFORM_BLOCK_ACTIVE_UNIFORM_INDICES", 0x8A43),
        ("UNIFORM_BLOCK_REFERENCED_BY_VERTEX_SHADER", 0x8A44),
        ("UNIFORM_BLOCK_REFERENCED_BY_FRAGMENT_SHADER", 0x8A46),
        ("INVALID_INDEX", 0xFFFFFFFF),
        ("COPY_READ_BUFFER", 0x8F36), ("COPY_WRITE_BUFFER", 0x8F37),
        ("COPY_READ_BUFFER_BINDING", 0x8F36), ("COPY_WRITE_BUFFER_BINDING", 0x8F37),
        ("VERTEX_ARRAY_BINDING", 0x85B5),
        ("VERTEX_ATTRIB_ARRAY_DIVISOR", 0x88FE), ("VERTEX_ATTRIB_ARRAY_INTEGER", 0x88FD),
        ("MAX_ELEMENTS_VERTICES", 0x80E8), ("MAX_ELEMENTS_INDICES", 0x80E9), ("MAX_ELEMENT_INDEX", 0x8D6B),
        ("MIN_PROGRAM_TEXEL_OFFSET", 0x8904), ("MAX_PROGRAM_TEXEL_OFFSET", 0x8905),
        ("MAX_VARYING_COMPONENTS", 0x8B4B),
        ("MAX_VERTEX_OUTPUT_COMPONENTS", 0x9122), ("MAX_FRAGMENT_INPUT_COMPONENTS", 0x9125),
        ("MAX_TEXTURE_LOD_BIAS", 0x84FD),
        ("TEXTURE_MIN_LOD", 0x813A), ("TEXTURE_MAX_LOD", 0x813B),
        ("TEXTURE_BASE_LEVEL", 0x813C), ("TEXTURE_MAX_LEVEL", 0x813D),
        ("TEXTURE_COMPARE_MODE", 0x884C), ("TEXTURE_COMPARE_FUNC", 0x884D),
        ("COMPARE_REF_TO_TEXTURE", 0x884E),
        ("DEPTH_COMPONENT24", 0x81A6), ("DEPTH_COMPONENT32F", 0x8CAC),
        ("UNSIGNED_INT_2_10_10_10_REV", 0x8368), ("UNSIGNED_INT_24_8", 0x84FA),
        ("UNSIGNED_INT_10F_11F_11F_REV", 0x8C3B), ("FLOAT_32_UNSIGNED_INT_24_8_REV", 0x8DAD),
        ("UNSIGNED_NORMALIZED", 0x8C17), ("SIGNED_NORMALIZED", 0x8F9C),
        ("FRAMEBUFFER_ATTACHMENT_COLOR_ENCODING", 0x8210),
        ("FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE", 0x8211),
        ("FRAMEBUFFER_ATTACHMENT_RED_SIZE", 0x8212), ("FRAMEBUFFER_ATTACHMENT_GREEN_SIZE", 0x8213),
        ("FRAMEBUFFER_ATTACHMENT_BLUE_SIZE", 0x8214), ("FRAMEBUFFER_ATTACHMENT_ALPHA_SIZE", 0x8215),
        ("FRAMEBUFFER_ATTACHMENT_DEPTH_SIZE", 0x8216), ("FRAMEBUFFER_ATTACHMENT_STENCIL_SIZE", 0x8217),
        ("HALF_FLOAT", 0x140B), ("RG", 0x8227), ("RG_INTEGER", 0x8228),
        ("PIXEL_PACK_BUFFER", 0x88EB), ("PIXEL_UNPACK_BUFFER", 0x88EC),
        ("PIXEL_PACK_BUFFER_BINDING", 0x88ED), ("PIXEL_UNPACK_BUFFER_BINDING", 0x88EF),
        ("DYNAMIC_READ", 0x88E9), ("DYNAMIC_COPY", 0x88EA),
        ("STATIC_READ", 0x88E5), ("STATIC_COPY", 0x88E6),
        ("STREAM_READ", 0x88E1), ("STREAM_COPY", 0x88E2),
        ("MIN", 0x8007), ("MAX", 0x8008),
        ("RASTERIZER_DISCARD", 0x8C89),
        ("FRAGMENT_SHADER_DERIVATIVE_HINT", 0x8B8B),
        ("FLOAT_MAT2x3", 0x8B65), ("FLOAT_MAT2x4", 0x8B66), ("FLOAT_MAT3x2", 0x8B67),
        ("FLOAT_MAT3x4", 0x8B68), ("FLOAT_MAT4x2", 0x8B69), ("FLOAT_MAT4x3", 0x8B6A),
        ("SAMPLER_BINDING", 0x8919),
        ("TEXTURE_IMMUTABLE_FORMAT", 0x912F), ("TEXTURE_IMMUTABLE_LEVELS", 0x82DF),
        ("MAX_CLIENT_WAIT_TIMEOUT_WEBGL", 0x9247), ("TIMEOUT_IGNORED", -1),
    ];

    private static void InstallWebGl2Constants(IntPtr obj, IntPtr ctx)
    {
        foreach (var (name, value) in WebGl2Constants) SetProp(ctx, obj, name, JSValueMakeNumber(ctx, value));
    }

    // P2c: the WebGL2-only method table, in checklist C2 IDL order.
    // Installed only on webgl2 contexts; the 1.0 table above stays
    // the full WebGL1 surface.
    private void AddWebGl2Members(IntPtr obj, WebGlState state)
    {
        SetProp(obj, "copyBufferSubData", MakeHostFunction("webglCopyBufferSubData", state));
        SetProp(obj, "getBufferSubData", MakeHostFunction("webglGetBufferSubData", state));
        SetProp(obj, "blitFramebuffer", MakeHostFunction("webglBlitFramebuffer", state));
        SetProp(obj, "framebufferTextureLayer", MakeHostFunction("webglFramebufferTextureLayer", state));
        SetProp(obj, "invalidateFramebuffer", MakeHostFunction("webglInvalidateFramebuffer", state));
        SetProp(obj, "invalidateSubFramebuffer", MakeHostFunction("webglInvalidateSubFramebuffer", state));
        SetProp(obj, "readBuffer", MakeHostFunction("webglReadBuffer", state));
        SetProp(obj, "getInternalformatParameter", MakeHostFunction("webglGetInternalformatParameter", state));
        SetProp(obj, "renderbufferStorageMultisample", MakeHostFunction("webglRenderbufferStorageMultisample", state));
        SetProp(obj, "texStorage2D", MakeHostFunction("webglTexStorage2D", state));
        SetProp(obj, "texStorage3D", MakeHostFunction("webglTexStorage3D", state));
        SetProp(obj, "texImage3D", MakeHostFunction("webglTexImage3D", state));
        SetProp(obj, "texSubImage3D", MakeHostFunction("webglTexSubImage3D", state));
        SetProp(obj, "copyTexSubImage3D", MakeHostFunction("webglCopyTexSubImage3D", state));
        SetProp(obj, "compressedTexImage3D", MakeHostFunction("webglCompressedTexImage3D", state));
        SetProp(obj, "compressedTexSubImage3D", MakeHostFunction("webglCompressedTexSubImage3D", state));
        SetProp(obj, "getFragDataLocation", MakeHostFunction("webglGetFragDataLocation", state));
        SetProp(obj, "uniform1ui", MakeHostFunction("webglUniform1ui", state));
        SetProp(obj, "uniform2ui", MakeHostFunction("webglUniform2ui", state));
        SetProp(obj, "uniform3ui", MakeHostFunction("webglUniform3ui", state));
        SetProp(obj, "uniform4ui", MakeHostFunction("webglUniform4ui", state));
        SetProp(obj, "uniform1uiv", MakeHostFunction("webglUniform1uiv", state));
        SetProp(obj, "uniform2uiv", MakeHostFunction("webglUniform2uiv", state));
        SetProp(obj, "uniform3uiv", MakeHostFunction("webglUniform3uiv", state));
        SetProp(obj, "uniform4uiv", MakeHostFunction("webglUniform4uiv", state));
        SetProp(obj, "uniformMatrix3x2fv", MakeHostFunction("webglUniformMatrix3x2fv", state));
        SetProp(obj, "uniformMatrix4x2fv", MakeHostFunction("webglUniformMatrix4x2fv", state));
        SetProp(obj, "uniformMatrix2x3fv", MakeHostFunction("webglUniformMatrix2x3fv", state));
        SetProp(obj, "uniformMatrix4x3fv", MakeHostFunction("webglUniformMatrix4x3fv", state));
        SetProp(obj, "uniformMatrix2x4fv", MakeHostFunction("webglUniformMatrix2x4fv", state));
        SetProp(obj, "uniformMatrix3x4fv", MakeHostFunction("webglUniformMatrix3x4fv", state));
        SetProp(obj, "vertexAttribI4i", MakeHostFunction("webglVertexAttribI4i", state));
        SetProp(obj, "vertexAttribI4ui", MakeHostFunction("webglVertexAttribI4ui", state));
        SetProp(obj, "vertexAttribI4iv", MakeHostFunction("webglVertexAttribI4iv", state));
        SetProp(obj, "vertexAttribI4uiv", MakeHostFunction("webglVertexAttribI4uiv", state));
        SetProp(obj, "vertexAttribIPointer", MakeHostFunction("webglVertexAttribIPointer", state));
        SetProp(obj, "vertexAttribDivisor", MakeHostFunction("webglVertexAttribDivisor", state));
        SetProp(obj, "drawArraysInstanced", MakeHostFunction("webglDrawArraysInstanced", state));
        SetProp(obj, "drawElementsInstanced", MakeHostFunction("webglDrawElementsInstanced", state));
        SetProp(obj, "drawRangeElements", MakeHostFunction("webglDrawRangeElements", state));
        SetProp(obj, "drawBuffers", MakeHostFunction("webglDrawBuffers", state));
        SetProp(obj, "clearBufferfv", MakeHostFunction("webglClearBufferfv", state));
        SetProp(obj, "clearBufferiv", MakeHostFunction("webglClearBufferiv", state));
        SetProp(obj, "clearBufferuiv", MakeHostFunction("webglClearBufferuiv", state));
        SetProp(obj, "clearBufferfi", MakeHostFunction("webglClearBufferfi", state));
        SetProp(obj, "createQuery", MakeHostFunction("webglCreateQuery", state));
        SetProp(obj, "deleteQuery", MakeHostFunction("webglDeleteQuery", state));
        SetProp(obj, "isQuery", MakeHostFunction("webglIsQuery", state));
        SetProp(obj, "beginQuery", MakeHostFunction("webglBeginQuery", state));
        SetProp(obj, "endQuery", MakeHostFunction("webglEndQuery", state));
        SetProp(obj, "getQuery", MakeHostFunction("webglGetQuery", state));
        SetProp(obj, "getQueryParameter", MakeHostFunction("webglGetQueryParameter", state));
        SetProp(obj, "createSampler", MakeHostFunction("webglCreateSampler", state));
        SetProp(obj, "deleteSampler", MakeHostFunction("webglDeleteSampler", state));
        SetProp(obj, "isSampler", MakeHostFunction("webglIsSampler", state));
        SetProp(obj, "bindSampler", MakeHostFunction("webglBindSampler", state));
        SetProp(obj, "samplerParameteri", MakeHostFunction("webglSamplerParameteri", state));
        SetProp(obj, "samplerParameterf", MakeHostFunction("webglSamplerParameterf", state));
        SetProp(obj, "getSamplerParameter", MakeHostFunction("webglGetSamplerParameter", state));
        SetProp(obj, "fenceSync", MakeHostFunction("webglFenceSync", state));
        SetProp(obj, "isSync", MakeHostFunction("webglIsSync", state));
        SetProp(obj, "deleteSync", MakeHostFunction("webglDeleteSync", state));
        SetProp(obj, "clientWaitSync", MakeHostFunction("webglClientWaitSync", state));
        SetProp(obj, "waitSync", MakeHostFunction("webglWaitSync", state));
        SetProp(obj, "getSyncParameter", MakeHostFunction("webglGetSyncParameter", state));
        SetProp(obj, "createTransformFeedback", MakeHostFunction("webglCreateTransformFeedback", state));
        SetProp(obj, "deleteTransformFeedback", MakeHostFunction("webglDeleteTransformFeedback", state));
        SetProp(obj, "isTransformFeedback", MakeHostFunction("webglIsTransformFeedback", state));
        SetProp(obj, "bindTransformFeedback", MakeHostFunction("webglBindTransformFeedback", state));
        SetProp(obj, "beginTransformFeedback", MakeHostFunction("webglBeginTransformFeedback", state));
        SetProp(obj, "endTransformFeedback", MakeHostFunction("webglEndTransformFeedback", state));
        SetProp(obj, "pauseTransformFeedback", MakeHostFunction("webglPauseTransformFeedback", state));
        SetProp(obj, "resumeTransformFeedback", MakeHostFunction("webglResumeTransformFeedback", state));
        SetProp(obj, "transformFeedbackVaryings", MakeHostFunction("webglTransformFeedbackVaryings", state));
        SetProp(obj, "getTransformFeedbackVarying", MakeHostFunction("webglGetTransformFeedbackVarying", state));
        SetProp(obj, "bindBufferBase", MakeHostFunction("webglBindBufferBase", state));
        SetProp(obj, "bindBufferRange", MakeHostFunction("webglBindBufferRange", state));
        SetProp(obj, "getIndexedParameter", MakeHostFunction("webglGetIndexedParameter", state));
        SetProp(obj, "getUniformIndices", MakeHostFunction("webglGetUniformIndices", state));
        SetProp(obj, "getActiveUniforms", MakeHostFunction("webglGetActiveUniforms", state));
        SetProp(obj, "getUniformBlockIndex", MakeHostFunction("webglGetUniformBlockIndex", state));
        SetProp(obj, "getActiveUniformBlockParameter", MakeHostFunction("webglGetActiveUniformBlockParameter", state));
        SetProp(obj, "getActiveUniformBlockName", MakeHostFunction("webglGetActiveUniformBlockName", state));
        SetProp(obj, "uniformBlockBinding", MakeHostFunction("webglUniformBlockBinding", state));
        SetProp(obj, "createVertexArray", MakeHostFunction("webglCreateVertexArray", state));
        SetProp(obj, "deleteVertexArray", MakeHostFunction("webglDeleteVertexArray", state));
        SetProp(obj, "isVertexArray", MakeHostFunction("webglIsVertexArray", state));
        SetProp(obj, "bindVertexArray", MakeHostFunction("webglBindVertexArray", state));
    }

    // B1 shell grown into the B2/B3a surface: canvas link, constants,
    // and the context method table. Bind (buffer/texture/framebuffer),
    // upload, framebuffer and draw entry points land with B3b-B3f.
    private IntPtr BuildWebGlContext(WebGlState state)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        SetProp(obj, "canvas", WrapNode(state.Node));
        InstallWebGlConstants(obj, context);
        if (state.IsWebGL2) InstallWebGl2Constants(obj, context);
        if (state.IsWebGL2) AddWebGl2Members(obj, state);
        SetProp(obj, "getContextAttributes", MakeHostFunction("webglGetContextAttributes", state));
        SetProp(obj, "isContextLost", MakeHostFunction("webglIsContextLost", state));
        SetProp(obj, "getSupportedExtensions", MakeHostFunction("webglGetSupportedExtensions", state));
        SetProp(obj, "getExtension", MakeHostFunction("webglGetExtension", state));
        SetProp(obj, "getParameter", MakeHostFunction("webglGetParameter", state));
        SetProp(obj, "getError", MakeHostFunction("webglGetError", state));
        SetProp(obj, "enable", MakeHostFunction("webglEnable", state));
        SetProp(obj, "disable", MakeHostFunction("webglDisable", state));
        SetProp(obj, "isEnabled", MakeHostFunction("webglIsEnabled", state));
        SetProp(obj, "blendColor", MakeHostFunction("webglBlendColor", state));
        SetProp(obj, "blendEquation", MakeHostFunction("webglBlendEquation", state));
        SetProp(obj, "blendEquationSeparate", MakeHostFunction("webglBlendEquationSeparate", state));
        SetProp(obj, "blendFunc", MakeHostFunction("webglBlendFunc", state));
        SetProp(obj, "blendFuncSeparate", MakeHostFunction("webglBlendFuncSeparate", state));
        SetProp(obj, "clearColor", MakeHostFunction("webglClearColor", state));
        SetProp(obj, "clearDepth", MakeHostFunction("webglClearDepth", state));
        SetProp(obj, "clearStencil", MakeHostFunction("webglClearStencil", state));
        SetProp(obj, "clear", MakeHostFunction("webglClear", state));
        SetProp(obj, "colorMask", MakeHostFunction("webglColorMask", state));
        SetProp(obj, "depthMask", MakeHostFunction("webglDepthMask", state));
        SetProp(obj, "depthFunc", MakeHostFunction("webglDepthFunc", state));
        SetProp(obj, "depthRange", MakeHostFunction("webglDepthRange", state));
        SetProp(obj, "stencilFunc", MakeHostFunction("webglStencilFunc", state));
        SetProp(obj, "stencilFuncSeparate", MakeHostFunction("webglStencilFuncSeparate", state));
        SetProp(obj, "stencilMask", MakeHostFunction("webglStencilMask", state));
        SetProp(obj, "stencilMaskSeparate", MakeHostFunction("webglStencilMaskSeparate", state));
        SetProp(obj, "stencilOp", MakeHostFunction("webglStencilOp", state));
        SetProp(obj, "stencilOpSeparate", MakeHostFunction("webglStencilOpSeparate", state));
        SetProp(obj, "cullFace", MakeHostFunction("webglCullFace", state));
        SetProp(obj, "frontFace", MakeHostFunction("webglFrontFace", state));
        SetProp(obj, "lineWidth", MakeHostFunction("webglLineWidth", state));
        SetProp(obj, "polygonOffset", MakeHostFunction("webglPolygonOffset", state));
        SetProp(obj, "sampleCoverage", MakeHostFunction("webglSampleCoverage", state));
        SetProp(obj, "hint", MakeHostFunction("webglHint", state));
        SetProp(obj, "pixelStorei", MakeHostFunction("webglPixelStorei", state));
        SetProp(obj, "scissor", MakeHostFunction("webglScissor", state));
        SetProp(obj, "viewport", MakeHostFunction("webglViewport", state));
        SetProp(obj, "finish", MakeHostFunction("webglFinish", state));
        SetProp(obj, "flush", MakeHostFunction("webglFlush", state));
        SetProp(obj, "createBuffer", MakeHostFunction("webglCreateBuffer", state));
        SetProp(obj, "deleteBuffer", MakeHostFunction("webglDeleteBuffer", state));
        SetProp(obj, "isBuffer", MakeHostFunction("webglIsBuffer", state));
        SetProp(obj, "createFramebuffer", MakeHostFunction("webglCreateFramebuffer", state));
        SetProp(obj, "deleteFramebuffer", MakeHostFunction("webglDeleteFramebuffer", state));
        SetProp(obj, "isFramebuffer", MakeHostFunction("webglIsFramebuffer", state));
        SetProp(obj, "createRenderbuffer", MakeHostFunction("webglCreateRenderbuffer", state));
        SetProp(obj, "deleteRenderbuffer", MakeHostFunction("webglDeleteRenderbuffer", state));
        SetProp(obj, "isRenderbuffer", MakeHostFunction("webglIsRenderbuffer", state));
        SetProp(obj, "createTexture", MakeHostFunction("webglCreateTexture", state));
        SetProp(obj, "deleteTexture", MakeHostFunction("webglDeleteTexture", state));
        SetProp(obj, "isTexture", MakeHostFunction("webglIsTexture", state));
        SetProp(obj, "createProgram", MakeHostFunction("webglCreateProgram", state));
        SetProp(obj, "deleteProgram", MakeHostFunction("webglDeleteProgram", state));
        SetProp(obj, "isProgram", MakeHostFunction("webglIsProgram", state));
        SetProp(obj, "createShader", MakeHostFunction("webglCreateShader", state));
        SetProp(obj, "deleteShader", MakeHostFunction("webglDeleteShader", state));
        SetProp(obj, "isShader", MakeHostFunction("webglIsShader", state));
        SetProp(obj, "bindBuffer", MakeHostFunction("webglBindBuffer", state));
        SetProp(obj, "bufferData", MakeHostFunction("webglBufferData", state));
        SetProp(obj, "bufferSubData", MakeHostFunction("webglBufferSubData", state));
        SetProp(obj, "getBufferParameter", MakeHostFunction("webglGetBufferParameter", state));
        SetProp(obj, "enableVertexAttribArray", MakeHostFunction("webglEnableVertexAttribArray", state));
        SetProp(obj, "disableVertexAttribArray", MakeHostFunction("webglDisableVertexAttribArray", state));
        SetProp(obj, "vertexAttribPointer", MakeHostFunction("webglVertexAttribPointer", state));
        SetProp(obj, "vertexAttrib1f", MakeHostFunction("webglVertexAttrib1f", state));
        SetProp(obj, "vertexAttrib2f", MakeHostFunction("webglVertexAttrib2f", state));
        SetProp(obj, "vertexAttrib3f", MakeHostFunction("webglVertexAttrib3f", state));
        SetProp(obj, "vertexAttrib4f", MakeHostFunction("webglVertexAttrib4f", state));
        SetProp(obj, "vertexAttrib1fv", MakeHostFunction("webglVertexAttrib1fv", state));
        SetProp(obj, "vertexAttrib2fv", MakeHostFunction("webglVertexAttrib2fv", state));
        SetProp(obj, "vertexAttrib3fv", MakeHostFunction("webglVertexAttrib3fv", state));
        SetProp(obj, "vertexAttrib4fv", MakeHostFunction("webglVertexAttrib4fv", state));
        SetProp(obj, "getVertexAttrib", MakeHostFunction("webglGetVertexAttrib", state));
        SetProp(obj, "getVertexAttribOffset", MakeHostFunction("webglGetVertexAttribOffset", state));
        SetProp(obj, "drawingBufferWidth", JSValueMakeNumber(context, state.StoreWidth));
        SetProp(obj, "drawingBufferHeight", JSValueMakeNumber(context, state.StoreHeight));
        SetProp(obj, "bindFramebuffer", MakeHostFunction("webglBindFramebuffer", state));
        SetProp(obj, "checkFramebufferStatus", MakeHostFunction("webglCheckFramebufferStatus", state));
        SetProp(obj, "framebufferTexture2D", MakeHostFunction("webglFramebufferTexture2D", state));
        SetProp(obj, "framebufferRenderbuffer", MakeHostFunction("webglFramebufferRenderbuffer", state));
        SetProp(obj, "getFramebufferAttachmentParameter", MakeHostFunction("webglGetFramebufferAttachmentParameter", state));
        SetProp(obj, "bindRenderbuffer", MakeHostFunction("webglBindRenderbuffer", state));
        SetProp(obj, "renderbufferStorage", MakeHostFunction("webglRenderbufferStorage", state));
        SetProp(obj, "getRenderbufferParameter", MakeHostFunction("webglGetRenderbufferParameter", state));
        SetProp(obj, "drawingBufferColorSpace", MakeString(context, "srgb"));
        SetProp(obj, "unpackColorSpace", MakeString(context, "srgb"));
        SetProp(obj, "bindTexture", MakeHostFunction("webglBindTexture", state));
        SetProp(obj, "activeTexture", MakeHostFunction("webglActiveTexture", state));
        SetProp(obj, "texParameteri", MakeHostFunction("webglTexParameteri", state));
        SetProp(obj, "texParameterf", MakeHostFunction("webglTexParameterf", state));
        SetProp(obj, "getTexParameter", MakeHostFunction("webglGetTexParameter", state));
        SetProp(obj, "texImage2D", MakeHostFunction("webglTexImage2D", state));
        SetProp(obj, "texSubImage2D", MakeHostFunction("webglTexSubImage2D", state));
        SetProp(obj, "copyTexImage2D", MakeHostFunction("webglCopyTexImage2D", state));
        SetProp(obj, "copyTexSubImage2D", MakeHostFunction("webglCopyTexSubImage2D", state));
        SetProp(obj, "generateMipmap", MakeHostFunction("webglGenerateMipmap", state));
        SetProp(obj, "compressedTexImage2D", MakeHostFunction("webglCompressedTexImage2D", state));
        SetProp(obj, "compressedTexSubImage2D", MakeHostFunction("webglCompressedTexSubImage2D", state));
        SetProp(obj, "drawArrays", MakeHostFunction("webglDrawArrays", state));
        SetProp(obj, "drawElements", MakeHostFunction("webglDrawElements", state));
        SetProp(obj, "readPixels", MakeHostFunction("webglReadPixels", state));
        SetProp(obj, "shaderSource", MakeHostFunction("webglShaderSource", state));
        SetProp(obj, "compileShader", MakeHostFunction("webglCompileShader", state));
        SetProp(obj, "getShaderParameter", MakeHostFunction("webglGetShaderParameter", state));
        SetProp(obj, "getShaderInfoLog", MakeHostFunction("webglGetShaderInfoLog", state));
        SetProp(obj, "attachShader", MakeHostFunction("webglAttachShader", state));
        SetProp(obj, "detachShader", MakeHostFunction("webglDetachShader", state));
        SetProp(obj, "linkProgram", MakeHostFunction("webglLinkProgram", state));
        SetProp(obj, "getProgramParameter", MakeHostFunction("webglGetProgramParameter", state));
        SetProp(obj, "getProgramInfoLog", MakeHostFunction("webglGetProgramInfoLog", state));
        SetProp(obj, "useProgram", MakeHostFunction("webglUseProgram", state));
        SetProp(obj, "validateProgram", MakeHostFunction("webglValidateProgram", state));
        SetProp(obj, "getActiveAttrib", MakeHostFunction("webglGetActiveAttrib", state));
        SetProp(obj, "getActiveUniform", MakeHostFunction("webglGetActiveUniform", state));
        SetProp(obj, "getAttribLocation", MakeHostFunction("webglGetAttribLocation", state));
        SetProp(obj, "getUniformLocation", MakeHostFunction("webglGetUniformLocation", state));
        SetProp(obj, "getUniform", MakeHostFunction("webglGetUniform", state));
        SetProp(obj, "uniform1f", MakeHostFunction("webglUniform1f", state));
        SetProp(obj, "uniform2f", MakeHostFunction("webglUniform2f", state));
        SetProp(obj, "uniform3f", MakeHostFunction("webglUniform3f", state));
        SetProp(obj, "uniform4f", MakeHostFunction("webglUniform4f", state));
        SetProp(obj, "uniform1i", MakeHostFunction("webglUniform1i", state));
        SetProp(obj, "uniform2i", MakeHostFunction("webglUniform2i", state));
        SetProp(obj, "uniform3i", MakeHostFunction("webglUniform3i", state));
        SetProp(obj, "uniform4i", MakeHostFunction("webglUniform4i", state));
        SetProp(obj, "uniform1fv", MakeHostFunction("webglUniform1fv", state));
        SetProp(obj, "uniform2fv", MakeHostFunction("webglUniform2fv", state));
        SetProp(obj, "uniform3fv", MakeHostFunction("webglUniform3fv", state));
        SetProp(obj, "uniform4fv", MakeHostFunction("webglUniform4fv", state));
        SetProp(obj, "uniform1iv", MakeHostFunction("webglUniform1iv", state));
        SetProp(obj, "uniform2iv", MakeHostFunction("webglUniform2iv", state));
        SetProp(obj, "uniform3iv", MakeHostFunction("webglUniform3iv", state));
        SetProp(obj, "uniform4iv", MakeHostFunction("webglUniform4iv", state));
        SetProp(obj, "uniformMatrix2fv", MakeHostFunction("webglUniformMatrix2fv", state));
        SetProp(obj, "uniformMatrix3fv", MakeHostFunction("webglUniformMatrix3fv", state));
        SetProp(obj, "uniformMatrix4fv", MakeHostFunction("webglUniformMatrix4fv", state));
        SetProp(obj, "bindAttribLocation", MakeHostFunction("webglBindAttribLocation", state));
        SetProp(obj, "getShaderPrecisionFormat", MakeHostFunction("webglGetShaderPrecisionFormat", state));
        return obj;
    }

    private const int WebGlInvalidEnum = 0x0500;
    private const int WebGlInvalidValue = 0x0501;
    private const int WebGlInvalidFramebufferOperation = 0x0506;

    private static int WebGlInt(IntPtr ctx, IntPtr[] args, int index, int fallback = 0)
        => args.Length > index ? ToInt32(JSValueToNumber(ctx, args[index], out _)) : fallback;

    private static double WebGlNum(IntPtr ctx, IntPtr[] args, int index, double fallback = 0)
        => args.Length > index ? JSValueToNumber(ctx, args[index], out _) : fallback;

    private static bool WebGlBool(IntPtr ctx, IntPtr[] args, int index)
        => args.Length > index && JSValueToBoolean(ctx, args[index]);

    private static void WebGlError(WebGlState state, int code)
    {
        // While lost, GL errors are suppressed: only the sticky
        // CONTEXT_LOST_WEBGL answers getError until restore.
        if (state.ContextLost) return;
        if (state.Error == 0) state.Error = code;
    }

    private static bool IsEnableCap(int cap) => cap is 0x0B44 or 0x0BE2 or 0x0BD0 or 0x0B90 or 0x0B71 or 0x0C11 or 0x8037 or 0x809E or 0x80A0;

    private static bool IsEnableCap(WebGlState s, int cap)
        => IsEnableCap(cap) || (s.IsWebGL2 && cap == 0x8C89);
    // MIN and MAX need EXT_blend_minmax in 1.0; they are core
    // in 2.0.
    private static bool WebGlBlendEquationOk(WebGlState s, int mode)
        => mode is 0x8006 or 0x800A or 0x800B
            || ((s.IsWebGL2 || s.Extensions.ContainsKey("EXT_blend_minmax")) && mode is 0x8007 or 0x8008);
    private static bool IsBlendFactor(int factor) => factor is 0 or 1 or (>= 0x0300 and <= 0x0308) or (>= 0x8001 and <= 0x8004);
    private static bool IsCompareFunc(int func) => func is >= 0x0200 and <= 0x0207;
    private static bool IsStencilOp(int op) => op is 0x1E00 or 0x1E01 or 0x1E02 or 0x1E03 or 0x150A or 0x8507 or 0x8508;
    private static bool IsFace(int face) => face is 0x0404 or 0x0405 or 0x0408;
    private static bool IsHintTarget(int target) => target is 0x8192 or 0x8B8B;
    private static bool IsHintMode(int mode) => mode is 0x1100 or 0x1101 or 0x1102;

    private IntPtr WebGlGetContextAttributes(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s) return JSValueMakeNull(ctx);
        var a = s.Attributes;
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(ctx, obj);
        s.Wrappers.Add(obj);
        SetProp(obj, "alpha", JSValueMakeBoolean(ctx, a.Alpha));
        SetProp(obj, "depth", JSValueMakeBoolean(ctx, a.Depth));
        SetProp(obj, "stencil", JSValueMakeBoolean(ctx, a.Stencil));
        SetProp(obj, "antialias", JSValueMakeBoolean(ctx, a.Antialias));
        SetProp(obj, "premultipliedAlpha", JSValueMakeBoolean(ctx, a.PremultipliedAlpha));
        SetProp(obj, "preserveDrawingBuffer", JSValueMakeBoolean(ctx, a.PreserveDrawingBuffer));
        SetProp(obj, "powerPreference", MakeString(ctx, a.PowerPreference));
        SetProp(obj, "failIfMajorPerformanceCaveat", JSValueMakeBoolean(ctx, a.FailIfMajorPerformanceCaveat));
        SetProp(obj, "desynchronized", JSValueMakeBoolean(ctx, a.Desynchronized));
        return obj;
    }

    private static IntPtr WebGlIsContextLost(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState lost && lost.ContextLost) return JSValueMakeBoolean(ctx, true);
        return JSValueMakeBoolean(ctx, false);
    }

    private IntPtr WebGlGetSupportedExtensions(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var names = WebGlValidation.SupportedNames(gl.GetExtensions(s.BridgeContextId));
        if (s.IsWebGL2) names = names.Where(n => !WebGlValidation.PromotedToCore2.Contains(n)).ToArray();
        var items = new IntPtr[names.Length];
        for (var i = 0; i < names.Length; i++) items[i] = MakeString(ctx, names[i]);
        return MakeArray(items);
    }

    private IntPtr WebGlGetExtension(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var name = args.Length > 0 ? ToManagedString(ctx, args[0]) ?? "" : "";
        var entry = WebGlValidation.Lookup(name);
        if (entry is null) return JSValueMakeNull(ctx);
        // Promoted extensions are core in 2.0: getExtension answers
        // null for them there, and only there.
        if (s.IsWebGL2 && WebGlValidation.PromotedToCore2.Contains(entry.RegistryName)) return JSValueMakeNull(ctx);
        var backend = new HashSet<string>(gl.GetExtensions(s.BridgeContextId), StringComparer.Ordinal);
        if (!backend.Contains(entry.EvidenceToken)) return JSValueMakeNull(ctx);
        if (s.Extensions.TryGetValue(entry.RegistryName, out var existing)) return existing;
        // WEBGL_lose_context gains loseContext/restoreContext with the
        // B3f loss work; the object identity rule already holds here.
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(ctx, obj);
        if (entry.RegistryName == "WEBGL_lose_context")
        {
            SetProp(obj, "loseContext", MakeHostFunction("webglLoseContext", s));
            SetProp(obj, "restoreContext", MakeHostFunction("webglRestoreContext", s));
        }
        if (entry.RegistryName == "WEBGL_draw_buffers")
        {
            SetProp(obj, "drawBuffersWEBGL", MakeHostFunction("webglDrawBuffersWEBGL", s));
            SetProp(obj, "MAX_COLOR_ATTACHMENTS_WEBGL", JSValueMakeNumber(ctx, 0x8CDF));
            SetProp(obj, "MAX_DRAW_BUFFERS_WEBGL", JSValueMakeNumber(ctx, 0x8824));
        }
        if (entry.RegistryName == "WEBGL_depth_texture")
            SetProp(obj, "UNSIGNED_INT_24_8_WEBGL", JSValueMakeNumber(ctx, 0x84FA));
        if (entry.RegistryName == "EXT_sRGB")
        {
            SetProp(obj, "SRGB_EXT", JSValueMakeNumber(ctx, 0x8C40));
            SetProp(obj, "SRGB_ALPHA_EXT", JSValueMakeNumber(ctx, 0x8C42));
            SetProp(obj, "SRGB8_ALPHA8_EXT", JSValueMakeNumber(ctx, 0x8C43));
        }
        if (entry.RegistryName == "WEBGL_compressed_texture_s3tc")
        {
            SetProp(obj, "COMPRESSED_RGB_S3TC_DXT1_EXT", JSValueMakeNumber(ctx, 0x83F0));
            SetProp(obj, "COMPRESSED_RGBA_S3TC_DXT1_EXT", JSValueMakeNumber(ctx, 0x83F1));
            SetProp(obj, "COMPRESSED_RGBA_S3TC_DXT3_EXT", JSValueMakeNumber(ctx, 0x83F2));
            SetProp(obj, "COMPRESSED_RGBA_S3TC_DXT5_EXT", JSValueMakeNumber(ctx, 0x83F3));
            SetProp(obj, "COMPRESSED_SRGB_S3TC_DXT1_EXT", JSValueMakeNumber(ctx, 0x8C4C));
            SetProp(obj, "COMPRESSED_SRGB_ALPHA_S3TC_DXT1_EXT", JSValueMakeNumber(ctx, 0x8C4D));
            SetProp(obj, "COMPRESSED_SRGB_ALPHA_S3TC_DXT3_EXT", JSValueMakeNumber(ctx, 0x8C4E));
            SetProp(obj, "COMPRESSED_SRGB_ALPHA_S3TC_DXT5_EXT", JSValueMakeNumber(ctx, 0x8C4F));
        }
        s.Extensions[entry.RegistryName] = obj;
        s.Wrappers.Add(obj);
        return obj;
    }

    private static bool TryBindingKind(int pname, out GlObjectKind kind)
    {
        kind = GlObjectKind.Buffer;
        switch (pname)
        {
            case 0x8894: case 0x8895: kind = GlObjectKind.Buffer; return true;
            case 0x8F36: case 0x8F37: case 0x88ED: case 0x88EF: kind = GlObjectKind.Buffer; return true;
            case 0x8CA6: case 0x8CAA: kind = GlObjectKind.Framebuffer; return true;
            case 0x8CA7: kind = GlObjectKind.Renderbuffer; return true;
            case 0x8069: case 0x8514: case 0x806A: case 0x8C1D: kind = GlObjectKind.Texture; return true;
            case 0x85B5: kind = GlObjectKind.VertexArray; return true;
            case 0x8E25: kind = GlObjectKind.TransformFeedback; return true;
            case 0x8865: kind = GlObjectKind.Query; return true;
            case 0x8919: kind = GlObjectKind.Sampler; return true;
            default: return false;
        }
    }

    private IntPtr WebGlBindingWrapper(WebGlState s, GlObjectKind kind, long rawHandle)
    {
        var handle = unchecked((int)rawHandle);
        if (handle == 0) return JSValueMakeNull(context);
        foreach (var o in s.Objects)
        {
            // Queries report attached objects even when deleted; GL
            // owns liveness from here. Only creation-time binding
            // requires a live object.
            if (!o.IsShader && o.Kind == kind && o.Handle == handle && o.Owner == s)
                return o.Wrapper;
        }
        return JSValueMakeNull(context);
    }

    private IntPtr WebGlProgramWrapper(WebGlState s, long rawHandle)
    {
        var handle = unchecked((int)rawHandle);
        if (handle == 0) return JSValueMakeNull(context);
        foreach (var o in s.Objects)
        {
            if (!o.IsShader && o.Kind == GlObjectKind.Program && o.Handle == handle && o.Owner == s)
                return o.Wrapper;
        }
        return JSValueMakeNull(context);
    }

    private IntPtr WebGlValueToJs(IntPtr ctx, GlValue value)
    {
        switch (value.Kind)
        {
            case GlValueKind.Bool: return JSValueMakeBoolean(ctx, value.Int != 0);
            case GlValueKind.Int: return JSValueMakeNumber(ctx, value.Int);
            case GlValueKind.UInt: return JSValueMakeNumber(ctx, (double)(uint)value.Int);
            case GlValueKind.Float: return JSValueMakeNumber(ctx, value.Float);
            case GlValueKind.String: return MakeString(ctx, value.Text);
            case GlValueKind.BoolArray:
            {
                var items = value.Bools ?? [];
                var refs = new IntPtr[items.Length];
                for (var i = 0; i < items.Length; i++) refs[i] = JSValueMakeBoolean(ctx, items[i]);
                return MakeArray(refs);
            }
            case GlValueKind.IntArray:
            {
                var items = value.Ints ?? [];
                var refs = new IntPtr[items.Length];
                for (var i = 0; i < items.Length; i++) refs[i] = JSValueMakeNumber(ctx, items[i]);
                return MakeArray(refs);
            }
            case GlValueKind.UIntArray:
            {
                var items = value.UInts ?? [];
                var refs = new IntPtr[items.Length];
                for (var i = 0; i < items.Length; i++) refs[i] = JSValueMakeNumber(ctx, (double)items[i]);
                return MakeArray(refs);
            }
            default:
            {
                var items = value.Floats ?? [];
                var refs = new IntPtr[items.Length];
                for (var i = 0; i < items.Length; i++) refs[i] = JSValueMakeNumber(ctx, items[i]);
                return MakeArray(refs);
            }
        }
    }

    private IntPtr WebGlGetParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var pname = WebGlInt(ctx, args, 0);
        switch (pname)
        {
            case 0x9240: return JSValueMakeBoolean(ctx, s.FlipY);
            case 0x9241: return JSValueMakeBoolean(ctx, s.PremultiplyAlpha);
            case 0x9243: return JSValueMakeNumber(ctx, s.UnpackColorspace);
            case 0x0CF5: return JSValueMakeNumber(ctx, s.UnpackAlignment);
            case 0x0D05: return JSValueMakeNumber(ctx, s.PackAlignment);
            case 0x0CF2 or 0x806E or 0x0CF4 or 0x0CF3 or 0x806D or 0x0D02 or 0x0D04 or 0x0D03:
            {
                // The stride pnames are WebGL2-only; v1 falls through
                // to INVALID_ENUM like an unknown pname.
                if (!s.IsWebGL2) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
                return JSValueMakeNumber(ctx, pname switch
                {
                    0x0CF2 => s.UnpackRowLength,
                    0x806E => s.UnpackImageHeight,
                    0x0CF4 => s.UnpackSkipPixels,
                    0x0CF3 => s.UnpackSkipRows,
                    0x806D => s.UnpackSkipImages,
                    0x0D02 => s.PackRowLength,
                    0x0D04 => s.PackSkipPixels,
                    _ => s.PackSkipRows,
                });
            }
        }
        // MAX_COLOR_ATTACHMENTS and MAX_DRAW_BUFFERS answer through
        // the draw-buffers extension in 1.0; they are core in 2.0.
        if (!s.IsWebGL2 && !s.Extensions.ContainsKey("WEBGL_draw_buffers") && pname is (0x8CDF or 0x8824))
        { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        // The EXTENSIONS string is removed from both versions; pages
        // enumerate through getSupportedExtensions instead.
        if (pname == 0x1F03) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        // MAX_CLIENT_WAIT_TIMEOUT_WEBGL is a 2.0 pname; 1.0 has no
        // extension that carries it.
        if (!s.IsWebGL2 && pname == 0x9247) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        // The vendored D3D-backed ANGLE refuses 0x9247 through both
        // the 64-bit and 32-bit query entry points (INVALID_ENUM, no
        // write; observed 2026-12-12), while Chrome answers number 0
        // with NO_ERROR (SwiftShader oracle, same date) and the spec
        // initial value is 0. Normalize in the managed pre-pass.
        if (s.IsWebGL2 && pname == 0x9247) return JSValueMakeNumber(ctx, 0);
        if (TryBindingKind(pname, out var kind))
        {
            var bound = gl.GetParameter(s.BridgeContextId, pname);
            if (bound is null) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
            return WebGlBindingWrapper(s, kind, bound.Int);
        }
        if (pname == 0x8B8D)
        {
            var current = gl.GetParameter(s.BridgeContextId, pname);
            if (current is null) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
            return WebGlProgramWrapper(s, current.Int);
        }
        var value = gl.GetParameter(s.BridgeContextId, pname);
        if (value is null) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        return WebGlValueToJs(ctx, value);
    }

    private IntPtr WebGlGetError(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNumber(ctx, 0);
        // The lost flag answers CONTEXT_LOST_WEBGL once per loss,
        // then NO_ERROR until restore; later errors are suppressed.
        if (s.ContextLost)
        {
            if (!s.LossErrorPending) return JSValueMakeNumber(ctx, 0);
            s.LossErrorPending = false;
            return JSValueMakeNumber(ctx, 0x9242);
        }
        if (s.Error != 0)
        {
            var raised = s.Error;
            s.Error = 0;
            return JSValueMakeNumber(ctx, raised);
        }
        return JSValueMakeNumber(ctx, gl.GetError(s.BridgeContextId));
    }

    private IntPtr WebGlEnable(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var cap = WebGlInt(ctx, args, 0);
        if (!IsEnableCap(s, cap)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.SetEnabled(s.BridgeContextId, cap, true);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDisable(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var cap = WebGlInt(ctx, args, 0);
        if (!IsEnableCap(s, cap)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.SetEnabled(s.BridgeContextId, cap, false);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlIsEnabled(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeBoolean(ctx, false);
        var cap = WebGlInt(ctx, args, 0);
        if (!IsEnableCap(s, cap)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeBoolean(ctx, false); }
        return JSValueMakeBoolean(ctx, gl.IsEnabled(s.BridgeContextId, cap));
    }

    private IntPtr WebGlBlendColor(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.BlendColor(s.BridgeContextId, (float)WebGlNum(ctx, args, 0), (float)WebGlNum(ctx, args, 1), (float)WebGlNum(ctx, args, 2), (float)WebGlNum(ctx, args, 3));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBlendEquation(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var mode = WebGlInt(ctx, args, 0);
        if (!WebGlBlendEquationOk(s, mode)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.BlendEquation(s.BridgeContextId, mode);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBlendEquationSeparate(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var rgb = WebGlInt(ctx, args, 0);
        var alpha = WebGlInt(ctx, args, 1);
        if (!WebGlBlendEquationOk(s, rgb) || !WebGlBlendEquationOk(s, alpha)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.BlendEquationSeparate(s.BridgeContextId, rgb, alpha);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBlendFunc(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var sf = WebGlInt(ctx, args, 0);
        var df = WebGlInt(ctx, args, 1);
        if (!IsBlendFactor(sf) || !IsBlendFactor(df)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.BlendFunc(s.BridgeContextId, sf, df);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBlendFuncSeparate(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var srcRgb = WebGlInt(ctx, args, 0);
        var dstRgb = WebGlInt(ctx, args, 1);
        var srcAlpha = WebGlInt(ctx, args, 2);
        var dstAlpha = WebGlInt(ctx, args, 3);
        if (!IsBlendFactor(srcRgb) || !IsBlendFactor(dstRgb) || !IsBlendFactor(srcAlpha) || !IsBlendFactor(dstAlpha)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.BlendFuncSeparate(s.BridgeContextId, srcRgb, dstRgb, srcAlpha, dstAlpha);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlClearColor(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.ClearColor(s.BridgeContextId, (float)WebGlNum(ctx, args, 0), (float)WebGlNum(ctx, args, 1), (float)WebGlNum(ctx, args, 2), (float)WebGlNum(ctx, args, 3));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlClearDepth(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.ClearDepth(s.BridgeContextId, (float)WebGlNum(ctx, args, 0, 1));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlClearStencil(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.ClearStencil(s.BridgeContextId, WebGlInt(ctx, args, 0));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlClear(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var mask = WebGlInt(ctx, args, 0);
        if ((mask & ~0x4500) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.Clear(s.BridgeContextId, mask);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlColorMask(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.ColorMask(s.BridgeContextId, WebGlBool(ctx, args, 0), WebGlBool(ctx, args, 1), WebGlBool(ctx, args, 2), WebGlBool(ctx, args, 3));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDepthMask(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.DepthMask(s.BridgeContextId, args.Length > 0 && JSValueToBoolean(ctx, args[0]));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDepthFunc(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var func = WebGlInt(ctx, args, 0);
        if (!IsCompareFunc(func)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.DepthFunc(s.BridgeContextId, func);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDepthRange(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.DepthRange(s.BridgeContextId, (float)WebGlNum(ctx, args, 0), (float)WebGlNum(ctx, args, 1, 1));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlStencilFunc(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var func = WebGlInt(ctx, args, 0);
        if (!IsCompareFunc(func)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.StencilFunc(s.BridgeContextId, func, WebGlInt(ctx, args, 1), unchecked((int)WebGlUint(ctx, args, 2)));
        return JSValueMakeUndefined(ctx);
    }

    private static uint WebGlUint(IntPtr ctx, IntPtr[] args, int index)
        => args.Length > index ? unchecked((uint)ToInt32(JSValueToNumber(ctx, args[index], out _))) : 0;

    private IntPtr WebGlStencilFuncSeparate(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var face = WebGlInt(ctx, args, 0);
        var func = WebGlInt(ctx, args, 1);
        if (!IsFace(face) || !IsCompareFunc(func)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.StencilFuncSeparate(s.BridgeContextId, face, func, WebGlInt(ctx, args, 2), unchecked((int)WebGlUint(ctx, args, 3)));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlStencilMask(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.StencilMask(s.BridgeContextId, unchecked((int)WebGlUint(ctx, args, 0, 0xFFFFFFFF)));
        return JSValueMakeUndefined(ctx);
    }

    private static uint WebGlUint(IntPtr ctx, IntPtr[] args, int index, uint fallback)
        => args.Length > index ? unchecked((uint)ToInt32(JSValueToNumber(ctx, args[index], out _))) : fallback;

    private IntPtr WebGlStencilMaskSeparate(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var face = WebGlInt(ctx, args, 0);
        if (!IsFace(face)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.StencilMaskSeparate(s.BridgeContextId, face, unchecked((int)WebGlUint(ctx, args, 1, 0xFFFFFFFF)));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlStencilOp(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var fail = WebGlInt(ctx, args, 0);
        var zfail = WebGlInt(ctx, args, 1);
        var zpass = WebGlInt(ctx, args, 2);
        if (!IsStencilOp(fail) || !IsStencilOp(zfail) || !IsStencilOp(zpass)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.StencilOp(s.BridgeContextId, fail, zfail, zpass);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlStencilOpSeparate(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var face = WebGlInt(ctx, args, 0);
        var fail = WebGlInt(ctx, args, 1);
        var zfail = WebGlInt(ctx, args, 2);
        var zpass = WebGlInt(ctx, args, 3);
        if (!IsFace(face) || !IsStencilOp(fail) || !IsStencilOp(zfail) || !IsStencilOp(zpass)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.StencilOpSeparate(s.BridgeContextId, face, fail, zfail, zpass);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCullFace(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var mode = WebGlInt(ctx, args, 0);
        if (mode is not (0x0404 or 0x0405 or 0x0408)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.CullFace(s.BridgeContextId, mode);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlFrontFace(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var mode = WebGlInt(ctx, args, 0);
        if (mode is not (0x0900 or 0x0901)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.FrontFace(s.BridgeContextId, mode);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlLineWidth(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var width = WebGlNum(ctx, args, 0, 1);
        if (!(width > 0)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.LineWidth(s.BridgeContextId, (float)width);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlPolygonOffset(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.PolygonOffset(s.BridgeContextId, (float)WebGlNum(ctx, args, 0), (float)WebGlNum(ctx, args, 1));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlSampleCoverage(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.SampleCoverage(s.BridgeContextId, (float)WebGlNum(ctx, args, 0, 1), WebGlBool(ctx, args, 1));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlHint(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var target = WebGlInt(ctx, args, 0);
        var mode = WebGlInt(ctx, args, 1);
        if (!IsHintTarget(target) || !IsHintMode(mode)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.Hint(s.BridgeContextId, target, mode);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlPixelStorei(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s) return JSValueMakeUndefined(ctx);
        var pname = WebGlInt(ctx, args, 0);
        switch (pname)
        {
            case 0x9240: s.FlipY = WebGlBool(ctx, args, 1); return JSValueMakeUndefined(ctx);
            case 0x9241: s.PremultiplyAlpha = WebGlBool(ctx, args, 1); return JSValueMakeUndefined(ctx);
            case 0x9243:
            {
                var colorspace = WebGlInt(ctx, args, 1);
                if (colorspace is not (0 or 0x9244)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
                s.UnpackColorspace = unchecked((uint)colorspace);
                return JSValueMakeUndefined(ctx);
            }
            case 0x0CF5:
            case 0x0D05:
            {
                var alignment = WebGlInt(ctx, args, 1);
                if (alignment is not (1 or 2 or 4 or 8)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
                if (pname == 0x0CF5) s.UnpackAlignment = alignment;
                else s.PackAlignment = alignment;
                return JSValueMakeUndefined(ctx);
            }
            case 0x0CF2 or 0x806E or 0x0CF4 or 0x0CF3 or 0x806D or 0x0D02 or 0x0D04 or 0x0D03:
            {
                // Row length, image height and skip counts are
                // WebGL2-only; PACK_SKIP_IMAGES has no 2D read and
                // stays INVALID_ENUM even there.
                if (!s.IsWebGL2) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
                var stride = WebGlInt(ctx, args, 1);
                if (stride < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
                switch (pname)
                {
                    case 0x0CF2: s.UnpackRowLength = stride; break;
                    case 0x806E: s.UnpackImageHeight = stride; break;
                    case 0x0CF4: s.UnpackSkipPixels = stride; break;
                    case 0x0CF3: s.UnpackSkipRows = stride; break;
                    case 0x806D: s.UnpackSkipImages = stride; break;
                    case 0x0D02: s.PackRowLength = stride; break;
                    case 0x0D04: s.PackSkipPixels = stride; break;
                    default: s.PackSkipRows = stride; break;
                }
                return JSValueMakeUndefined(ctx);
            }
            default: WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx);
        }
    }

    private IntPtr WebGlScissor(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null)
            gl.Scissor(s.BridgeContextId, WebGlInt(ctx, args, 0), WebGlInt(ctx, args, 1), WebGlInt(ctx, args, 2), WebGlInt(ctx, args, 3));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlViewport(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var width = WebGlInt(ctx, args, 2);
        var height = WebGlInt(ctx, args, 3);
        if (width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.Viewport(s.BridgeContextId, WebGlInt(ctx, args, 0), WebGlInt(ctx, args, 1), width, height);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlFinish(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null) gl.Finish(s.BridgeContextId);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlFlush(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is WebGlState s && gl is not null) gl.Flush(s.BridgeContextId);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCreate(IntPtr ctx, HostFunction host, GlObjectKind kind)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var handle = gl.CreateObject(s.BridgeContextId, kind);
        if (handle == 0) return JSValueMakeNull(ctx);
        return WrapWebGlObject(s, kind, handle);
    }

    private IntPtr WebGlDelete(IntPtr ctx, HostFunction host, IntPtr[] args, GlObjectKind kind, bool shader, string name)
    {
        if (host.State is WebGlState s && gl is not null && args.Length > 0)
        {
            var arg = args[0];
            if (!JSValueIsNull(ctx, arg) && !JSValueIsUndefined(ctx, arg))
            {
                if (!JSValueIsObject(ctx, arg) || WebGlObjectStateOf(arg) is not { } target
                    || target.IsShader != shader || (!shader && target.Kind != kind) || target.Owner != s)
                {
                    host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", name + ": argument is not a live object of the expected type.");
                    return JSValueMakeUndefined(ctx);
                }
                if (!target.Deleted)
                {
                    if (shader) gl.DeleteShader(s.BridgeContextId, target.Handle);
                    else gl.DeleteObject(s.BridgeContextId, kind, target.Handle);
                    target.Deleted = true;
                    // Locations die with their program: drop the
                    // cache so stale wrappers stop resolving.
                    if (!shader && kind == GlObjectKind.Program) WebGlPurgeProgramLocations(s, target.Handle);
                }
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlIs(IntPtr ctx, HostFunction host, IntPtr[] args, GlObjectKind kind, bool shader)
    {
        if (host.State is WebGlState s && gl is not null && args.Length > 0 && JSValueIsObject(ctx, args[0])
            && WebGlObjectStateOf(args[0]) is { } target && target.IsShader == shader
            && (shader || target.Kind == kind) && target.Owner == s && !target.Deleted)
        {
            var live = shader ? gl.IsShader(s.BridgeContextId, target.Handle) : gl.IsObject(s.BridgeContextId, kind, target.Handle);
            return JSValueMakeBoolean(ctx, live);
        }
        return JSValueMakeBoolean(ctx, false);
    }

    private IntPtr WebGlCreateBuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlCreate(ctx, host, GlObjectKind.Buffer);
    private IntPtr WebGlDeleteBuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlDelete(ctx, host, args, GlObjectKind.Buffer, false, "deleteBuffer");
    private IntPtr WebGlIsBuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlIs(ctx, host, args, GlObjectKind.Buffer, false);
    private IntPtr WebGlCreateFramebuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlCreate(ctx, host, GlObjectKind.Framebuffer);
    private IntPtr WebGlDeleteFramebuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlDelete(ctx, host, args, GlObjectKind.Framebuffer, false, "deleteFramebuffer");
    private IntPtr WebGlIsFramebuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlIs(ctx, host, args, GlObjectKind.Framebuffer, false);
    private IntPtr WebGlCreateRenderbuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlCreate(ctx, host, GlObjectKind.Renderbuffer);
    private IntPtr WebGlDeleteRenderbuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlDelete(ctx, host, args, GlObjectKind.Renderbuffer, false, "deleteRenderbuffer");
    private IntPtr WebGlIsRenderbuffer(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlIs(ctx, host, args, GlObjectKind.Renderbuffer, false);
    private IntPtr WebGlCreateTexture(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlCreate(ctx, host, GlObjectKind.Texture);
    private IntPtr WebGlDeleteTexture(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlDelete(ctx, host, args, GlObjectKind.Texture, false, "deleteTexture");
    private IntPtr WebGlIsTexture(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlIs(ctx, host, args, GlObjectKind.Texture, false);
    private IntPtr WebGlCreateProgram(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlCreate(ctx, host, GlObjectKind.Program);
    private IntPtr WebGlDeleteProgram(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlDelete(ctx, host, args, GlObjectKind.Program, false, "deleteProgram");
    private IntPtr WebGlIsProgram(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlIs(ctx, host, args, GlObjectKind.Program, false);

    private IntPtr WebGlCreateShader(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var type = WebGlInt(ctx, args, 0);
        if (type is not (0x8B30 or 0x8B31)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var handle = gl.CreateShader(s.BridgeContextId, type);
        if (handle == 0) return JSValueMakeNull(ctx);
        return WrapWebGlShader(s, handle, type);
    }

    private IntPtr WebGlDeleteShader(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlDelete(ctx, host, args, GlObjectKind.Buffer, true, "deleteShader");
    private IntPtr WebGlIsShader(IntPtr ctx, HostFunction host, IntPtr[] args) => WebGlIs(ctx, host, args, GlObjectKind.Buffer, true);

    private const int WebGlInvalidOperation = 0x0502;

    private bool WebGlBoundBuffer(WebGlState s, int target)
    {
        return WebGlBoundBufferObject(s, target) is not null;
    }

    private static int WebGlBufferBindingPname(int target) => target switch
    {
        0x8892 => 0x8894,
        0x8893 => 0x8895,
        0x8F36 => 0x8F36,
        0x8F37 => 0x8F37,
        0x88EB => 0x88ED,
        0x88EC => 0x88EF,
        0x8C8E => 0x8C8F,
        0x8A11 => 0x8A28,
        _ => 0,
    };

    private static bool WebGlBufferTarget(WebGlState s, int target)
        => target is 0x8892 or 0x8893
            || (s.IsWebGL2 && target is 0x8C8E or 0x8A11 or 0x8F36 or 0x8F37 or 0x88EB or 0x88EC);

    private WebGlObjectState? WebGlBoundBufferObject(WebGlState s, int target)
    {
        if (gl is null) return null;
        var binding = WebGlBufferBindingPname(target);
        if (binding == 0) return null;
        var bound = gl.GetParameter(s.BridgeContextId, binding);
        if (bound is null || bound.Int == 0) return null;
        var handle = unchecked((int)bound.Int);
        foreach (var o in s.Objects)
        {
            if (!o.IsShader && o.Kind == GlObjectKind.Buffer && o.Handle == handle && o.Owner == s)
                return o;
        }
        return null;
    }

    private static bool WebGlAttribIndex(WebGlState s, int index)
    {
        if (index < 0 || index >= s.MaxVertexAttribs) { WebGlError(s, WebGlInvalidValue); return false; }
        return true;
    }

    private IntPtr WebGlBindBuffer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindBuffer requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!WebGlBufferTarget(s, target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var arg = args[1];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.BindBuffer(s.BridgeContextId, target, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!JSValueIsObject(ctx, arg) || WebGlObjectStateOf(arg) is not { } buffer
            || buffer.IsShader || buffer.Kind != GlObjectKind.Buffer || buffer.Owner != s)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindBuffer: argument is not a WebGLBuffer from this context.");
            return JSValueMakeUndefined(ctx);
        }
        // Binding a deleted buffer is an INVALID_OPERATION with the
        // binding unchanged (named judgment: verified against the
        // conformance suite in the gates phase).
        if (buffer.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BindBuffer(s.BridgeContextId, target, buffer.Handle);
        return JSValueMakeUndefined(ctx);
    }

    // Element size of a typed-array kind for the offset forms.
    // DataView-shaped views slice in byte units.
    private static int WebGlViewElemSize(int kind) => kind switch
    {
        0 or 3 or 4 => 1,
        1 or 5 => 2,
        2 or 6 or 7 => 4,
        8 or 11 or 12 => 8,
        _ => 1,
    };

    // WebIDL unsigned-long conversion for src/dst offsets: NaN and
    // infinities become 0, negatives and huge values wrap mod 2^32.
    private static long WebGlUintArg(IntPtr ctx, IntPtr[] args, int index)
        => ToUint32Long(WebGlNum(ctx, args, index));

    // Raw-byte slice of an ArrayBufferView for the (srcData,
    // srcOffset, length) forms. length < 0 means "to the end".
    // Null with typeError set means the argument is not a view;
    // null without it means the range exceeds the view.
    private static byte[]? WebGlSliceBytes(IntPtr ctx, IntPtr value, long srcOffsetElems, long lengthElems, out bool typeError)
    {
        typeError = false;
        if (!JSValueIsObject(ctx, value)) { typeError = true; return null; }
        var kind = JSValueGetTypedArrayType(ctx, value);
        if (kind == 9) { typeError = true; return null; }
        var bytes = BytesFromBufferSource(ctx, value);
        if (bytes is null) { typeError = true; return null; }
        var size = WebGlViewElemSize(kind);
        var start = srcOffsetElems * size;
        var count = lengthElems < 0 ? bytes.Length - start : lengthElems * size;
        if (start < 0 || count < 0 || start + count > bytes.Length) return null;
        var slice = new byte[count];
        Buffer.BlockCopy(bytes, (int)start, slice, 0, (int)count);
        return slice;
    }

    // Decoded-number slice of a numeric typed view or a sequence for
    // the uniform and attrib offset forms. BigInt views and
    // ArrayBuffers are not numeric sources. Same null contract as
    // WebGlSliceBytes.
    private static double[]? WebGlSliceNumbers(IntPtr ctx, IntPtr value, long srcOffsetElems, long lengthElems, out bool typeError)
    {
        typeError = false;
        if (!JSValueIsObject(ctx, value)) { typeError = true; return null; }
        var kind = JSValueGetTypedArrayType(ctx, value);
        if (kind is >= 0 and <= 8)
        {
            var bytes = BytesFromBufferSource(ctx, value);
            if (bytes is null) { typeError = true; return null; }
            var size = WebGlViewElemSize(kind);
            var elements = bytes.Length / size;
            if (srcOffsetElems < 0 || srcOffsetElems > elements) return null;
            var available = elements - srcOffsetElems;
            var want = lengthElems < 0 ? available : lengthElems;
            if (want < 0 || want > available) return null;
            var values = new double[want];
            for (long i = 0; i < want; i++)
            {
                var at = (int)((srcOffsetElems + i) * size);
                values[i] = kind switch
                {
                    0 => (sbyte)bytes[at],
                    1 => BitConverter.ToInt16(bytes, at),
                    2 => BitConverter.ToInt32(bytes, at),
                    3 or 4 => bytes[at],
                    5 => BitConverter.ToUInt16(bytes, at),
                    6 => BitConverter.ToUInt32(bytes, at),
                    7 => BitConverter.ToSingle(bytes, at),
                    _ => BitConverter.ToDouble(bytes, at),
                };
            }
            return values;
        }
        if (kind is 9 or 11 or 12) { typeError = true; return null; }
        var lengthProp = GetNamedProp(ctx, value, "length");
        var length = lengthProp == IntPtr.Zero ? -1 : (int)JSValueToNumber(ctx, lengthProp, out _);
        if (length < 0) { typeError = true; return null; }
        if (srcOffsetElems < 0 || srcOffsetElems > length) return null;
        var have = length - srcOffsetElems;
        var take = lengthElems < 0 ? have : lengthElems;
        if (take < 0 || take > have) return null;
        var items = new double[take];
        for (long i = 0; i < take; i++)
            items[i] = JSValueToNumber(ctx, JSObjectGetPropertyAtIndex(ctx, value, (uint)(srcOffsetElems + i), out _), out _);
        return items;
    }

    private IntPtr WebGlBufferData(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bufferData requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!WebGlBufferTarget(s, target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (!WebGlBoundBuffer(s, target)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var usage = WebGlInt(ctx, args, 2);
        if (usage is not (0x88E0 or 0x88E4 or 0x88E8)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var src = args[1];
        if (JSValueIsNumber(ctx, src))
        {
            var size = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(size) || size < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            gl.BufferData(s.BridgeContextId, target, null, unchecked((long)size), usage);
            if (WebGlBoundBufferObject(s, target) is { } sized) sized.BufSize = unchecked((long)size);
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNull(ctx, src))
        {
            gl.BufferData(s.BridgeContextId, target, null, 0, usage);
            if (WebGlBoundBufferObject(s, target) is { } zeroed) zeroed.BufSize = 0;
            return JSValueMakeUndefined(ctx);
        }
        byte[]? bytes;
        if (args.Length > 3 && s.IsWebGL2 && JSValueIsObject(ctx, src))
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 3), args.Length > 4 ? WebGlUintArg(ctx, args, 4) : -1, out var sliceError);
            if (sliceError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bufferData: data must be a number, ArrayBuffer, or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bufferData: data must be a number, ArrayBuffer, or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        gl.BufferData(s.BridgeContextId, target, bytes, bytes.Length, usage);
        if (WebGlBoundBufferObject(s, target) is { } filled) filled.BufSize = bytes.Length;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBufferSubData(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bufferSubData requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!WebGlBufferTarget(s, target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (!WebGlBoundBuffer(s, target)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var offset = JSValueToNumber(ctx, args[1], out _);
        if (!double.IsFinite(offset) || offset < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 3 && s.IsWebGL2 && JSValueIsObject(ctx, args[2]))
        {
            bytes = WebGlSliceBytes(ctx, args[2], WebGlUintArg(ctx, args, 3), args.Length > 4 ? WebGlUintArg(ctx, args, 4) : -1, out var sliceError);
            if (sliceError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bufferSubData: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, args[2]);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bufferSubData: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        var size = gl.GetBufferParameter(s.BridgeContextId, target, 0x8764);
        if (offset + bytes.Length > size) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.BufferSubData(s.BridgeContextId, target, unchecked((long)offset), bytes);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetBufferParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var target = WebGlInt(ctx, args, 0);
        if (!WebGlBufferTarget(s, target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        if (pname is not (0x8764 or 0x8765)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (!WebGlBoundBuffer(s, target)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        return JSValueMakeNumber(ctx, gl.GetBufferParameter(s.BridgeContextId, target, pname));
    }

    private IntPtr WebGlEnableVertexAttribArray(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var index = WebGlInt(ctx, args, 0);
        if (!WebGlAttribIndex(s, index)) return JSValueMakeUndefined(ctx);
        gl.EnableVertexAttribArray(s.BridgeContextId, index);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDisableVertexAttribArray(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var index = WebGlInt(ctx, args, 0);
        if (!WebGlAttribIndex(s, index)) return JSValueMakeUndefined(ctx);
        gl.DisableVertexAttribArray(s.BridgeContextId, index);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlVertexAttribPointer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var index = WebGlInt(ctx, args, 0);
        if (!WebGlAttribIndex(s, index)) return JSValueMakeUndefined(ctx);
        var size = WebGlInt(ctx, args, 1);
        if (size is not (1 or 2 or 3 or 4)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var type = WebGlInt(ctx, args, 2);
        if (type is not (0x1400 or 0x1401 or 0x1402 or 0x1403 or 0x1406)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var stride = WebGlInt(ctx, args, 4);
        var offset = WebGlNum(ctx, args, 5);
        // Stride/offset caps beyond negativity (the 255 rule) stay a
        // named verification item for the gates phase; ANGLE enforces
        // its own limits and surfaces them through getError.
        if (stride < 0 || !double.IsFinite(offset) || offset < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (!WebGlBoundBuffer(s, 0x8892)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.VertexAttribPointer(s.BridgeContextId, index, size, type, WebGlBool(ctx, args, 3), stride, unchecked((long)offset));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlVertexAttrib(IntPtr ctx, HostFunction host, IntPtr[] args, int count)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var index = WebGlInt(ctx, args, 0);
        if (!WebGlAttribIndex(s, index)) return JSValueMakeUndefined(ctx);
        gl.VertexAttrib(s.BridgeContextId, index,
            (float)WebGlNum(ctx, args, 1), (float)WebGlNum(ctx, args, 2),
            (float)WebGlNum(ctx, args, 3), (float)WebGlNum(ctx, args, 4), count);
        return JSValueMakeUndefined(ctx);
    }

    // Reads count floats from a Float32Array (JSTypedArrayType 7, the
    // C-API order Int8..Float64 confirmed by the Uint8/Uint8Clamped
    // ids the image code already relies on) or from a plain sequence
    // via indexed reads. Other typed views are a TypeError; short
    // inputs are an INVALID_VALUE at the caller.
    private static float[]? WebGlNumbers(IntPtr ctx, IntPtr arg, int count, int typedKind, out bool typeError)
    {
        typeError = false;
        if (!JSValueIsObject(ctx, arg)) { typeError = true; return null; }
        var kind = JSValueGetTypedArrayType(ctx, arg);
        if (kind == typedKind)
        {
            var bytes = BytesFromBufferSource(ctx, arg);
            if (bytes is null || bytes.Length < 4 * count) return null;
            var values = new float[count];
            for (var i = 0; i < count; i++) values[i] = System.BitConverter.ToSingle(bytes, 4 * i);
            return values;
        }
        if (kind is >= 0 and <= 9 or 11 or 12) { typeError = true; return null; }
        var lengthProp = GetNamedProp(ctx, arg, "length");
        var length = lengthProp == IntPtr.Zero ? 0 : (int)JSValueToNumber(ctx, lengthProp, out _);
        if (length < count) return null;
        var seq = new float[count];
        for (var i = 0; i < count; i++) seq[i] = (float)JSValueToNumber(ctx, JSObjectGetPropertyAtIndex(ctx, arg, (uint)i, out _), out _);
        return seq;
    }

    private IntPtr WebGlVertexAttribV(IntPtr ctx, HostFunction host, IntPtr[] args, int count)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var index = WebGlInt(ctx, args, 0);
        if (!WebGlAttribIndex(s, index)) return JSValueMakeUndefined(ctx);
        if (args.Length <= 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "vertexAttrib: values are required.");
            return JSValueMakeUndefined(ctx);
        }
        var values = WebGlNumbers(ctx, args[1], count, 7, out var typeError);
        if (values is null)
        {
            // Short inputs are an INVALID_VALUE (named judgment for
            // the gates phase); wrong types are a TypeError.
            if (typeError)
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "vertexAttrib: values must be a Float32Array or a sequence of numbers.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        gl.VertexAttribV(s.BridgeContextId, index, values);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetVertexAttrib(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var index = WebGlInt(ctx, args, 0);
        if (index < 0 || index >= s.MaxVertexAttribs) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        var value = gl.GetVertexAttrib(s.BridgeContextId, index, pname);
        if (value is null) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (pname == 0x889F)
        {
            var handle = unchecked((int)value.Int);
            if (handle == 0) return JSValueMakeNull(ctx);
            foreach (var o in s.Objects)
            {
                if (!o.IsShader && o.Kind == GlObjectKind.Buffer && o.Handle == handle && o.Owner == s)
                    return o.Wrapper;
            }
            return JSValueMakeNull(ctx);
        }
        return WebGlValueToJs(ctx, value);
    }

    private IntPtr WebGlGetVertexAttribOffset(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var index = WebGlInt(ctx, args, 0);
        if (index < 0 || index >= s.MaxVertexAttribs) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        if (WebGlInt(ctx, args, 1) != 0x8645) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var value = gl.GetVertexAttrib(s.BridgeContextId, index, 0x8645);
        if (value is null) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        return JSValueMakeNumber(ctx, value.Int);
    }

    private int WebGlBound(WebGlState s, int bindingPname)
    {
        if (gl is null) return 0;
        var bound = gl.GetParameter(s.BridgeContextId, bindingPname);
        return bound is null ? 0 : unchecked((int)bound.Int);
    }

    // Validates a non-null object argument; stages a TypeError when it
    // is not a live object of the expected kind from this context.
    private bool WebGlRequireObject(IntPtr ctx, HostFunction host, IntPtr arg, WebGlState s, GlObjectKind kind, bool shader, string name)
    {
        if (!JSValueIsObject(ctx, arg) || WebGlObjectStateOf(arg) is not { } found
            || found.IsShader != shader || (!shader && found.Kind != kind) || found.Owner != s)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", name + ": argument is not a live object of the expected type.");
            return false;
        }
        return true;
    }

    private IntPtr WebGlBindFramebuffer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindFramebuffer requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target != 0x8D40) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var arg = args[1];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.BindFramebuffer(s.BridgeContextId, target, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.Framebuffer, false, "bindFramebuffer")) return JSValueMakeUndefined(ctx);
        var found = WebGlObjectStateOf(arg)!;
        if (found.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BindFramebuffer(s.BridgeContextId, target, found.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCheckFramebufferStatus(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNumber(ctx, 0);
        if (WebGlInt(ctx, args, 0) != 0x8D40) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNumber(ctx, 0); }
        return JSValueMakeNumber(ctx, gl.CheckFramebufferStatus(s.BridgeContextId, 0x8D40));
    }

    private static bool IsFramebufferAttachment(int attachment)
        => attachment is 0x8CE0 or 0x8D00 or 0x8D20 or 0x821A;

    private static bool IsTextureTarget(int target)
        => target is 0x0DE1 or (>= 0x8515 and <= 0x851A);

    private IntPtr WebGlFramebufferTexture2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 5)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "framebufferTexture2D requires 5 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target != 0x8D40) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var attachment = WebGlInt(ctx, args, 1);
        WebGlColorAttachment(s, attachment, out _, out var attachInvalid, out var attachOutOfRange);
        if (attachInvalid) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (attachOutOfRange) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var textarget = WebGlInt(ctx, args, 2);
        if (!IsTextureTarget(textarget)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 4);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBound(s, 0x8CA6) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var arg = args[3];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.FramebufferTexture2D(s.BridgeContextId, target, attachment, textarget, 0, level);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.Texture, false, "framebufferTexture2D")) return JSValueMakeUndefined(ctx);
        var tex = WebGlObjectStateOf(arg)!;
        if (tex.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.FramebufferTexture2D(s.BridgeContextId, target, attachment, textarget, tex.Handle, level);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlFramebufferRenderbuffer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 4)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "framebufferRenderbuffer requires 4 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target != 0x8D40) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var attachment = WebGlInt(ctx, args, 1);
        WebGlColorAttachment(s, attachment, out _, out var rbAttachInvalid, out var rbAttachOutOfRange);
        if (rbAttachInvalid) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (rbAttachOutOfRange) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 2) != 0x8D41) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlBound(s, 0x8CA6) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var arg = args[3];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.FramebufferRenderbuffer(s.BridgeContextId, target, attachment, 0x8D41, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.Renderbuffer, false, "framebufferRenderbuffer")) return JSValueMakeUndefined(ctx);
        var rb = WebGlObjectStateOf(arg)!;
        if (rb.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.FramebufferRenderbuffer(s.BridgeContextId, target, attachment, 0x8D41, rb.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetFramebufferAttachmentParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getFramebufferAttachmentParameter requires 3 arguments.");
            return JSValueMakeNull(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target != 0x8D40) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var attachment = WebGlInt(ctx, args, 1);
        WebGlColorAttachment(s, attachment, out _, out var paramAttachInvalid, out var paramAttachOutOfRange);
        if (paramAttachInvalid) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (paramAttachOutOfRange) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 2);
        if (pname is not (>= 0x8CD0 and <= 0x8CD3)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (WebGlBound(s, 0x8CA6) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        if (pname == 0x8CD1)
        {
            var type = gl.GetFramebufferAttachmentParameter(s.BridgeContextId, target, attachment, 0x8CD0);
            var name = gl.GetFramebufferAttachmentParameter(s.BridgeContextId, target, attachment, 0x8CD1);
            if (type == 0x1702) return WebGlBindingWrapper(s, GlObjectKind.Texture, name);
            if (type == 0x8D41) return WebGlBindingWrapper(s, GlObjectKind.Renderbuffer, name);
            return JSValueMakeNull(ctx);
        }
        return JSValueMakeNumber(ctx, gl.GetFramebufferAttachmentParameter(s.BridgeContextId, target, attachment, pname));
    }

    private IntPtr WebGlBindRenderbuffer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindRenderbuffer requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target != 0x8D41) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var arg = args[1];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.BindRenderbuffer(s.BridgeContextId, target, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.Renderbuffer, false, "bindRenderbuffer")) return JSValueMakeUndefined(ctx);
        var found = WebGlObjectStateOf(arg)!;
        if (found.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BindRenderbuffer(s.BridgeContextId, target, found.Handle);
        return JSValueMakeUndefined(ctx);
    }

    // DEPTH_STENCIL is a core 1.0 renderbuffer format; it stays
    // out of the texture upload path, where 1.0 never allows it.
    private static bool IsRenderbufferFormat(int format)
        => format is 0x8056 or 0x8057 or 0x8D62 or 0x81A5 or 0x8D48 or 0x84F9;

    private IntPtr WebGlRenderbufferStorage(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 4)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "renderbufferStorage requires 4 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target != 0x8D41) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var format = WebGlInt(ctx, args, 1);
        if (!IsRenderbufferFormat(format)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 2);
        var height = WebGlInt(ctx, args, 3);
        if (width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBound(s, 0x8CA7) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.RenderbufferStorage(s.BridgeContextId, target, format, width, height);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetRenderbufferParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getRenderbufferParameter requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target != 0x8D41) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        if (pname is not (0x8D42 or 0x8D43 or 0x8D44 or (>= 0x8D50 and <= 0x8D55))) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (WebGlBound(s, 0x8CA7) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        return JSValueMakeNumber(ctx, gl.GetRenderbufferParameter(s.BridgeContextId, target, pname));
    }

    private int WebGlBoundTexture(WebGlState s, int textarget)
    {
        if (gl is null) return 0;
        var binding = textarget switch
        {
            0x0DE1 => 0x8069,
            0x8513 or (>= 0x8515 and <= 0x851A) => 0x8514,
            0x806F => 0x806A,
            0x8C1A => 0x8C1D,
            _ => 0,
        };
        if (binding == 0) return 0;
        var bound = gl.GetParameter(s.BridgeContextId, binding);
        return bound is null ? 0 : unchecked((int)bound.Int);
    }

    private WebGlObjectState? WebGlTextureByHandle(WebGlState s, int handle)
    {
        if (handle == 0) return null;
        foreach (var o in s.Objects)
        {
            if (!o.IsShader && o.Kind == GlObjectKind.Texture && o.Handle == handle && !o.Deleted && o.Owner == s)
                return o;
        }
        return null;
    }

    private void WebGlNoteTexture(WebGlState s, int textarget, int level, int width, int height, int format, int depth = 0, int internalformat = 0)
    {
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, textarget));
        if (tex is null) return;
        tex.TexDefined = true;
        if (level == 0)
        {
            tex.TexWidth = width;
            tex.TexHeight = height;
            tex.TexDepth = depth;
            tex.TexFormat = format;
            tex.TexInternal = internalformat != 0 ? internalformat : format;
        }
    }

    // Level size with depth for the 3D paths; level 0 carries the
    // noted dimensions, deeper levels halve (floored at 1).
    private static bool WebGlLevelSize3D(WebGlObjectState tex, int level, out int width, out int height, out int depth)
    {
        width = 0;
        height = 0;
        depth = 0;
        if (!tex.TexDefined) return false;
        width = System.Math.Max(1, tex.TexWidth >> level);
        height = System.Math.Max(1, tex.TexHeight >> level);
        depth = System.Math.Max(1, tex.TexDepth >> level);
        return true;
    }

    private static bool WebGlLevelSize(WebGlObjectState tex, int level, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (!tex.TexDefined) return false;
        width = System.Math.Max(1, tex.TexWidth >> level);
        height = System.Math.Max(1, tex.TexHeight >> level);
        return true;
    }

    private static bool IsPow2(int value) => value > 0 && (value & (value - 1)) == 0;

    private IntPtr WebGlBindTexture(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindTexture requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x0DE1 or 0x8513) && !(s.IsWebGL2 && target is (0x806F or 0x8C1A))) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var arg = args[1];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.BindTexture(s.BridgeContextId, target, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.Texture, false, "bindTexture")) return JSValueMakeUndefined(ctx);
        var found = WebGlObjectStateOf(arg)!;
        if (found.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BindTexture(s.BridgeContextId, target, found.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlActiveTexture(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var texture = WebGlInt(ctx, args, 0);
        if (texture is < 0x84C0 or > 0x84DF) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.ActiveTexture(s.BridgeContextId, texture);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlTexParameter(IntPtr ctx, HostFunction host, IntPtr[] args, bool asFloat)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x0DE1 or 0x8513)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        if (pname is not (0x2800 or 0x2801 or 0x2802 or 0x2803)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var raw = asFloat ? (int)WebGlNum(ctx, args, 2) : WebGlInt(ctx, args, 2);
        var ok = pname switch
        {
            0x2800 => raw is 0x2600 or 0x2601,
            0x2801 => raw is 0x2600 or 0x2601 or 0x2700 or 0x2701 or 0x2702 or 0x2703,
            _ => raw is 0x2901 or 0x812F or 0x8370,
        };
        if (!ok) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        gl.TexParameter(s.BridgeContextId, target, pname, raw);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetTexParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x0DE1 or 0x8513)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        if (pname is not (0x2800 or 0x2801 or 0x2802 or 0x2803)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        return JSValueMakeNumber(ctx, gl.GetTexParameter(s.BridgeContextId, target, pname));
    }

    // Unsized texture formats. DEPTH_COMPONENT needs
    // WEBGL_depth_texture in 1.0 and is core in 2.0; the unsized
    // sRGB pair needs EXT_sRGB and has no 2.0 form.
    private static bool WebGlUnsizedFormatOk(WebGlState s, int format)
    {
        if (format is 0x1906 or 0x1909 or 0x190A or 0x1907 or 0x1908) return true;
        if (format == 0x1902) return s.IsWebGL2 || s.Extensions.ContainsKey("WEBGL_depth_texture");
        if (format is 0x8C40 or 0x8C42) return !s.IsWebGL2 && s.Extensions.ContainsKey("EXT_sRGB");
        return false;
    }

    private bool WebGlTextureTypeOk(WebGlState s, int format, int type)
    {
        switch (type)
        {
            case 0x1401: return true;
            case 0x8363: return format == 0x1907;
            case 0x8033: case 0x8034: return format == 0x1908;
            case 0x1403: case 0x1405:
                return format == 0x1902 && (s.IsWebGL2 || s.Extensions.ContainsKey("WEBGL_depth_texture"));
            case 0x1406:
                return format is 0x1907 or 0x1908
                    && (s.IsWebGL2 || s.Extensions.ContainsKey("OES_texture_float"));
            case 0x8D61: return s.Extensions.ContainsKey("OES_texture_half_float") && format is 0x1907 or 0x1908;
            default: return false;
        }
    }

    private static int WebGlTypeSize(int type) => type switch
    {
        0x1400 or 0x1401 => 1,
        0x1402 or 0x1403 or 0x140B or 0x8D61 or 0x8363 or 0x8033 or 0x8034 => 2,
        0x1404 or 0x1405 or 0x1406 or 0x8368 or 0x8C3B or 0x8C3E or 0x84FA => 4,
        0x8DAD => 8,
        _ => 0,
    };

    private static int WebGlFormatComponents(int format) => format switch
    {
        0x1906 or 0x1909 or 0x1902 or 0x1901 or 0x8D94 => 1,
        0x190A or 0x8228 or 0x84F9 => 2,
        0x1907 or 0x8D98 or 0x8C40 => 3,
        _ => 4,
    };

    private IntPtr WebGlTexImage2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length == 6) return WebGlTexImage2DSource(ctx, host, s, args);
        if (args.Length < 8)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D requires 6 or 9 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!IsTextureTarget(target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var internalformat = WebGlInt(ctx, args, 2);
        // Sized internalformats ride the WebGL2 path; unsized stay
        // on the shared path below. Unsized formats are legal in
        // WebGL2 (implicit conversion to the matching sized format:
        // RGBA to RGBA8 and so on), so this split is by shape, not
        // by validity.
        if (s.IsWebGL2 && WebGlSizedBase(internalformat) != 0) return WebGlTexImage2DSized(ctx, host, args);
        if (!WebGlUnsizedFormatOk(s, internalformat)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 3);
        var height = WebGlInt(ctx, args, 4);
        if (width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (target != 0x0DE1 && width != height) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 5) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var format = WebGlInt(ctx, args, 6);
        // WebGL requires format and internalformat to match, unlike
        // raw GL conversion uploads (named rule for the gates phase).
        if (format != internalformat) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var type = WebGlInt(ctx, args, 7);
        if (!WebGlTextureTypeOk(s, format, type)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var src = args[8];
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            gl.TexImage2D(s.BridgeContextId, target, level, internalformat, width, height, 0, format, type, null);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, format);
            return JSValueMakeUndefined(ctx);
        }
        if (s.IsWebGL2 && JSValueIsNumber(ctx, src))
        {
            // Pixel-unpack-buffer form: the argument is a byte offset
            // into the buffer bound at PIXEL_UNPACK_BUFFER.
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            gl.TexImage2DOffset(s.BridgeContextId, target, level, internalformat, width, height, 0, format, type, (long)unpack);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, format);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 9 && s.IsWebGL2)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 9), -1, out var offsetSliceError);
            if (offsetSliceError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        var rowBytes = (long)width * WebGlFormatComponents(format) * WebGlTypeSize(type);
        var stride = ((rowBytes + s.UnpackAlignment - 1) / s.UnpackAlignment) * s.UnpackAlignment;
        if (stride * height > bytes.Length) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.TexImage2D(s.BridgeContextId, target, level, internalformat, width, height, 0, format, type, bytes);
        if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, format);
        return JSValueMakeUndefined(ctx);
    }

    private bool WebGlTextureSource(IntPtr ctx, IntPtr arg, WebGlState s, out byte[] rgba, out int width, out int height, out bool typeError)
    {
        rgba = [];
        width = 0;
        height = 0;
        typeError = false;
        if (ImageDataOf(arg) is { } image)
        {
            if (image.Width <= 0 || image.Height <= 0 || image.Rgba.Length != 4 * image.Width * image.Height) return false;
            rgba = image.Rgba;
            width = image.Width;
            height = image.Height;
            return true;
        }
        if (!JSValueIsObject(ctx, arg)) { typeError = true; return false; }
        var target = SafeTargetOf(arg);
        if (target?.Node is not { } node
            || (!node.Name.Equals("canvas", StringComparison.OrdinalIgnoreCase)
                && !node.Name.Equals("img", StringComparison.OrdinalIgnoreCase)))
        {
            typeError = true;
            return false;
        }
        if (canvas is null || !canvas.TryGetSourcePixels(node.Id, out var pixels, out var w, out var h) || w <= 0 || h <= 0)
            return false;
        rgba = pixels;
        width = w;
        height = h;
        return true;
    }

    private static void WebGlFlipRows(byte[] rgba, int width, int height)
    {
        var row = new byte[4 * width];
        for (var top = 0; top < height / 2; top++)
        {
            var upper = top * row.Length;
            var lower = (height - 1 - top) * row.Length;
            System.Buffer.BlockCopy(rgba, upper, row, 0, row.Length);
            System.Buffer.BlockCopy(rgba, lower, rgba, upper, row.Length);
            System.Buffer.BlockCopy(row, 0, rgba, lower, row.Length);
        }
    }

    private static void WebGlPremultiply(byte[] rgba)
    {
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            var a = rgba[i + 3];
            rgba[i] = (byte)((rgba[i] * a + 127) / 255);
            rgba[i + 1] = (byte)((rgba[i + 1] * a + 127) / 255);
            rgba[i + 2] = (byte)((rgba[i + 2] * a + 127) / 255);
        }
    }

    private IntPtr WebGlTexImage2DSource(IntPtr ctx, HostFunction host, WebGlState s, IntPtr[] args)
    {
        if (gl is null) return JSValueMakeUndefined(ctx);
        var target = WebGlInt(ctx, args, 0);
        if (!IsTextureTarget(target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        // Source uploads convert to RGBA first; non-RGBA targets from
        // DOM sources stay named for a later turn.
        if (WebGlInt(ctx, args, 2) != 0x1908 || WebGlInt(ctx, args, 3) != 0x1908) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 4) != 0x1401) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (!WebGlTextureSource(ctx, args[5], s, out var rgba, out var width, out var height, out var typeError))
        {
            if (typeError)
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texImage2D: source must be ImageData, a canvas, or an image element.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        if (target != 0x0DE1 && width != height) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (s.FlipY) WebGlFlipRows(rgba, width, height);
        if (s.PremultiplyAlpha) WebGlPremultiply(rgba);
        gl.TexImage2D(s.BridgeContextId, target, level, 0x1908, width, height, 0, 0x1908, 0x1401, rgba);
        WebGlDrainDriver(s);
        WebGlNoteTexture(s, target, level, width, height, 0x1908);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlTexSubImage2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length == 7) return WebGlTexSubImage2DSource(ctx, host, s, args);
        if (args.Length < 9)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage2D requires 7 or 9 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!IsTextureTarget(target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var xoffset = WebGlInt(ctx, args, 2);
        var yoffset = WebGlInt(ctx, args, 3);
        var width = WebGlInt(ctx, args, 4);
        var height = WebGlInt(ctx, args, 5);
        if (xoffset < 0 || yoffset < 0 || width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var format = WebGlInt(ctx, args, 6);
        var type = WebGlInt(ctx, args, 7);
        if (!WebGlTextureTypeOk(s, format, type)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, target));
        if (tex is null || !WebGlLevelSize(tex, level, out var levelWidth, out var levelHeight)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (format != tex.TexFormat) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (xoffset + width > levelWidth || yoffset + height > levelHeight) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var src = args[8];
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage2D: data is required.");
            return JSValueMakeUndefined(ctx);
        }
        if (s.IsWebGL2 && JSValueIsNumber(ctx, src))
        {
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            gl.TexSubImage2DOffset(s.BridgeContextId, target, level, xoffset, yoffset, width, height, format, type, (long)unpack);
            WebGlDrainDriver(s);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 9 && s.IsWebGL2)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 9), -1, out var subSliceError);
            if (subSliceError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        var rowBytes = (long)width * WebGlFormatComponents(format) * WebGlTypeSize(type);
        var stride = ((rowBytes + s.UnpackAlignment - 1) / s.UnpackAlignment) * s.UnpackAlignment;
        if (stride * height > bytes.Length) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.TexSubImage2D(s.BridgeContextId, target, level, xoffset, yoffset, width, height, format, type, bytes);
        WebGlDrainDriver(s);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlTexSubImage2DSource(IntPtr ctx, HostFunction host, WebGlState s, IntPtr[] args)
    {
        if (gl is null) return JSValueMakeUndefined(ctx);
        var target = WebGlInt(ctx, args, 0);
        if (!IsTextureTarget(target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var xoffset = WebGlInt(ctx, args, 2);
        var yoffset = WebGlInt(ctx, args, 3);
        if (xoffset < 0 || yoffset < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 4) != 0x1908 || WebGlInt(ctx, args, 5) != 0x1401) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, target));
        if (tex is null || !tex.TexDefined || tex.TexFormat != 0x1908
            || !WebGlLevelSize(tex, level, out var levelWidth, out var levelHeight)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (!WebGlTextureSource(ctx, args[6], s, out var rgba, out var width, out var height, out var typeError))
        {
            if (typeError)
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texSubImage2D: source must be ImageData, a canvas, or an image element.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        if (xoffset + width > levelWidth || yoffset + height > levelHeight) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (s.FlipY) WebGlFlipRows(rgba, width, height);
        if (s.PremultiplyAlpha) WebGlPremultiply(rgba);
        gl.TexSubImage2D(s.BridgeContextId, target, level, xoffset, yoffset, width, height, 0x1908, 0x1401, rgba);
        WebGlDrainDriver(s);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCopyTexImage2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 8)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "copyTexImage2D requires 8 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!IsTextureTarget(target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var internalformat = WebGlInt(ctx, args, 2);
        if (!WebGlUnsizedFormatOk(s, internalformat)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 5);
        var height = WebGlInt(ctx, args, 6);
        if (width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (target != 0x0DE1 && width != height) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 7) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.CopyTexImage2D(s.BridgeContextId, target, level, internalformat, WebGlInt(ctx, args, 3), WebGlInt(ctx, args, 4), width, height, 0);
        if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, internalformat);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCopyTexSubImage2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 8)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "copyTexSubImage2D requires 8 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!IsTextureTarget(target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var xoffset = WebGlInt(ctx, args, 2);
        var yoffset = WebGlInt(ctx, args, 3);
        var width = WebGlInt(ctx, args, 6);
        var height = WebGlInt(ctx, args, 7);
        if (xoffset < 0 || yoffset < 0 || width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, target));
        if (tex is null || !WebGlLevelSize(tex, level, out var levelWidth, out var levelHeight)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (xoffset + width > levelWidth || yoffset + height > levelHeight) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.CopyTexSubImage2D(s.BridgeContextId, target, level, xoffset, yoffset, WebGlInt(ctx, args, 4), WebGlInt(ctx, args, 5), width, height);
        WebGlDrainDriver(s);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGenerateMipmap(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x0DE1 or 0x8513)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, target));
        if (tex is null || !tex.TexDefined) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (!IsPow2(tex.TexWidth) || !IsPow2(tex.TexHeight)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.GenerateMipmap(s.BridgeContextId, target);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCompressedTexImage2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 8 || args.Length > 9)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage2D requires 8 or 9 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!IsTextureTarget(target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var internalformat = WebGlInt(ctx, args, 2);
        if (WebGlCompressedBlockBytes(internalformat) == 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var required = WebGlCompressedExtension(internalformat);
        if (required is null || !s.Extensions.ContainsKey(required)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 3);
        var height = WebGlInt(ctx, args, 4);
        if (width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 5) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var imageSize = WebGlInt(ctx, args, 6);
        if (imageSize != WebGlCompressedNeed(internalformat, width, height, 1)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var src = args[7];
        if (args.Length > 8 && JSValueIsNull(ctx, src))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage2D: a null source takes no offset.");
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            gl.CompressedTexImage2D(s.BridgeContextId, target, level, internalformat, width, height, 0, imageSize, null);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, internalformat);
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNumber(ctx, src))
        {
            if (args.Length > 8)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage2D: an unpack offset takes no source offset.");
                return JSValueMakeUndefined(ctx);
            }
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            gl.CompressedTexImage2DOffset(s.BridgeContextId, target, level, internalformat, width, height, 0, imageSize, (long)unpack);
            if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, internalformat);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 8)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 8), -1, out var typeError);
            if (typeError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        if (bytes.Length < imageSize) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.CompressedTexImage2D(s.BridgeContextId, target, level, internalformat, width, height, 0, imageSize, bytes);
        if (WebGlDrainDriver(s) == 0) WebGlNoteTexture(s, target, level, width, height, internalformat);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCompressedTexSubImage2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 8 || args.Length > 9)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage2D requires 8 or 9 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!IsTextureTarget(target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 1);
        if (level < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var xoffset = WebGlInt(ctx, args, 2);
        var yoffset = WebGlInt(ctx, args, 3);
        var width = WebGlInt(ctx, args, 4);
        var height = WebGlInt(ctx, args, 5);
        if (xoffset < 0 || yoffset < 0 || width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var tex = WebGlTextureByHandle(s, WebGlBoundTexture(s, target));
        if (tex is null || !WebGlLevelSize(tex, level, out var levelWidth, out var levelHeight)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (xoffset + width > levelWidth || yoffset + height > levelHeight) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var block = WebGlCompressedBlockBytes(tex.TexInternal);
        var required = WebGlCompressedExtension(tex.TexInternal);
        if (block == 0 || required is null || !s.Extensions.ContainsKey(required)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var imageSize = WebGlInt(ctx, args, 6);
        if (imageSize != WebGlCompressedNeed(tex.TexInternal, width, height, 1)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var src = args[7];
        if (JSValueIsNull(ctx, src) || JSValueIsUndefined(ctx, src))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage2D: data is required.");
            return JSValueMakeUndefined(ctx);
        }
        if (JSValueIsNumber(ctx, src))
        {
            if (args.Length > 8)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage2D: an unpack offset takes no source offset.");
                return JSValueMakeUndefined(ctx);
            }
            if (WebGlBoundBufferObject(s, 0x88EC) is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var unpack = JSValueToNumber(ctx, src, out _);
            if (!double.IsFinite(unpack) || unpack < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            gl.CompressedTexSubImage2DOffset(s.BridgeContextId, target, level, xoffset, yoffset, width, height, imageSize, (long)unpack);
            WebGlDrainDriver(s);
            return JSValueMakeUndefined(ctx);
        }
        // Client data with a bound unpack buffer would read as an
        // offset; the call is invalid rather than silently misread.
        if (WebGlBoundBufferObject(s, 0x88EC) is not null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        byte[]? bytes;
        if (args.Length > 8)
        {
            bytes = WebGlSliceBytes(ctx, src, WebGlUintArg(ctx, args, 8), -1, out var typeError);
            if (typeError)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
            if (bytes is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            bytes = BytesFromBufferSource(ctx, src);
            if (bytes is null)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "compressedTexSubImage2D: data must be an ArrayBuffer or ArrayBufferView.");
                return JSValueMakeUndefined(ctx);
            }
        }
        if (bytes.Length < imageSize) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.CompressedTexSubImage2D(s.BridgeContextId, target, level, xoffset, yoffset, width, height, imageSize, bytes);
        WebGlDrainDriver(s);
        return JSValueMakeUndefined(ctx);
    }

    private void WebGlPurgeProgramLocations(WebGlState s, int program)
    {
        var dead = new List<(int Program, string Name)>();
        foreach (var key in s.UniformLocations.Keys)
        {
            if (key.Program == program) dead.Add(key);
        }
        foreach (var key in dead)
        {
            var wrapper = s.UniformLocations[key];
            s.UniformLocations.Remove(key);
            s.UniformLocationInfo.Remove(wrapper);
            JSValueUnprotect(context, wrapper);
            s.Wrappers.Remove(wrapper);
        }
    }

    private bool WebGlShaderArg(IntPtr ctx, HostFunction host, IntPtr arg, WebGlState s, string name, out WebGlObjectState target)
    {
        target = null!;
        if (!JSValueIsObject(ctx, arg) || WebGlObjectStateOf(arg) is not { } found
            || !found.IsShader || found.Owner != s)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", name + ": argument is not a WebGLShader from this context.");
            return false;
        }
        target = found;
        return true;
    }

    private bool WebGlProgramArg(IntPtr ctx, HostFunction host, IntPtr arg, WebGlState s, string name, out WebGlObjectState target)
    {
        target = null!;
        if (!JSValueIsObject(ctx, arg) || WebGlObjectStateOf(arg) is not { } found
            || found.IsShader || found.Kind != GlObjectKind.Program || found.Owner != s)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", name + ": argument is not a WebGLProgram from this context.");
            return false;
        }
        target = found;
        return true;
    }

    private IntPtr WebGlShaderSource(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "shaderSource requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlShaderArg(ctx, host, args[0], s, "shaderSource", out var shader)) return JSValueMakeUndefined(ctx);
        if (shader.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var source = ToManagedString(ctx, args[1]) ?? "";
        shader.ShaderSource = source;
        // The ruled Q1 pre-pass: lexical WebGL-difference checks run
        // here. A rejection is recorded on the shader; compile is
        // skipped and the stored message answers the info log.
        if (!WebGlValidation.TryCheckShaderSource(source, s.Extensions.Keys, out var message, s.IsWebGL2))
        {
            shader.ManagedCompileError = message;
            return JSValueMakeUndefined(ctx);
        }
        shader.ManagedCompileError = null;
        gl.ShaderSource(s.BridgeContextId, shader.Handle, source);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlCompileShader(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1 || !WebGlShaderArg(ctx, host, args[0], s, "compileShader", out var shader)) return JSValueMakeUndefined(ctx);
        if (shader.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (shader.ManagedCompileError is not null) return JSValueMakeUndefined(ctx);
        gl.CompileShader(s.BridgeContextId, shader.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetShaderParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2 || !WebGlShaderArg(ctx, host, args[0], s, "getShaderParameter", out var shader)) return JSValueMakeNull(ctx);
        var pname = WebGlInt(ctx, args, 1);
        if (pname is not (0x8B81 or 0x8B80 or 0x8B4F)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        // COMPILE_STATUS and DELETE_STATUS answer booleans per
        // IDL; SHADER_TYPE answers the shader enum as a number.
        if (pname == 0x8B81 && shader.ManagedCompileError is not null) return JSValueMakeBoolean(ctx, false);
        var shaderValue = gl.GetShaderParameter(s.BridgeContextId, shader.Handle, pname);
        if (pname is 0x8B80 or 0x8B81) return JSValueMakeBoolean(ctx, shaderValue != 0);
        return JSValueMakeNumber(ctx, shaderValue);
    }

    private IntPtr WebGlGetShaderInfoLog(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 1 || !WebGlShaderArg(ctx, host, args[0], s, "getShaderInfoLog", out var shader)) return JSValueMakeNull(ctx);
        if (shader.ManagedCompileError is not null) return MakeString(ctx, shader.ManagedCompileError);
        return MakeString(ctx, gl.GetShaderInfoLog(s.BridgeContextId, shader.Handle));
    }

    private IntPtr WebGlAttachShader(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "attachShader requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "attachShader", out var program)) return JSValueMakeUndefined(ctx);
        if (!WebGlShaderArg(ctx, host, args[1], s, "attachShader", out var shader)) return JSValueMakeUndefined(ctx);
        if (program.Deleted || shader.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.AttachShader(s.BridgeContextId, program.Handle, shader.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDetachShader(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "detachShader requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "detachShader", out var program)) return JSValueMakeUndefined(ctx);
        if (!WebGlShaderArg(ctx, host, args[1], s, "detachShader", out var shader)) return JSValueMakeUndefined(ctx);
        if (program.Deleted || shader.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.DetachShader(s.BridgeContextId, program.Handle, shader.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlLinkProgram(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1 || !WebGlProgramArg(ctx, host, args[0], s, "linkProgram", out var program)) return JSValueMakeUndefined(ctx);
        if (program.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.LinkProgram(s.BridgeContextId, program.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlValidateProgram(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1 || !WebGlProgramArg(ctx, host, args[0], s, "validateProgram", out var program)) return JSValueMakeUndefined(ctx);
        if (program.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.ValidateProgram(s.BridgeContextId, program.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlUseProgram(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "useProgram requires 1 argument.");
            return JSValueMakeUndefined(ctx);
        }
        var arg = args[0];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.UseProgram(s.BridgeContextId, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlProgramArg(ctx, host, arg, s, "useProgram", out var program)) return JSValueMakeUndefined(ctx);
        if (program.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.UseProgram(s.BridgeContextId, program.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetProgramParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2 || !WebGlProgramArg(ctx, host, args[0], s, "getProgramParameter", out var program)) return JSValueMakeNull(ctx);
        var pname = WebGlInt(ctx, args, 1);
        // The WebGL2-only program pnames ride the same entry on v2
        // contexts; v1 keeps the six core pnames. DELETE_STATUS,
        // LINK_STATUS and VALIDATE_STATUS answer booleans per IDL.
        if (pname is not (0x8B80 or 0x8B82 or 0x8B83 or 0x8B85 or 0x8B89 or 0x8B86)
            && !(s.IsWebGL2 && pname is (0x8C7F or 0x8C83 or 0x8A36))) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var programValue = gl.GetProgramParameter(s.BridgeContextId, program.Handle, pname);
        if (pname is 0x8B80 or 0x8B82 or 0x8B83) return JSValueMakeBoolean(ctx, programValue != 0);
        return JSValueMakeNumber(ctx, programValue);
    }

    private IntPtr WebGlGetProgramInfoLog(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 1 || !WebGlProgramArg(ctx, host, args[0], s, "getProgramInfoLog", out var program)) return JSValueMakeNull(ctx);
        return MakeString(ctx, gl.GetProgramInfoLog(s.BridgeContextId, program.Handle));
    }

    private IntPtr WebGlGetActive(IntPtr ctx, HostFunction host, IntPtr[] args, bool uniform)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getActive requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, uniform ? "getActiveUniform" : "getActiveAttrib", out var program)) return JSValueMakeNull(ctx);
        var index = WebGlInt(ctx, args, 1);
        var total = gl.GetProgramParameter(s.BridgeContextId, program.Handle, uniform ? 0x8B86 : 0x8B89);
        if (index < 0 || index >= total) return JSValueMakeNull(ctx);
        var info = gl.GetActiveInfo(s.BridgeContextId, program.Handle, uniform, index);
        if (info is null) return JSValueMakeNull(ctx);
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(ctx, obj);
        s.Wrappers.Add(obj);
        SetProp(obj, "size", JSValueMakeNumber(ctx, info.Size));
        SetProp(obj, "type", JSValueMakeNumber(ctx, info.Type));
        SetProp(obj, "name", MakeString(ctx, info.Name));
        return obj;
    }

    private IntPtr WebGlGetAttribLocation(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNumber(ctx, -1);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getAttribLocation requires 2 arguments.");
            return JSValueMakeNumber(ctx, -1);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getAttribLocation", out var program)) return JSValueMakeNumber(ctx, -1);
        return JSValueMakeNumber(ctx, gl.GetAttribLocation(s.BridgeContextId, program.Handle, ToManagedString(ctx, args[1]) ?? ""));
    }

    private IntPtr WebGlGetUniformLocation(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getUniformLocation requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getUniformLocation", out var program)) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, args[1]) ?? "";
        if (s.UniformLocations.TryGetValue((program.Handle, name), out var existing)) return existing;
        var location = gl.GetUniformLocation(s.BridgeContextId, program.Handle, name);
        if (location < 0) return JSValueMakeNull(ctx);
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(ctx, obj);
        s.UniformLocations[(program.Handle, name)] = obj;
        s.UniformLocationInfo[obj] = (program.Handle, name, location);
        s.Wrappers.Add(obj);
        return obj;
    }

    private IntPtr WebGlGetShaderPrecisionFormat(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getShaderPrecisionFormat requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        var shaderType = WebGlInt(ctx, args, 0);
        if (shaderType is not (0x8B30 or 0x8B31)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var precisionType = WebGlInt(ctx, args, 1);
        if (precisionType is < 0x8DF0 or > 0x8DF5) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var format = gl.GetShaderPrecisionFormat(s.BridgeContextId, shaderType, precisionType);
        if (format is null || format.Length < 3) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(ctx, obj);
        s.Wrappers.Add(obj);
        SetProp(obj, "rangeMin", JSValueMakeNumber(ctx, format[0]));
        SetProp(obj, "rangeMax", JSValueMakeNumber(ctx, format[1]));
        SetProp(obj, "precision", JSValueMakeNumber(ctx, format[2]));
        return obj;
    }

    private IntPtr WebGlBindAttribLocation(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindAttribLocation requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "bindAttribLocation", out var program)) return JSValueMakeUndefined(ctx);
        var index = ToUint32Long(WebGlNum(ctx, args, 1));
        if (index >= (long)s.MaxVertexAttribs) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (program.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BindAttribLocation(s.BridgeContextId, program.Handle, unchecked((int)index), ToManagedString(ctx, args[2]) ?? "");
        return JSValueMakeUndefined(ctx);
    }

    // B3f draw calls. The context must hold a live, owned current
    // program and a complete draw framebuffer before the bridge runs.
    private static bool WebGlDrawMode(int mode)
        => mode is 0x0000 or 0x0001 or 0x0002 or 0x0003 or 0x0004 or 0x0005 or 0x0006;

    private static int WebGlIndexSize(int type)
        => type switch { 0x1401 => 1, 0x1403 => 2, 0x1405 => 4, _ => 0 };

    private bool WebGlDrawReady(WebGlState s)
    {
        if (gl is null) return false;
        var current = gl.GetParameter(s.BridgeContextId, 0x8B8D);
        WebGlObjectState? program = null;
        if (current is not null && current.Int != 0)
        {
            var handle = unchecked((int)current.Int);
            foreach (var o in s.Objects)
            {
                if (!o.IsShader && o.Kind == GlObjectKind.Program && o.Handle == handle && o.Owner == s)
                { program = o; break; }
            }
        }
        // No current program, or a deleted or foreign one left
        // bound, cannot draw.
        if (program is null || program.Deleted) { WebGlError(s, WebGlInvalidOperation); return false; }
        if (gl.CheckFramebufferStatus(s.BridgeContextId, 0x8D40) != 0x8CD5)
        { WebGlError(s, WebGlInvalidFramebufferOperation); return false; }
        return true;
    }

    private IntPtr WebGlDrawArrays(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "drawArrays requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var mode = WebGlInt(ctx, args, 0);
        var first = WebGlInt(ctx, args, 1);
        var count = WebGlInt(ctx, args, 2);
        if (!WebGlDrawMode(mode)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (first < 0 || count < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (!WebGlDrawReady(s)) return JSValueMakeUndefined(ctx);
        gl.DrawArrays(s.BridgeContextId, mode, first, count);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDrawElements(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 4)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "drawElements requires 4 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var mode = WebGlInt(ctx, args, 0);
        var count = WebGlInt(ctx, args, 1);
        var type = WebGlInt(ctx, args, 2);
        var offset = WebGlNum(ctx, args, 3);
        if (!WebGlDrawMode(mode)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var indexSize = WebGlIndexSize(type);
        if (indexSize == 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        // UNSIGNED_INT indices need OES_element_index_uint enabled,
        // matching the extension-gated B6/Q2 sheet.
        if (type == 0x1405 && !s.IsWebGL2 && !s.Extensions.ContainsKey("OES_element_index_uint"))
        { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (count < 0 || !double.IsFinite(offset) || offset < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (!WebGlDrawReady(s)) return JSValueMakeUndefined(ctx);
        var elements = WebGlBoundBufferObject(s, 0x8893);
        if (elements is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (offset + (double)count * indexSize > elements.BufSize) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.DrawElements(s.BridgeContextId, mode, count, type, unchecked((long)offset));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDrawBuffersWEBGL(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1 || !JSValueIsObject(ctx, args[0]))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "drawBuffersWEBGL requires an array of buffers.");
            return JSValueMakeUndefined(ctx);
        }
        var max = gl.GetParameter(s.BridgeContextId, 0x8CDF);
        var maxAttachments = max is null || max.Int <= 0 ? 1 : (int)max.Int;
        var lengthProp = GetNamedProp(ctx, args[0], "length");
        var length = lengthProp == IntPtr.Zero ? 0 : (int)JSValueToNumber(ctx, lengthProp, out _);
        if (length < 0) length = 0;
        if (length > maxAttachments) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var buffers = new int[length];
        for (var i = 0; i < length; i++)
        {
            var v = JSValueToNumber(ctx, JSObjectGetPropertyAtIndex(ctx, args[0], (uint)i, out _), out _);
            // Truncation plus the unchecked wrap keeps WebIDL
            // unsigned-long conversion shape; the enum check below
            // rejects anything that is not NONE or a live attachment.
            var u = double.IsFinite(v) ? unchecked((uint)Math.Truncate(v)) : 0u;
            if (u != 0 && (u < 0x8CE0 || u >= 0x8CE0 + (uint)maxAttachments))
            { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
            buffers[i] = unchecked((int)u);
        }
        gl.DrawBuffers(s.BridgeContextId, buffers);
        return JSValueMakeUndefined(ctx);
    }

    // B3f readback. The destination must be an ArrayBufferView (a bare
    // ArrayBuffer is a TypeError), written bottom-up: the first byte
    // is the bottom-left pixel. Rows are tightly packed; PACK_ALIGNMENT
    // 8 needs padded rows and rides the Phase 2 list as a gap.
    private static bool WebGlWritableBytes(IntPtr ctx, IntPtr value, out IntPtr ptr, out nuint length)
    {
        ptr = IntPtr.Zero;
        length = 0;
        if (!JSValueIsObject(ctx, value)) return false;
        var kind = JSValueGetTypedArrayType(ctx, value);
        if (kind == 9) return false;
        if (kind is >= 0 and <= 8 or 11 or 12)
        {
            ptr = JSObjectGetTypedArrayBytesPtr(ctx, value, out _);
            length = JSObjectGetTypedArrayByteLength(ctx, value);
            return ptr != IntPtr.Zero;
        }
        var buffer = GetNamedProp(ctx, value, "buffer");
        if (buffer == IntPtr.Zero || !JSValueIsObject(ctx, buffer)) return false;
        var basePtr = JSObjectGetArrayBufferBytesPtr(ctx, buffer, out _);
        if (basePtr == IntPtr.Zero) return false;
        var offsetProp = GetNamedProp(ctx, value, "byteOffset");
        var lengthProp = GetNamedProp(ctx, value, "byteLength");
        if (offsetProp == IntPtr.Zero || lengthProp == IntPtr.Zero) return false;
        var offset = (int)JSValueToNumber(ctx, offsetProp, out _);
        var len = (int)JSValueToNumber(ctx, lengthProp, out _);
        if (offset < 0 || len < 0) return false;
        ptr = basePtr + offset;
        length = (nuint)len;
        return true;
    }

    private IntPtr WebGlReadPixels(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 7)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "readPixels requires 7 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var x = WebGlInt(ctx, args, 0);
        var y = WebGlInt(ctx, args, 1);
        var width = WebGlInt(ctx, args, 2);
        var height = WebGlInt(ctx, args, 3);
        var format = WebGlInt(ctx, args, 4);
        var type = WebGlInt(ctx, args, 5);
        if (format != 0x1908 && format != 0x1907) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (type != 0x1401) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        // Only RGBA/UNSIGNED_BYTE readback is implemented; RGB costs
        // a fresh bridge format and rides the Phase 2 list as a gap.
        if (format != 0x1908) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (x < 0 || y < 0 || (long)x + width > s.StoreWidth || (long)y + height > s.StoreHeight)
        { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        // Only RGBA/UNSIGNED_BYTE readback strides by row; rows pad
        // out to PACK_ALIGNMENT, so an odd width with alignment 8
        // leaves gaps the caller view keeps. PACK_ROW_LENGTH widens
        // the row and the PACK_SKIP_* counts offset the destination.
        var rowBytes = (long)width * 4;
        var packRow = s.PackRowLength > 0 ? (long)s.PackRowLength * 4 : rowBytes;
        var stride = ((packRow + s.PackAlignment - 1) / s.PackAlignment) * s.PackAlignment;
        var tight = rowBytes * height;
        var packStart = (long)s.PackSkipRows * stride + (long)s.PackSkipPixels * 4;
        var needed = height == 0 ? packStart : packStart + stride * (height - 1) + rowBytes;
        if (s.IsWebGL2 && JSValueIsNumber(ctx, args[6]))
        {
            // Pixel-pack-buffer form: the argument is a byte offset
            // into the buffer bound at PIXEL_PACK_BUFFER.
            var pack = WebGlBoundBufferObject(s, 0x88EB);
            if (pack is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            var offset = JSValueToNumber(ctx, args[6], out _);
            if (!double.IsFinite(offset) || offset < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            if ((long)offset + needed > pack.BufSize) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            if (width == 0 || height == 0) return JSValueMakeUndefined(ctx);
            if (gl.CheckFramebufferStatus(s.BridgeContextId, 0x8D40) != 0x8CD5)
            { WebGlError(s, WebGlInvalidFramebufferOperation); return JSValueMakeUndefined(ctx); }
            var packed = gl.ReadPixelsBottomUp(s.BridgeContextId, x, y, width, height);
            if (packed is null || (long)packed.Length < tight) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            if (packStart == 0 && stride == rowBytes) gl.BufferSubData(s.BridgeContextId, 0x88EB, (long)offset, packed);
            else
            {
                var rows = new byte[needed];
                for (var r = 0; r < height; r++) Buffer.BlockCopy(packed, (int)(r * rowBytes), rows, (int)(packStart + r * stride), (int)rowBytes);
                gl.BufferSubData(s.BridgeContextId, 0x88EB, (long)offset, rows);
            }
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlWritableBytes(ctx, args[6], out var ptr, out var length))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "readPixels: pixels must be an ArrayBufferView.");
            return JSValueMakeUndefined(ctx);
        }
        if ((long)length < needed) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (width == 0 || height == 0) return JSValueMakeUndefined(ctx);
        if (gl.CheckFramebufferStatus(s.BridgeContextId, 0x8D40) != 0x8CD5)
        { WebGlError(s, WebGlInvalidFramebufferOperation); return JSValueMakeUndefined(ctx); }
        var pixels = gl.ReadPixelsBottomUp(s.BridgeContextId, x, y, width, height);
        if (pixels is null || (long)pixels.Length < tight) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        for (var r = 0; r < height; r++) Marshal.Copy(pixels, (int)(r * rowBytes), IntPtr.Add(ptr, (int)(packStart + r * stride)), (int)rowBytes);
        return JSValueMakeUndefined(ctx);
    }

    // B3f loss. loseContext marks every resource deleted (restore
    // starts from default GL state), zeroes the error, and fires a
    // cancelable webglcontextlost. Preventing the default opts into
    // automatic restore on a later pump; otherwise the context stays
    // lost until restoreContext. Explicit restoreContext always
    // rebuilds the surface when lost.
    private IntPtr WebGlLoseContext(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (s.ContextLost) return JSValueMakeUndefined(ctx);
        s.ContextLost = true;
        s.LossErrorPending = true;
        s.Error = 0;
        foreach (var o in s.Objects) o.Deleted = true;
        s.LossPrevented = DispatchEvent(s.Node, "webglcontextlost");
        if (s.LossPrevented)
            scheduler.Post(() =>
            {
                if (disposed) return;
                if (s.ContextLost && s.LossPrevented) WebGlRestore(s);
            });
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlRestoreContext(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (!s.ContextLost) return JSValueMakeUndefined(ctx);
        WebGlRestore(s);
        return JSValueMakeUndefined(ctx);
    }

    private void WebGlRestore(WebGlState s)
    {
        if (gl is null) return;
        WebGlCanvasSize(s.Node, out var width, out var height);
        gl.DestroyContext(s.BridgeContextId);
        if (!gl.TryCreateContext(s.BridgeContextId, width, height, s.Attributes, s.IsWebGL2 ? 3 : 2))
        {
            // The surface refused to come back: stay lost. A later
            // restoreContext retries from the same path.
            return;
        }
        s.ContextLost = false;
        s.LossPrevented = false;
        s.Error = 0;
        s.StoreWidth = width;
        s.StoreHeight = height;
        DispatchEvent(s.Node, "webglcontextrestored");
    }

    // P2c helpers. Attachment index m for COLOR_ATTACHMENTm is
    // validated against MAX_COLOR_ATTACHMENTS; an index past the
    // implementation maximum is INVALID_VALUE (named judgment: the
    // spec text pins INVALID_OPERATION for some of these paths and
    // INVALID_VALUE for others, so the gates-phase conformance run
    // decides the final split).
    private int WebGlMaxAttachments(WebGlState s)
    {
        if (gl is null) return 1;
        var max = gl.GetParameter(s.BridgeContextId, 0x8CDF);
        return max is null || max.Int <= 0 ? 1 : (int)max.Int;
    }

    // Extra color attachments need WEBGL_draw_buffers in 1.0;
    // they are core in 2.0. Depth and stencil attachments are
    // core in both.
    private void WebGlColorAttachment(WebGlState s, int attachment, out int index, out bool invalid, out bool outOfRange)
    {
        index = attachment - 0x8CE0;
        invalid = false;
        outOfRange = false;
        if (index >= 0 && index < 16)
        {
            if (index > 0 && !s.IsWebGL2 && !s.Extensions.ContainsKey("WEBGL_draw_buffers")) { invalid = true; return; }
            if (index >= WebGlMaxAttachments(s)) outOfRange = true;
            return;
        }
        if (!IsFramebufferAttachment(attachment)) invalid = true;
    }

    // Sized internal formats storable in textures (texStorage,
    // getInternalformatParameter). Renderbuffers additionally take
    // the unsized depth/stencil formats below.
    private static bool WebGlTextureStorageFormat(int format) => format is
        0x8051 or 0x8058 or 0x8057 or 0x8059 or 0x8056 or 0x8D62 or
        0x8C41 or 0x8C43 or
        0x8229 or 0x822D or 0x822E or
        0x8231 or 0x8232 or 0x8233 or 0x8234 or 0x8235 or 0x8236 or
        0x822B or 0x822F or 0x8230 or
        0x8237 or 0x8238 or 0x8239 or 0x823A or 0x823B or 0x823C or
        0x8D8F or 0x8D7D or 0x8D89 or 0x8D77 or 0x8D83 or 0x8D71 or
        0x8D8E or 0x8D7C or 0x8D88 or 0x8D76 or 0x8D82 or 0x8D70 or
        0x8F94 or 0x8F95 or 0x8F96 or 0x8F97 or
        0x906F or 0x8C3A or 0x8C3D or
        0x881B or 0x8815 or 0x881A or 0x8814 or
        0x81A5 or 0x81A6 or 0x8CAC or 0x88F0 or 0x8CAD or 0x8D48;

    private static bool WebGlRenderbufferStorageFormat(int format)
        => WebGlTextureStorageFormat(format) || format is 0x84F9 or 0x8D00 or 0x8D20;

    private static int WebGlMaxLevels(int width, int height, int depth = 1)
    {
        var m = Math.Max(width, Math.Max(height, depth));
        var levels = 0;
        while (m > 0) { levels++; m /= 2; }
        return levels;
    }

    private IntPtr WebGlCopyBufferSubData(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 5)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "copyBufferSubData requires 5 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var readTarget = WebGlInt(ctx, args, 0);
        var writeTarget = WebGlInt(ctx, args, 1);
        if (!WebGlBufferTarget(s, readTarget) || !WebGlBufferTarget(s, writeTarget))
        { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var readOffset = WebGlUintArg(ctx, args, 2);
        var writeOffset = WebGlUintArg(ctx, args, 3);
        var size = WebGlUintArg(ctx, args, 4);
        var readBuf = WebGlBoundBufferObject(s, readTarget);
        var writeBuf = WebGlBoundBufferObject(s, writeTarget);
        if (readBuf is null || writeBuf is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (readOffset + size > readBuf.BufSize || writeOffset + size > writeBuf.BufSize)
        { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.CopyBufferSubData(s.BridgeContextId, readTarget, writeTarget, readOffset, writeOffset, size);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetBufferSubData(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getBufferSubData requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (!WebGlBufferTarget(s, target)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var bound = WebGlBoundBufferObject(s, target);
        if (bound is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var srcOffset = WebGlUintArg(ctx, args, 1);
        if (!WebGlWritableBytes(ctx, args[2], out var ptr, out var byteLength))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getBufferSubData: destination must be an ArrayBufferView.");
            return JSValueMakeUndefined(ctx);
        }
        var elem = WebGlViewElemSize(JSValueGetTypedArrayType(ctx, args[2]));
        var dstOffset = args.Length > 3 ? WebGlUintArg(ctx, args, 3) : 0;
        var length = args.Length > 4 ? WebGlUintArg(ctx, args, 4) : -1;
        var start = dstOffset * elem;
        var count = length < 0 ? (long)byteLength - start : length * elem;
        if (start < 0 || count < 0 || start + count > (long)byteLength)
        { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (srcOffset + count > bound.BufSize) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (count == 0) return JSValueMakeUndefined(ctx);
        var got = gl.GetBufferSubData(s.BridgeContextId, target, srcOffset, (int)count);
        if (got is null || got.Length < count) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        Marshal.Copy(got, 0, ptr + (int)start, (int)count);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBlitFramebuffer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 10)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "blitFramebuffer requires 10 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var rect = new int[8];
        for (var i = 0; i < 8; i++) rect[i] = WebGlInt(ctx, args, i);
        var mask = WebGlInt(ctx, args, 8);
        var filter = WebGlInt(ctx, args, 9);
        if ((mask & ~0x4500) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (filter is not (0x2600 or 0x2601)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (filter == 0x2601 && (mask & 0x0500) != 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if ((mask & 0x0500) != 0 && (rect[2] - rect[0] != rect[6] - rect[4] || rect[3] - rect[1] != rect[7] - rect[5]))
        { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (gl.CheckFramebufferStatus(s.BridgeContextId, 0x8CA8) != 0x8CD5
            || gl.CheckFramebufferStatus(s.BridgeContextId, 0x8CA9) != 0x8CD5)
        { WebGlError(s, WebGlInvalidFramebufferOperation); return JSValueMakeUndefined(ctx); }
        gl.BlitFramebuffer(s.BridgeContextId, rect[0], rect[1], rect[2], rect[3], rect[4], rect[5], rect[6], rect[7], mask, filter);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlFramebufferTextureLayer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 5)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "framebufferTextureLayer requires 5 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8D40 or 0x8CA9 or 0x8CAA)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var attachment = WebGlInt(ctx, args, 1);
        WebGlColorAttachment(s, attachment, out _, out var invalid, out var outOfRange);
        if (invalid) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (outOfRange) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var level = WebGlInt(ctx, args, 3);
        var layer = WebGlInt(ctx, args, 4);
        if (level < 0 || layer < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBound(s, target == 0x8CAA ? 0x8CAA : 0x8CA6) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var arg = args[2];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.FramebufferTextureLayer(s.BridgeContextId, target, attachment, 0, level, layer);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.Texture, false, "framebufferTextureLayer")) return JSValueMakeUndefined(ctx);
        var tex = WebGlObjectStateOf(arg)!;
        if (tex.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.FramebufferTextureLayer(s.BridgeContextId, target, attachment, tex.Handle, level, layer);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlInvalidateFramebuffer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "invalidateFramebuffer requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8D40 or 0x8CA9)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var numbers = WebGlSliceNumbers(ctx, args[1], 0, -1, out var typeError);
        if (typeError || numbers is null)
        {
            if (typeError) host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "invalidateFramebuffer: attachments must be a sequence.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        var attachments = new int[numbers.Length];
        for (var i = 0; i < numbers.Length; i++)
        {
            var attachment = unchecked((int)numbers[i]);
            WebGlColorAttachment(s, attachment, out _, out var invalid, out var outOfRange);
            if (invalid) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
            if (outOfRange) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            attachments[i] = attachment;
        }
        gl.InvalidateFramebuffer(s.BridgeContextId, target, attachments);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlInvalidateSubFramebuffer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 6)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "invalidateSubFramebuffer requires 6 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8D40 or 0x8CA9)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var numbers = WebGlSliceNumbers(ctx, args[1], 0, -1, out var typeError);
        if (typeError || numbers is null)
        {
            if (typeError) host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "invalidateSubFramebuffer: attachments must be a sequence.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        var width = WebGlInt(ctx, args, 4);
        var height = WebGlInt(ctx, args, 5);
        if (width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var attachments = new int[numbers.Length];
        for (var i = 0; i < numbers.Length; i++)
        {
            var attachment = unchecked((int)numbers[i]);
            WebGlColorAttachment(s, attachment, out _, out var invalid, out var outOfRange);
            if (invalid) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
            if (outOfRange) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            attachments[i] = attachment;
        }
        gl.InvalidateSubFramebuffer(s.BridgeContextId, target, attachments, WebGlInt(ctx, args, 2), WebGlInt(ctx, args, 3), width, height);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlReadBuffer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "readBuffer requires 1 argument.");
            return JSValueMakeUndefined(ctx);
        }
        var src = WebGlInt(ctx, args, 0);
        if (src is 0 or 0x0405) { gl.ReadBuffer(s.BridgeContextId, src); return JSValueMakeUndefined(ctx); }
        WebGlColorAttachment(s, src, out _, out var invalid, out var outOfRange);
        if (invalid) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (outOfRange) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBound(s, 0x8CAA) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.ReadBuffer(s.BridgeContextId, src);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetInternalformatParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getInternalformatParameter requires 3 arguments.");
            return JSValueMakeNull(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8D41 or 0x0DE1 or 0x8C1A or 0x806F))
        { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var internalformat = WebGlInt(ctx, args, 1);
        if (!WebGlTextureStorageFormat(internalformat) && internalformat is not (0x84F9 or 0x8D00 or 0x8D20))
        { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 2);
        if (pname is not (0x8CAB or 0x9380)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var values = gl.GetInternalformatParameter(s.BridgeContextId, target, internalformat, pname);
        if (pname == 0x9380) return JSValueMakeNumber(ctx, values.Length > 0 ? values[0] : 0);
        var refs = new IntPtr[values.Length];
        for (var i = 0; i < values.Length; i++) refs[i] = JSValueMakeNumber(ctx, values[i]);
        return MakeArray(refs);
    }

    private IntPtr WebGlRenderbufferStorageMultisample(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 5)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "renderbufferStorageMultisample requires 5 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target != 0x8D41) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var samples = WebGlInt(ctx, args, 1);
        var format = WebGlInt(ctx, args, 2);
        if (!WebGlRenderbufferStorageFormat(format)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 3);
        var height = WebGlInt(ctx, args, 4);
        if (samples < 0 || width < 0 || height < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var max = gl.GetParameter(s.BridgeContextId, 0x8D57);
        if (max is not null && samples > max.Int) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBound(s, 0x8CA7) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.RenderbufferStorageMultisample(s.BridgeContextId, target, samples, format, width, height);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlTexStorage2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 5)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texStorage2D requires 5 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x0DE1 or 0x8513)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var levels = WebGlInt(ctx, args, 1);
        var internalformat = WebGlInt(ctx, args, 2);
        if (!WebGlTextureStorageFormat(internalformat)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 3);
        var height = WebGlInt(ctx, args, 4);
        if (levels < 1 || width < 1 || height < 1) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var max = gl.GetParameter(s.BridgeContextId, 0x0D33);
        if (max is not null && (width > max.Int || height > max.Int)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (target == 0x8513 && width != height) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (levels > WebGlMaxLevels(width, height)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.TexStorage2D(s.BridgeContextId, target, levels, internalformat, width, height);
        WebGlDrainDriver(s);
        WebGlNoteTexture(s, target, 0, width, height, internalformat);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlTexStorage3D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 6)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "texStorage3D requires 6 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x806F or 0x8C1A)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var levels = WebGlInt(ctx, args, 1);
        var internalformat = WebGlInt(ctx, args, 2);
        if (!WebGlTextureStorageFormat(internalformat)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var width = WebGlInt(ctx, args, 3);
        var height = WebGlInt(ctx, args, 4);
        var depth = WebGlInt(ctx, args, 5);
        if (levels < 1 || width < 1 || height < 1 || depth < 1) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var max = gl.GetParameter(s.BridgeContextId, target == 0x806F ? 0x8073 : 0x88FF);
        if (max is not null)
        {
            if (target == 0x806F && (width > max.Int || height > max.Int || depth > max.Int)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            if (target == 0x8C1A)
            {
                var max2D = gl.GetParameter(s.BridgeContextId, 0x0D33);
                var max2 = max2D is null ? max.Int : max2D.Int;
                if (width > max2 || height > max2 || depth > max.Int) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
            }
        }
        if (levels > WebGlMaxLevels(width, height, depth)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlBoundTexture(s, target) == 0) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.TexStorage3D(s.BridgeContextId, target, levels, internalformat, width, height, depth);
        WebGlDrainDriver(s);
        WebGlNoteTexture3D(s, target, 0, width, height, depth, internalformat);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetFragDataLocation(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNumber(ctx, -1);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getFragDataLocation requires 2 arguments.");
            return JSValueMakeNumber(ctx, -1);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getFragDataLocation", out var program)) return JSValueMakeNumber(ctx, -1);
        return JSValueMakeNumber(ctx, gl.GetFragDataLocation(s.BridgeContextId, program.Handle, ToManagedString(ctx, args[1]) ?? ""));
    }

    // P2c uniforms. Scalar ui forms take plain numbers; vector and
    // matrix forms slice (srcOffset, srcLength) elements off a typed
    // view or sequence. transpose must be false (INVALID_VALUE).
    private IntPtr WebGlUniformUi(IntPtr ctx, HostFunction host, IntPtr[] args, int count)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < count + 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniform: location and " + count + " value(s) are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (WebGlUniformHandle(ctx, host, s, args[0], out var handle) != 1) return JSValueMakeUndefined(ctx);
        // WebIDL unsigned long wraps silently: negatives, fractions,
        // NaN (to 0), and values past 2^32 all convert, never error.
        var values = new uint[count];
        for (var i = 0; i < count; i++) values[i] = unchecked((uint)ToUint32Long(WebGlNum(ctx, args, 1 + i)));
        gl.UniformU(s.BridgeContextId, handle, values);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlUniformUiv(IntPtr ctx, HostFunction host, IntPtr[] args, int count)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniform: location, data, and optional offsets are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (WebGlUniformHandle(ctx, host, s, args[0], out var handle) != 1) return JSValueMakeUndefined(ctx);
        var numbers = WebGlSliceNumbers(ctx, args[1], args.Length > 2 ? WebGlUintArg(ctx, args, 2) : 0, args.Length > 3 ? WebGlUintArg(ctx, args, 3) : -1, out var typeError);
        if (typeError || numbers is null)
        {
            if (typeError) host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniform: data must be a typed array or sequence.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        if (numbers.Length == 0 || numbers.Length % count != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var values = new uint[numbers.Length];
        for (var i = 0; i < numbers.Length; i++) values[i] = unchecked((uint)ToUint32Long(numbers[i]));
        gl.UniformU(s.BridgeContextId, handle, values);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlUniformMatrixRect(IntPtr ctx, HostFunction host, IntPtr[] args, int cols, int rows)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 4)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniformMatrix: location, transpose, data, and optional offsets are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (WebGlUniformHandle(ctx, host, s, args[0], out var handle) != 1) return JSValueMakeUndefined(ctx);
        if (WebGlBool(ctx, args, 1)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var numbers = WebGlSliceNumbers(ctx, args[2], args.Length > 3 ? WebGlUintArg(ctx, args, 3) : 0, args.Length > 4 ? WebGlUintArg(ctx, args, 4) : -1, out var typeError);
        if (typeError || numbers is null)
        {
            if (typeError) host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniformMatrix: data must be a typed array or sequence.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        var plane = cols * rows;
        if (numbers.Length == 0 || numbers.Length % plane != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var values = new float[numbers.Length];
        for (var i = 0; i < numbers.Length; i++) values[i] = (float)numbers[i];
        gl.UniformMatrixRect(s.BridgeContextId, handle, values, cols, rows, false);
        return JSValueMakeUndefined(ctx);
    }

    // P2c integer attribs. The v forms slice from a view or
    // sequence; the scalar forms take four plain numbers.
    private IntPtr WebGlVertexAttribI(IntPtr ctx, HostFunction host, IntPtr[] args, bool unsigned, bool vector)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var index = WebGlInt(ctx, args, 0);
        if (!WebGlAttribIndex(s, index)) return JSValueMakeUndefined(ctx);
        if (vector)
        {
            if (args.Length < 2)
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "vertexAttrib: values are required.");
                return JSValueMakeUndefined(ctx);
            }
            var numbers = WebGlSliceNumbers(ctx, args[1], 0, 4, out var typeError);
            if (typeError || numbers is null || numbers.Length < 4)
            {
                if (typeError) host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "vertexAttrib: values must be a typed array or sequence of 4.");
                else WebGlError(s, WebGlInvalidValue);
                return JSValueMakeUndefined(ctx);
            }
            if (unsigned)
            {
                var u = new uint[4];
                for (var i = 0; i < 4; i++) u[i] = numbers[i] < 0 || !double.IsFinite(numbers[i]) ? 0 : unchecked((uint)numbers[i]);
                gl.VertexAttribUI4v(s.BridgeContextId, index, u);
            }
            else
            {
                var v = new int[4];
                for (var i = 0; i < 4; i++) v[i] = !double.IsFinite(numbers[i]) ? 0 : unchecked((int)numbers[i]);
                gl.VertexAttribI4v(s.BridgeContextId, index, v);
            }
            return JSValueMakeUndefined(ctx);
        }
        if (args.Length < 5)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "vertexAttrib: index and 4 values are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (unsigned) gl.VertexAttribUI4(s.BridgeContextId, index, unchecked((uint)WebGlUintArg(ctx, args, 1)), unchecked((uint)WebGlUintArg(ctx, args, 2)), unchecked((uint)WebGlUintArg(ctx, args, 3)), unchecked((uint)WebGlUintArg(ctx, args, 4)));
        else gl.VertexAttribI4(s.BridgeContextId, index, WebGlInt(ctx, args, 1), WebGlInt(ctx, args, 2), WebGlInt(ctx, args, 3), WebGlInt(ctx, args, 4));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlVertexAttribIPointer(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 5)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "vertexAttribIPointer requires 5 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var index = WebGlInt(ctx, args, 0);
        if (!WebGlAttribIndex(s, index)) return JSValueMakeUndefined(ctx);
        var size = WebGlInt(ctx, args, 1);
        var type = WebGlInt(ctx, args, 2);
        var stride = WebGlInt(ctx, args, 3);
        var offset = WebGlUintArg(ctx, args, 4);
        if (size is < 1 or > 4) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (type is not (0x1400 or 0x1401 or 0x1402 or 0x1403 or 0x1404 or 0x1405))
        { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (stride < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (!WebGlBoundBuffer(s, 0x8892)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.VertexAttribIPointer(s.BridgeContextId, index, size, type, stride, offset);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlVertexAttribDivisor(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "vertexAttribDivisor requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var index = WebGlInt(ctx, args, 0);
        if (!WebGlAttribIndex(s, index)) return JSValueMakeUndefined(ctx);
        gl.VertexAttribDivisor(s.BridgeContextId, index, WebGlInt(ctx, args, 1));
        return JSValueMakeUndefined(ctx);
    }

    // P2c instanced draws and core drawBuffers. Program and
    // framebuffer readiness reuse the B3f gate; element range checks
    // reuse the buffer-size mirror.
    private IntPtr WebGlDrawArraysInstanced(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 4)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "drawArraysInstanced requires 4 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var mode = WebGlInt(ctx, args, 0);
        var first = WebGlInt(ctx, args, 1);
        var count = WebGlInt(ctx, args, 2);
        var primcount = WebGlInt(ctx, args, 3);
        if (!WebGlDrawMode(mode)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (first < 0 || count < 0 || primcount < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (!WebGlDrawReady(s)) return JSValueMakeUndefined(ctx);
        gl.DrawArraysInstanced(s.BridgeContextId, mode, first, count, primcount);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDrawElementsInstanced(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 5)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "drawElementsInstanced requires 5 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var mode = WebGlInt(ctx, args, 0);
        var count = WebGlInt(ctx, args, 1);
        var type = WebGlInt(ctx, args, 2);
        var offset = WebGlNum(ctx, args, 3);
        var primcount = WebGlInt(ctx, args, 4);
        if (!WebGlDrawMode(mode)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlIndexSize(type) == 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (count < 0 || primcount < 0 || !double.IsFinite(offset) || offset < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (!WebGlDrawReady(s)) return JSValueMakeUndefined(ctx);
        var elements = WebGlBoundBufferObject(s, 0x8893);
        if (elements is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (offset + (double)count * WebGlIndexSize(type) > elements.BufSize) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.DrawElementsInstanced(s.BridgeContextId, mode, count, type, unchecked((long)offset), primcount);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDrawRangeElements(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 6)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "drawRangeElements requires 6 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var mode = WebGlInt(ctx, args, 0);
        var start = ToUint32Long(WebGlNum(ctx, args, 1));
        var end = ToUint32Long(WebGlNum(ctx, args, 2));
        var count = WebGlInt(ctx, args, 3);
        var type = WebGlInt(ctx, args, 4);
        var offset = WebGlNum(ctx, args, 5);
        if (!WebGlDrawMode(mode)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (WebGlIndexSize(type) == 0) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (end < start) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (count < 0 || !double.IsFinite(offset) || offset < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (!WebGlDrawReady(s)) return JSValueMakeUndefined(ctx);
        var elements = WebGlBoundBufferObject(s, 0x8893);
        if (elements is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (offset + (double)count * WebGlIndexSize(type) > elements.BufSize) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.DrawRangeElements(s.BridgeContextId, mode, unchecked((int)start), unchecked((int)end), count, type, unchecked((long)offset));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlDrawBuffers(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1 || !JSValueIsObject(ctx, args[0]))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "drawBuffers requires an array of buffers.");
            return JSValueMakeUndefined(ctx);
        }
        var maxAttachments = WebGlMaxAttachments(s);
        var lengthProp = GetNamedProp(ctx, args[0], "length");
        var length = lengthProp == IntPtr.Zero ? 0 : (int)JSValueToNumber(ctx, lengthProp, out _);
        if (length < 0) length = 0;
        if (length > maxAttachments) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var buffers = new int[length];
        for (var i = 0; i < length; i++)
        {
            var v = JSValueToNumber(ctx, JSObjectGetPropertyAtIndex(ctx, args[0], (uint)i, out _), out _);
            var u = double.IsFinite(v) ? unchecked((uint)Math.Truncate(v)) : 0u;
            if (u != 0 && (u < 0x8CE0 || u >= 0x8CE0 + (uint)maxAttachments))
            { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
            buffers[i] = unchecked((int)u);
        }
        gl.DrawBuffers(s.BridgeContextId, buffers);
        return JSValueMakeUndefined(ctx);
    }

    // P2c clears. values must hold COLOR*4 / DEPTH*1 / STENCIL*1
    // numbers; fi takes a depth float plus a stencil int.
    private IntPtr WebGlClearBuffer(IntPtr ctx, HostFunction host, IntPtr[] args, int kind)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var names = new[] { "clearBufferfv", "clearBufferiv", "clearBufferuiv", "clearBufferfi" };
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", names[kind] + " requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var buffer = WebGlInt(ctx, args, 0);
        var drawbuffer = WebGlInt(ctx, args, 1);
        if (buffer is not (0x1800 or 0x1801 or 0x1802)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (drawbuffer < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (buffer != 0x1800 && drawbuffer != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (buffer == 0x1800 && drawbuffer >= WebGlMaxAttachments(s)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (kind == 3)
        {
            gl.ClearBufferfi(s.BridgeContextId, buffer, drawbuffer, (float)WebGlNum(ctx, args, 2), WebGlInt(ctx, args, 3));
            return JSValueMakeUndefined(ctx);
        }
        var numbers = WebGlSliceNumbers(ctx, args[2], 0, buffer == 0x1800 ? 4 : 1, out var typeError);
        if (typeError || numbers is null || numbers.Length == 0)
        {
            if (typeError) host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", names[kind] + ": values must be a typed array or sequence.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        if (kind == 0)
        {
            var f = new float[numbers.Length];
            for (var i = 0; i < numbers.Length; i++) f[i] = (float)numbers[i];
            gl.ClearBufferfv(s.BridgeContextId, buffer, drawbuffer, f);
        }
        else if (kind == 1)
        {
            var v = new int[numbers.Length];
            for (var i = 0; i < numbers.Length; i++) v[i] = !double.IsFinite(numbers[i]) ? 0 : unchecked((int)numbers[i]);
            gl.ClearBufferiv(s.BridgeContextId, buffer, drawbuffer, v);
        }
        else
        {
            var u = new uint[numbers.Length];
            for (var i = 0; i < numbers.Length; i++) u[i] = numbers[i] < 0 || !double.IsFinite(numbers[i]) ? 0 : unchecked((uint)numbers[i]);
            gl.ClearBufferuiv(s.BridgeContextId, buffer, drawbuffer, u);
        }
        return JSValueMakeUndefined(ctx);
    }

    // P2c queries. At most one query per target is active; deleting
    // an active query ends it first. getQuery answers the active
    // object or null.
    private IntPtr WebGlDeleteQuery(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length == 0 || JSValueIsNull(ctx, args[0]) || JSValueIsUndefined(ctx, args[0])) return JSValueMakeUndefined(ctx);
        if (!WebGlRequireObject(ctx, host, args[0], s, GlObjectKind.Query, false, "deleteQuery")) return JSValueMakeUndefined(ctx);
        var target = WebGlObjectStateOf(args[0])!;
        if (target.Deleted) return JSValueMakeUndefined(ctx);
        var activeTarget = -1;
        foreach (var entry in s.ActiveQueries)
        {
            if (entry.Value == target.Handle) { activeTarget = entry.Key; break; }
        }
        if (activeTarget >= 0)
        {
            gl.EndQuery(s.BridgeContextId, activeTarget);
            s.ActiveQueries.Remove(activeTarget);
        }
        gl.DeleteObject(s.BridgeContextId, GlObjectKind.Query, target.Handle);
        target.Deleted = true;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBeginQuery(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "beginQuery requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8C2F or 0x8D6A or 0x8C88)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (!WebGlRequireObject(ctx, host, args[1], s, GlObjectKind.Query, false, "beginQuery")) return JSValueMakeUndefined(ctx);
        var query = WebGlObjectStateOf(args[1])!;
        if (query.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (s.ActiveQueries.ContainsKey(target)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BeginQuery(s.BridgeContextId, target, query.Handle);
        s.ActiveQueries[target] = query.Handle;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlEndQuery(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "endQuery requires 1 argument.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8C2F or 0x8D6A or 0x8C88)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (!s.ActiveQueries.Remove(target)) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.EndQuery(s.BridgeContextId, target);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetQuery(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getQuery requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8C2F or 0x8D6A or 0x8C88)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (WebGlInt(ctx, args, 1) != 0x8865) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (!s.ActiveQueries.TryGetValue(target, out var handle)) return JSValueMakeNull(ctx);
        return WebGlBindingWrapper(s, GlObjectKind.Query, handle);
    }

    private IntPtr WebGlGetQueryParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getQueryParameter requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlRequireObject(ctx, host, args[0], s, GlObjectKind.Query, false, "getQueryParameter")) return JSValueMakeNull(ctx);
        var query = WebGlObjectStateOf(args[0])!;
        if (query.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        if (pname is not (0x8866 or 0x8867)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        // QUERY_RESULT_AVAILABLE answers a boolean per IDL; the
        // result itself answers an unsigned long.
        if (pname == 0x8867) return JSValueMakeBoolean(ctx, gl.GetQueryObjectuiv(s.BridgeContextId, query.Handle, pname) != 0);
        return JSValueMakeNumber(ctx, gl.GetQueryObjectuiv(s.BridgeContextId, query.Handle, pname));
    }

    // P2c samplers. Float pnames take the f entry, int pnames the i
    // entry; a mismatch is INVALID_OPERATION.
    private static bool WebGlSamplerPname(int pname, out bool isFloat)
    {
        isFloat = pname is 0x813A or 0x813B;
        return pname is 0x2800 or 0x2801 or 0x2802 or 0x2803 or 0x8072 or 0x813A or 0x813B or 0x884C or 0x884D;
    }

    private IntPtr WebGlBindSampler(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindSampler requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var unit = WebGlInt(ctx, args, 0);
        var max = gl.GetParameter(s.BridgeContextId, 0x8B4D);
        if (unit < 0 || (max is not null && unit >= max.Int)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var arg = args[1];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.BindSampler(s.BridgeContextId, unit, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.Sampler, false, "bindSampler")) return JSValueMakeUndefined(ctx);
        var sampler = WebGlObjectStateOf(arg)!;
        if (sampler.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BindSampler(s.BridgeContextId, unit, sampler.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlSamplerParameter(IntPtr ctx, HostFunction host, IntPtr[] args, bool isFloat)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "samplerParameter requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, args[0], s, GlObjectKind.Sampler, false, "samplerParameter")) return JSValueMakeUndefined(ctx);
        var sampler = WebGlObjectStateOf(args[0])!;
        if (sampler.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        if (!WebGlSamplerPname(pname, out var wantFloat)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (isFloat != wantFloat) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (isFloat)
        {
            gl.SamplerParameterf(s.BridgeContextId, sampler.Handle, pname, (float)WebGlNum(ctx, args, 2));
            return JSValueMakeUndefined(ctx);
        }
        var value = WebGlInt(ctx, args, 2);
        switch (pname)
        {
            case 0x2800 when value is not (0x2600 or 0x2601):
            case 0x2801 when value is not (0x2600 or 0x2601 or 0x2700 or 0x2701 or 0x2702 or 0x2703):
            case 0x2802 or 0x2803 or 0x8072 when value is not (0x2901 or 0x812F or 0x8370):
            case 0x884C when value is not (0 or 0x884E):
            case 0x884D when value is not (>= 0x0200 and <= 0x0207):
                WebGlError(s, WebGlInvalidEnum);
                return JSValueMakeUndefined(ctx);
        }
        gl.SamplerParameteri(s.BridgeContextId, sampler.Handle, pname, value);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetSamplerParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getSamplerParameter requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlRequireObject(ctx, host, args[0], s, GlObjectKind.Sampler, false, "getSamplerParameter")) return JSValueMakeNull(ctx);
        var sampler = WebGlObjectStateOf(args[0])!;
        if (sampler.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        if (!WebGlSamplerPname(pname, out _)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var value = gl.GetSamplerParameter(s.BridgeContextId, sampler.Handle, pname);
        if (value is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        return WebGlValueToJs(ctx, value);
    }

    // P2c sync. clientWaitSync is a non-blocking poll: the timeout
    // is forced to zero server-side so the JS thread never blocks
    // inside a wait (named gap). waitSync passes TIMEOUT_IGNORED
    // through to the driver, which waits off the JS thread.
    private IntPtr WebGlFenceSync(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "fenceSync requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (WebGlInt(ctx, args, 0) != 0x9117) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (WebGlInt(ctx, args, 1) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        var handle = gl.FenceSync(s.BridgeContextId, 0x9117, 0);
        if (handle == 0) return JSValueMakeNull(ctx);
        var state = new WebGlObjectState { Owner = s, Kind = GlObjectKind.Sync, Handle64 = handle };
        var hold = GCHandle.Alloc(state);
        var obj = JSObjectMake(context, webglObjectClass, GCHandle.ToIntPtr(hold));
        state.Wrapper = obj;
        s.Objects.Add(state);
        s.Wrappers.Add(obj);
        JSValueProtect(context, obj);
        return obj;
    }

    private bool WebGlSyncArg(IntPtr ctx, HostFunction host, IntPtr arg, WebGlState s, string name, out WebGlObjectState target)
    {
        target = null!;
        if (!JSValueIsObject(ctx, arg) || WebGlObjectStateOf(arg) is not { } found
            || found.IsShader || found.Kind != GlObjectKind.Sync || found.Owner != s)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", name + ": argument is not a WebGLSync from this context.");
            return false;
        }
        target = found;
        return true;
    }

    private IntPtr WebGlIsSync(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null || args.Length == 0) return JSValueMakeBoolean(ctx, false);
        if (!JSValueIsObject(ctx, args[0]) || WebGlObjectStateOf(args[0]) is not { } found
            || found.IsShader || found.Kind != GlObjectKind.Sync || found.Owner != s || found.Deleted)
            return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, gl.IsSync(s.BridgeContextId, found.Handle64));
    }

    private IntPtr WebGlDeleteSync(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length == 0 || JSValueIsNull(ctx, args[0]) || JSValueIsUndefined(ctx, args[0])) return JSValueMakeUndefined(ctx);
        if (!WebGlSyncArg(ctx, host, args[0], s, "deleteSync", out var target)) return JSValueMakeUndefined(ctx);
        if (target.Deleted) return JSValueMakeUndefined(ctx);
        gl.DeleteSync(s.BridgeContextId, target.Handle64);
        target.Deleted = true;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlClientWaitSync(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNumber(ctx, 0x911D);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "clientWaitSync requires 3 arguments.");
            return JSValueMakeNumber(ctx, 0x911D);
        }
        if (!WebGlSyncArg(ctx, host, args[0], s, "clientWaitSync", out var target)) return JSValueMakeNumber(ctx, 0x911D);
        if (target.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNumber(ctx, 0x911D); }
        if (WebGlInt(ctx, args, 1) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNumber(ctx, 0x911D); }
        // W5 non-blocking rule: the page timeout never reaches the
        // driver. The wait always polls with zero, so the client
        // thread never blocks; TIMEOUT_IGNORED callers get a poll
        // result, not a wait.
        return JSValueMakeNumber(ctx, gl.ClientWaitSync(s.BridgeContextId, target.Handle64, 0, 0));
    }

    private IntPtr WebGlWaitSync(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "waitSync requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlSyncArg(ctx, host, args[0], s, "waitSync", out var target)) return JSValueMakeUndefined(ctx);
        if (target.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (WebGlInt(ctx, args, 1) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (WebGlNum(ctx, args, 2) != -1) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.WaitSync(s.BridgeContextId, target.Handle64, 0, -1);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetSyncParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getSyncParameter requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlSyncArg(ctx, host, args[0], s, "getSyncParameter", out var target)) return JSValueMakeNull(ctx);
        if (target.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 1);
        if (pname is not (0x9112 or 0x9113 or 0x9114 or 0x9115)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        return JSValueMakeNumber(ctx, gl.GetSyncParameter(s.BridgeContextId, target.Handle64, pname));
    }

    // P2c transform feedback. Only one capture runs at a time per
    // context; pause and resume track the paused flag.
    private IntPtr WebGlBindTransformFeedback(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindTransformFeedback requires 2 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (WebGlInt(ctx, args, 0) != 0x8E22) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var arg = args[1];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.BindTransformFeedback(s.BridgeContextId, 0x8E22, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.TransformFeedback, false, "bindTransformFeedback")) return JSValueMakeUndefined(ctx);
        var tf = WebGlObjectStateOf(arg)!;
        if (tf.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BindTransformFeedback(s.BridgeContextId, 0x8E22, tf.Handle);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBeginTransformFeedback(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "beginTransformFeedback requires 1 argument.");
            return JSValueMakeUndefined(ctx);
        }
        var mode = WebGlInt(ctx, args, 0);
        if (mode is not (0x0000 or 0x0001 or 0x0004)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        if (s.TransformFeedbackActive) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        var current = gl.GetParameter(s.BridgeContextId, 0x8B8D);
        var live = false;
        if (current is not null && current.Int != 0)
        {
            var handle = unchecked((int)current.Int);
            foreach (var o in s.Objects)
            {
                if (!o.IsShader && o.Kind == GlObjectKind.Program && o.Handle == handle && o.Owner == s && !o.Deleted)
                { live = true; break; }
            }
        }
        if (!live) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BeginTransformFeedback(s.BridgeContextId, mode);
        s.TransformFeedbackActive = true;
        s.TransformFeedbackPaused = false;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlEndTransformFeedback(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (!s.TransformFeedbackActive) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.EndTransformFeedback(s.BridgeContextId);
        s.TransformFeedbackActive = false;
        s.TransformFeedbackPaused = false;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlPauseTransformFeedback(IntPtr ctx, HostFunction host, IntPtr[] args, bool resume)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (!s.TransformFeedbackActive || s.TransformFeedbackPaused == !resume)
        { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (resume) gl.ResumeTransformFeedback(s.BridgeContextId);
        else gl.PauseTransformFeedback(s.BridgeContextId);
        s.TransformFeedbackPaused = !resume;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlTransformFeedbackVaryings(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "transformFeedbackVaryings requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "transformFeedbackVaryings", out var program)) return JSValueMakeUndefined(ctx);
        if (program.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        if (!JSValueIsObject(ctx, args[1]))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "transformFeedbackVaryings: varyings must be a sequence.");
            return JSValueMakeUndefined(ctx);
        }
        var bufferMode = WebGlInt(ctx, args, 2);
        if (bufferMode is not (0x8C8C or 0x8C8D)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var lengthProp = GetNamedProp(ctx, args[1], "length");
        var length = lengthProp == IntPtr.Zero ? -1 : (int)JSValueToNumber(ctx, lengthProp, out _);
        if (length < 0)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "transformFeedbackVaryings: varyings must be a sequence.");
            return JSValueMakeUndefined(ctx);
        }
        var varyings = new string[length];
        for (var i = 0; i < length; i++)
            varyings[i] = ToManagedString(ctx, JSObjectGetPropertyAtIndex(ctx, args[1], (uint)i, out _)) ?? "";
        gl.TransformFeedbackVaryings(s.BridgeContextId, program.Handle, varyings, bufferMode);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlActiveInfoObject(IntPtr ctx, WebGlState s, GlActiveInfo info)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        s.Wrappers.Add(obj);
        SetProp(obj, "size", JSValueMakeNumber(ctx, info.Size));
        SetProp(obj, "type", JSValueMakeNumber(ctx, info.Type));
        SetProp(obj, "name", MakeString(ctx, info.Name));
        return obj;
    }

    private IntPtr WebGlGetTransformFeedbackVarying(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getTransformFeedbackVarying requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getTransformFeedbackVarying", out var program)) return JSValueMakeNull(ctx);
        var index = WebGlInt(ctx, args, 1);
        var total = gl.GetProgramParameter(s.BridgeContextId, program.Handle, 0x8C83);
        if (index < 0 || index >= total) return JSValueMakeNull(ctx);
        var info = gl.GetTransformFeedbackVarying(s.BridgeContextId, program.Handle, index);
        if (info is null) return JSValueMakeNull(ctx);
        return WebGlActiveInfoObject(ctx, s, info);
    }

    // P2c uniform buffer bindings. TF binding points are 0..3 (the
    // ES3 minimum; named judgment); UBO points come from
    // MAX_UNIFORM_BUFFER_BINDINGS.
    private IntPtr WebGlBindBufferBase(IntPtr ctx, HostFunction host, IntPtr[] args, bool range)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        var name = range ? "bindBufferRange" : "bindBufferBase";
        if (args.Length < (range ? 5 : 3))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", name + " requires " + (range ? 5 : 3) + " arguments.");
            return JSValueMakeUndefined(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8C8E or 0x8A11)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeUndefined(ctx); }
        var index = WebGlInt(ctx, args, 1);
        if (index < 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (target == 0x8C8E)
        {
            if (index >= 4) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        }
        else
        {
            var max = gl.GetParameter(s.BridgeContextId, 0x8A2F);
            if (max is not null && index >= max.Int) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        }
        var arg = args[2];
        var handle = 0;
        if (!JSValueIsNull(ctx, arg) && !JSValueIsUndefined(ctx, arg))
        {
            if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.Buffer, false, name)) return JSValueMakeUndefined(ctx);
            var buffer = WebGlObjectStateOf(arg)!;
            if (buffer.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
            handle = buffer.Handle;
        }
        if (!range)
        {
            gl.BindBufferBase(s.BridgeContextId, target, index, handle);
            return JSValueMakeUndefined(ctx);
        }
        var offset = WebGlNum(ctx, args, 3);
        var sizeNum = WebGlNum(ctx, args, 4);
        if (!double.IsFinite(offset) || offset < 0 || !double.IsFinite(sizeNum) || sizeNum <= 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var size = (long)Math.Truncate(sizeNum);
        if (target == 0x8A11)
        {
            var align = gl.GetParameter(s.BridgeContextId, 0x8A34);
            var granularity = align is null || align.Int <= 0 ? 1 : align.Int;
            if ((long)offset % granularity != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        }
        gl.BindBufferRange(s.BridgeContextId, target, index, handle, unchecked((long)offset), size);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetIndexedParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getIndexedParameter requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        var target = WebGlInt(ctx, args, 0);
        if (target is not (0x8C84 or 0x8C85 or 0x8C8F or 0x8A29 or 0x8A2A or 0x8A28 or 0x8919)) { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var index = ToUint32Long(WebGlNum(ctx, args, 1));
        if (target is 0x8C84 or 0x8C85 or 0x8C8F)
        {
            if (index >= 4) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        }
        else if (target is 0x8A29 or 0x8A2A or 0x8A28)
        {
            var max = gl.GetParameter(s.BridgeContextId, 0x8A2F);
            if (max is not null && index >= max.Int) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        }
        else
        {
            var units = gl.GetParameter(s.BridgeContextId, 0x8B4D);
            if (units is not null && index >= units.Int) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        }
        var raw = gl.GetIndexedParameter(s.BridgeContextId, target, unchecked((int)index));
        if (target == 0x8C8F) return WebGlBindingWrapper(s, GlObjectKind.TransformFeedback, raw);
        if (target == 0x8A28) return WebGlBindingWrapper(s, GlObjectKind.Buffer, raw);
        if (target == 0x8919) return WebGlBindingWrapper(s, GlObjectKind.Sampler, raw);
        return JSValueMakeNumber(ctx, raw);
    }

    private IntPtr WebGlGetUniformIndices(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getUniformIndices requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getUniformIndices", out var program)) return JSValueMakeNull(ctx);
        if (!JSValueIsObject(ctx, args[1]))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getUniformIndices: names must be a sequence.");
            return JSValueMakeNull(ctx);
        }
        var lengthProp = GetNamedProp(ctx, args[1], "length");
        var length = lengthProp == IntPtr.Zero ? -1 : (int)JSValueToNumber(ctx, lengthProp, out _);
        if (length < 0)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getUniformIndices: names must be a sequence.");
            return JSValueMakeNull(ctx);
        }
        var names = new string[length];
        for (var i = 0; i < length; i++)
            names[i] = ToManagedString(ctx, JSObjectGetPropertyAtIndex(ctx, args[1], (uint)i, out _)) ?? "";
        var indices = gl.GetUniformIndices(s.BridgeContextId, program.Handle, names);
        var refs = new IntPtr[indices.Length];
        for (var i = 0; i < indices.Length; i++) refs[i] = JSValueMakeNumber(ctx, indices[i]);
        return MakeArray(refs);
    }

    private IntPtr WebGlGetActiveUniforms(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getActiveUniforms requires 3 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getActiveUniforms", out var program)) return JSValueMakeNull(ctx);
        var numbers = WebGlSliceNumbers(ctx, args[1], 0, -1, out var typeError);
        if (typeError || numbers is null)
        {
            if (typeError) host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getActiveUniforms: indices must be a Uint32List.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeNull(ctx);
        }
        var pname = WebGlInt(ctx, args, 2);
        if (pname is not (0x8A37 or 0x8A38 or 0x8A3A or 0x8A3B or 0x8A3C or 0x8A3D or 0x8A3E))
        { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        var total = gl.GetProgramParameter(s.BridgeContextId, program.Handle, 0x8A36);
        var indices = new uint[numbers.Length];
        for (var i = 0; i < numbers.Length; i++)
        {
            var v = numbers[i];
            if (!double.IsFinite(v) || v < 0 || v > 4294967295.0 || v >= total)
            { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
            indices[i] = unchecked((uint)v);
        }
        var values = gl.GetActiveUniforms(s.BridgeContextId, program.Handle, indices, pname);
        var refs = new IntPtr[values.Length];
        for (var i = 0; i < values.Length; i++) refs[i] = JSValueMakeNumber(ctx, values[i]);
        return MakeArray(refs);
    }

    private IntPtr WebGlGetUniformBlockIndex(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNumber(ctx, 0xFFFFFFFF);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getUniformBlockIndex requires 2 arguments.");
            return JSValueMakeNumber(ctx, 0xFFFFFFFF);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getUniformBlockIndex", out var program)) return JSValueMakeNumber(ctx, 0xFFFFFFFF);
        return JSValueMakeNumber(ctx, gl.GetUniformBlockIndex(s.BridgeContextId, program.Handle, ToManagedString(ctx, args[1]) ?? ""));
    }

    private IntPtr WebGlGetActiveUniformBlockParameter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getActiveUniformBlockParameter requires 3 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getActiveUniformBlockParameter", out var program)) return JSValueMakeNull(ctx);
        var block = WebGlInt(ctx, args, 1);
        var total = gl.GetProgramParameter(s.BridgeContextId, program.Handle, 0x8A36);
        if (block < 0 || block >= total) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        var pname = WebGlInt(ctx, args, 2);
        if (pname is not (0x8A3F or 0x8A40 or 0x8A42 or 0x8A43 or 0x8A44 or 0x8A46))
        { WebGlError(s, WebGlInvalidEnum); return JSValueMakeNull(ctx); }
        if (pname == 0x8A43)
        {
            var count = gl.GetActiveUniformBlockParameter(s.BridgeContextId, program.Handle, block, 0x8A42);
            var values = gl.GetActiveUniformBlockIndices(s.BridgeContextId, program.Handle, block, count);
            var refs = new IntPtr[values.Length];
            for (var i = 0; i < values.Length; i++) refs[i] = JSValueMakeNumber(ctx, values[i]);
            return MakeArray(refs);
        }
        return JSValueMakeNumber(ctx, gl.GetActiveUniformBlockParameter(s.BridgeContextId, program.Handle, block, pname));
    }

    private IntPtr WebGlGetActiveUniformBlockName(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getActiveUniformBlockName requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getActiveUniformBlockName", out var program)) return JSValueMakeNull(ctx);
        var block = WebGlInt(ctx, args, 1);
        var total = gl.GetProgramParameter(s.BridgeContextId, program.Handle, 0x8A36);
        if (block < 0 || block >= total) { WebGlError(s, WebGlInvalidValue); return JSValueMakeNull(ctx); }
        var name = gl.GetActiveUniformBlockName(s.BridgeContextId, program.Handle, block);
        if (name is null) return JSValueMakeNull(ctx);
        return MakeString(ctx, name);
    }

    private IntPtr WebGlUniformBlockBinding(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniformBlockBinding requires 3 arguments.");
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "uniformBlockBinding", out var program)) return JSValueMakeUndefined(ctx);
        var block = ToUint32Long(WebGlNum(ctx, args, 1));
        var total = gl.GetProgramParameter(s.BridgeContextId, program.Handle, 0x8A36);
        if (block >= (long)total) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var binding = ToUint32Long(WebGlNum(ctx, args, 2));
        var max = gl.GetParameter(s.BridgeContextId, 0x8A2F);
        if (max is not null && binding >= max.Int) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.UniformBlockBinding(s.BridgeContextId, program.Handle, unchecked((int)block), unchecked((int)binding));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlBindVertexArray(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "bindVertexArray requires 1 argument.");
            return JSValueMakeUndefined(ctx);
        }
        var arg = args[0];
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg))
        {
            gl.BindVertexArray(s.BridgeContextId, 0);
            return JSValueMakeUndefined(ctx);
        }
        if (!WebGlRequireObject(ctx, host, arg, s, GlObjectKind.VertexArray, false, "bindVertexArray")) return JSValueMakeUndefined(ctx);
        var vao = WebGlObjectStateOf(arg)!;
        if (vao.Deleted) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeUndefined(ctx); }
        gl.BindVertexArray(s.BridgeContextId, vao.Handle);
        return JSValueMakeUndefined(ctx);
    }

    // Resolves a (program, location) pair for uniform calls. Returns
    // 0 with a staged TypeError, 1 with the GL location handle, or 2
    // with a recorded INVALID_OPERATION (unknown or stale location,
    // or a location from another program).
    private int WebGlUniformHandle(IntPtr ctx, HostFunction host, WebGlState s, IntPtr locationArg, out int handle)
    {
        handle = 0;
        if (!JSValueIsObject(ctx, locationArg))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniform: location must be a WebGLUniformLocation.");
            return 0;
        }
        // The location wrapper carries its program (UniformLocationInfo
        // is per-context, and locations are purged with their program),
        // so the IDL (location, values) shape needs no program argument.
        if (!s.UniformLocationInfo.TryGetValue(locationArg, out var info))
        {
            WebGlError(s, WebGlInvalidOperation);
            return 2;
        }
        handle = info.Handle;
        return 1;
    }

    private IntPtr WebGlUniform(IntPtr ctx, HostFunction host, IntPtr[] args, int count, bool isFloat)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < count + 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniform: location and " + count + " value(s) are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (WebGlUniformHandle(ctx, host, s, args[0], out var handle) != 1) return JSValueMakeUndefined(ctx);
        if (isFloat)
        {
            var values = new float[count];
            for (var i = 0; i < count; i++) values[i] = (float)WebGlNum(ctx, args, 1 + i);
            gl.Uniform(s.BridgeContextId, handle, values);
        }
        else
        {
            var values = new int[count];
            for (var i = 0; i < count; i++) values[i] = WebGlInt(ctx, args, 1 + i);
            gl.UniformI(s.BridgeContextId, handle, values);
        }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlUniformV(IntPtr ctx, HostFunction host, IntPtr[] args, int count, bool isFloat)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniform: location and values are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (WebGlUniformHandle(ctx, host, s, args[0], out var handle) != 1) return JSValueMakeUndefined(ctx);
        // Int32List is the sequence-or-Int32Array union; its typed
        // id is 2 in the same C-API order that fixes Float32Array at
        // 7 (already relied on for vertexAttrib*v).
        var values = WebGlNumbers(ctx, args[1], count, isFloat ? 7 : 2, out var typeError);
        if (values is null)
        {
            if (typeError)
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniform: values must be a sequence or typed array.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        if (values.Length == 0 || values.Length % count != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        if (isFloat) gl.Uniform(s.BridgeContextId, handle, values);
        else
        {
            var ints = new int[values.Length];
            for (var i = 0; i < values.Length; i++) ints[i] = ToInt32(values[i]);
            gl.UniformI(s.BridgeContextId, handle, ints);
        }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlUniformMatrix(IntPtr ctx, HostFunction host, IntPtr[] args, int dim)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeUndefined(ctx);
        if (args.Length < 3)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniformMatrix: location, transpose and values are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (WebGlUniformHandle(ctx, host, s, args[0], out var handle) != 1) return JSValueMakeUndefined(ctx);
        if (WebGlBool(ctx, args, 1)) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        var values = WebGlNumbers(ctx, args[2], dim * dim, 7, out var typeError);
        if (values is null)
        {
            if (typeError)
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "uniformMatrix: values must be a Float32Array or a sequence of numbers.");
            else WebGlError(s, WebGlInvalidValue);
            return JSValueMakeUndefined(ctx);
        }
        if (values.Length == 0 || values.Length % (dim * dim) != 0) { WebGlError(s, WebGlInvalidValue); return JSValueMakeUndefined(ctx); }
        gl.UniformMatrix(s.BridgeContextId, handle, values, dim, false);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WebGlGetUniform(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not WebGlState s || gl is null) return JSValueMakeNull(ctx);
        if (args.Length < 2)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getUniform requires 2 arguments.");
            return JSValueMakeNull(ctx);
        }
        if (!WebGlProgramArg(ctx, host, args[0], s, "getUniform", out var program)) return JSValueMakeNull(ctx);
        var locationArg = args[1];
        if (!JSValueIsObject(ctx, locationArg))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getUniform: location must be a WebGLUniformLocation.");
            return JSValueMakeNull(ctx);
        }
        if (!s.UniformLocationInfo.TryGetValue(locationArg, out var info) || info.Program != program.Handle)
        {
            WebGlError(s, WebGlInvalidOperation);
            return JSValueMakeNull(ctx);
        }
        var value = gl.GetUniform(s.BridgeContextId, info.Program, info.Handle);
        if (value is null) { WebGlError(s, WebGlInvalidOperation); return JSValueMakeNull(ctx); }
        return WebGlValueToJs(ctx, value);
    }
}
