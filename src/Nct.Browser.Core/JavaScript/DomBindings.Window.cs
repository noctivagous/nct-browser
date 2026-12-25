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

    

    private static IntPtr GetNavigatorCookieEnabled(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, BindingsOfObject(obj)?.cookies is not null);
    }

    private static bool SetDocumentCookie(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var bindings = target?.Bindings;
        if (bindings?.cookies is { } jar && target is not null && bindings.BaseUrlString(target) is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && ToManagedString(ctx, value) is { } cookie)
            jar.SetDocumentCookie(uri, cookie);
        return true;
    }

    // ---- timers and host functions -------------------------------------------

    private IntPtr CreateHostFunctionClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NctHostFunction"),
            callAsFunction = Marshal.GetFunctionPointerForDelegate(callHostFunction),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr MakeHostFunction(string name, object? state = null)
    {
        var hostRecord = new HostFunction(this, name) { State = state };
        var handle = GCHandle.Alloc(hostRecord);
        var obj = JSObjectMake(context, hostFunctionClass, GCHandle.ToIntPtr(handle));
        hostRecord.Object = obj;
        TraceMt($"makehost {name} obj=0x{obj:X} handle=0x{GCHandle.ToIntPtr(handle):X}");
        // A callable class instance does not inherit Function.prototype
        // on this JavaScriptCore build, so .bind/.call/.apply read as
        // undefined on every host function — Tom's Hardware died on
        // crypto.randomUUID.bind. The host-function class carries no
        // static values or functions, so setting the prototype cannot
        // drop a static table (the hazard recorded at MakeWrapper).
        if (functionPrototype == IntPtr.Zero) functionPrototype = EvaluateFunction("(Function.prototype)");
        if (functionPrototype != IntPtr.Zero) JSObjectSetPrototype(context, obj, functionPrototype);
        JSValueProtect(context, obj);
        hostFunctionObjects.Add(obj);
        return obj;
    }

    private static IntPtr CallHostFunction(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var priv = JSObjectGetPrivate(function);
        if (priv == IntPtr.Zero)
        {
            if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"hostcall ENTRY function=0x{function:X} callCtx=0x{ctx:X} PRIVATE-DATA-ZERO (silent return)");
            return JSValueMakeUndefined(ctx);
        }
        // Validate BEFORE dereferencing the handle (native
        // lifetime investigation): the allocation record must
        // name exactly this private-data value for this object.
        // Only then is the handle known to belong to a live
        // allocation owned by this object, and resolving its
        // target safe. A mismatch means stale or recycled
        // private data; dropping the call is the safe failure.
        if (!IsLivePrivateData(function, priv))
        {
            if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"hostcall ENTRY function=0x{function:X} STALE PRIVATE DATA (no live allocation record); call dropped");
            return JSValueMakeUndefined(ctx);
        }
        var host = (HostFunction)GCHandle.FromIntPtr(priv).Target!;
        var bindings = host.Bindings;
        bindings.TraceMt($"hostcall {host.Name} function=0x{function:X} disposed={bindings.disposed}");
        if (host.Object != function)
        {
            // Private-data cross-talk (stage-4): the handle in this
            // object's slot resolves to a record created for a
            // different object. Dropping the call is the safe
            // failure; dispatching would run the wrong handler with
            // this call's arguments (a queueMicrotask callback was
            // consumed as an AbortSignal.abort reason this way).
            if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"hostcall {host.Name} function=0x{function:X} IDENTITY MISMATCH (record object=0x{host.Object:X}); call dropped");
            return JSValueMakeUndefined(ctx);
        }
        if (bindings.disposed) return JSValueMakeUndefined(ctx);
        var args = new IntPtr[count];
        for (nuint i = 0; i < count; i++) args[i] = Marshal.ReadIntPtr(arguments, (int)i * IntPtr.Size);
        if (host.Name == "storageLengthGet") return bindings.StorageLengthGet(ctx, thisObject, out exception);
        if (host.Name == "styleCssTextGet") return bindings.StyleCssTextGet(ctx, thisObject, out exception);
        if (host.Name == "styleCssTextSet") return bindings.StyleCssTextSet(ctx, thisObject, args, out exception);
        if (host.Name == "styleLengthGet") return bindings.StyleLengthGet(ctx, thisObject, out exception);
        if (host.Name == "styleParentRuleGet") return bindings.StyleParentRuleGet(ctx, thisObject, out exception);
        if (host.Name == "styleCssFloatGet") return bindings.StyleCssFloatGet(ctx, thisObject, out exception);
        if (host.Name == "styleCssFloatSet") return bindings.StyleCssFloatSet(ctx, thisObject, args, out exception);
        if (host.Name == "internalsValidityGet") return bindings.InternalsValidityGet(ctx, thisObject, out exception);
        if (host.Name == "internalsValidationMessageGet") return bindings.InternalsValidationMessageGet(ctx, thisObject, out exception);
        if (host.Name == "internalsFormGet") return bindings.InternalsFormGet(ctx, thisObject, out exception);
        if (host.Name == "internalsWillValidateGet") return bindings.InternalsWillValidateGet(ctx, thisObject, out exception);
        if (host.Name == "internalsLabelsGet") return bindings.InternalsLabelsGet(ctx, thisObject, out exception);
        if (host.Name == "internalsShadowRootGet") return bindings.InternalsShadowRootGet(ctx, thisObject, out exception);
        if (host.Name == "internalsCheckValidity") return bindings.InternalsCheckValidity(ctx, thisObject, args, out exception);
        if (host.Name == "internalsReportValidity") return bindings.InternalsReportValidity(ctx, thisObject, args, out exception);
        if (host.Name == "internalsSetValidity") return bindings.InternalsSetValidity(ctx, thisObject, args, out exception);
        if (host.Name == "internalsSetFormValue") return bindings.InternalsSetFormValue(ctx, thisObject, args, out exception);
        if (host.Name == "domParserParse") return bindings.ParseFromStringCall(ctx, thisObject, args, out exception);
        if (host.Name.StartsWith("media", StringComparison.Ordinal)) return bindings.MediaHostDispatch(ctx, host, thisObject, args);
        if (host.Name.StartsWith("storage.", StringComparison.Ordinal)) return bindings.StorageDispatch(ctx, host.Name, thisObject, args, out exception);
        if (host.Name == "makeTextDecoder") return bindings.MakeTextDecoderObject(ctx, args, out exception);
        if (host.Name == "makeIntersectionObserver") return bindings.MakeIntersectionObserverObject(ctx, args, out exception);
        if (host.Name.StartsWith("makeCtor.", StringComparison.Ordinal)) return bindings.ConstructFromHost(ctx, host, args, out exception);
        if (host.Name.StartsWith("metric.", StringComparison.Ordinal)) return JSValueMakeNumber(ctx, bindings.ViewportMetric(host.Name[7..]));
        if (host.Name.StartsWith("base64.", StringComparison.Ordinal) || host.Name.StartsWith("perf.", StringComparison.Ordinal) || host.Name.StartsWith("crypto.", StringComparison.Ordinal))
            return bindings.PlatformDispatch(ctx, host.Name, args, out exception);
        // Lost-context guard: while the context is lost the IDL
        // pre-dispatch rule answers default return values with no
        // error and no implementation call. Nullable and any returns
        // answer null; the IDL-exempt entries run normally; locations
        // answer -1, offsets and the block index answer 0, booleans
        // answer false, and the framebuffer reads unsupported.
        if (host.Name.StartsWith("webgl", StringComparison.Ordinal)
            && host.Name is not ("webglGetError" or "webglIsContextLost" or "webglLoseContext" or "webglRestoreContext")
            && host.State is WebGlState lost && lost.ContextLost)
        {
            if (host.Name is "webglGetAttribLocation" or "webglGetFragDataLocation") return JSValueMakeNumber(ctx, -1);
            if (host.Name is "webglGetVertexAttribOffset" or "webglGetUniformBlockIndex") return JSValueMakeNumber(ctx, 0);
            if (host.Name is "webglIsBuffer" or "webglIsEnabled" or "webglIsFramebuffer" or "webglIsProgram"
                or "webglIsRenderbuffer" or "webglIsShader" or "webglIsTexture" or "webglIsQuery" or "webglIsSampler"
                or "webglIsTransformFeedback" or "webglIsVertexArray" or "webglIsSync") return JSValueMakeBoolean(ctx, false);
            if (host.Name == "webglCheckFramebufferStatus") return JSValueMakeNumber(ctx, 0x8CDD);
            if (host.Name is
                "webglGetContextAttributes" or "webglGetSupportedExtensions" or "webglGetExtension" or
                "webglGetInternalformatParameter" or "webglGetUniformIndices" or "webglGetActiveUniforms" or
                "webglGetActiveUniformBlockParameter" or "webglGetActiveUniformBlockName" or
                "webglGetIndexedParameter" or "webglGetUniform" or "webglGetUniformLocation" or
                "webglGetActiveAttrib" or "webglGetActiveUniform" or "webglGetShaderPrecisionFormat" or
                "webglGetProgramInfoLog" or "webglGetShaderInfoLog" or
                "webglGetTransformFeedbackVarying" or "webglGetParameter" or "webglGetShaderParameter" or
                "webglGetProgramParameter" or "webglGetBufferParameter" or "webglGetRenderbufferParameter" or
                "webglGetTexParameter" or "webglGetFramebufferAttachmentParameter" or "webglGetVertexAttrib" or
                "webglGetSyncParameter" or "webglGetQueryParameter" or "webglGetQuery" or
                "webglGetSamplerParameter" or "webglFenceSync" or
                "webglCreateBuffer" or "webglCreateFramebuffer" or "webglCreateRenderbuffer" or
                "webglCreateTexture" or "webglCreateProgram" or "webglCreateShader" or
                "webglCreateQuery" or "webglCreateSampler" or "webglCreateTransformFeedback" or
                "webglCreateVertexArray") return JSValueMakeNull(ctx);
            return JSValueMakeUndefined(ctx);
        }
        var result = host.Name switch
        {
            "constructEventTarget" => bindings.ConstructEventTargetFromHost(ctx, args),
            "setTimeout" => bindings.StartTimer(ctx, args, interval: false),
            "setInterval" => bindings.StartTimer(ctx, args, interval: true),
            "clearTimeout" or "clearInterval" => bindings.StopTimer(ctx, args),
            "AbortSignal.abort" => bindings.AbortSignalStatic(ctx, args),
            "AbortSignal.timeout" => bindings.AbortSignalTimeout(ctx, args),
            "performanceNow" => JSValueMakeNumber(ctx, bindings.clock.Elapsed.TotalMilliseconds),
            "locationAccessorGet" => bindings.LocationAccessorGet(),
            "locationAccessorSet" => bindings.LocationAccessorSet(ctx, args),
            "namedAccessGetter" => bindings.NamedAccessGetter(ctx, host),
            "namedAccessSetter" => bindings.NamedAccessSetter(ctx, host, args),
            "mutationDeliver" => bindings.DeliverMutations(ctx, host),
            "interfaceHasInstance" => bindings.InterfaceHasInstance(ctx, thisObject, args),
            "constructEventHost" => bindings.ConstructEventFromHost(ctx, args),
            "matchMedia" => bindings.MatchMedia(ctx, args),
            "constructPromiseRejectionEvent" => bindings.ConstructPromiseRejectionEventFromHost(ctx, args),
            "unhandledRejectionNotify" => bindings.UnhandledRejectionNotify(ctx, args),
            "windowHandlerGet" => bindings.WindowHandlerGet(ctx, args),
            "windowHandlerSet" => bindings.WindowHandlerSet(ctx, args),
            "constructTextHost" => bindings.ConstructTextFromHost(ctx, args),
            "constructCommentHost" => bindings.ConstructCommentFromHost(ctx, args),
            "constructCssStyleSheetHost" => bindings.ConstructCssStyleSheetFromHost(ctx, args),
            "constructHTMLElementHost" => bindings.ConstructHTMLElementFromHost(ctx, args),
            "customElements.define" => bindings.CustomElementsDefine(ctx, args, out exception),
            "customElements.get" => bindings.CustomElementsGet(ctx, args),
            "customElements.whenDefined" => bindings.CustomElementsWhenDefined(ctx, args),
            "makeTextEncoder" => bindings.MakeTextEncoderObject(ctx),
            "makeXhr" => bindings.MakeXhrObject(ctx),
            "makePath2D" => bindings.CanvasMakePath2D(ctx, host, args),
            "makeImageData" => bindings.CanvasMakeImageData(ctx, host, args),
            "makeResizeObserver" => bindings.MakeResizeObserverObject(ctx, args),
            "windowPostMessage" => bindings.PostMessage(ctx, args, out exception),
            "windowOnMessageGet" => bindings.WindowOnMessageGet(),
            "windowOnMessageSet" => bindings.WindowOnMessageSet(ctx, args),
            "windowOnMessageErrorGet" => bindings.WindowOnMessageErrorGet(),
            "windowOnMessageErrorSet" => bindings.WindowOnMessageErrorSet(ctx, args),
            "workerOnPropGet" => bindings.WorkerOnPropGet(host, args),
            "workerOnPropSet" => bindings.WorkerOnPropSet(host, args),
            "swOnPropGet" => bindings.SwOnPropGet(host, args),
            "swOnPropSet" => bindings.SwOnPropSet(host, args),
            "swPromiseExecutor" => CallSwPromiseExecutor(ctx, function, thisObject, count, arguments, out exception),
            "requestAnimationFrame" => bindings.RequestAnimationFrame(ctx, args),
            "cancelAnimationFrame" => bindings.CancelAnimationFrame(ctx, args),
            "postHostTask" => bindings.PostHostTask(ctx, args),
            "queueMicrotask" => bindings.QueueMicrotaskNative(ctx, args, out exception),
            "cloneHostValue" => bindings.CloneHostValue(ctx, args),
            "transportHostEncode" => bindings.TransportHostEncode(ctx, args),
            "transportHostDecode" => bindings.TransportHostDecode(ctx, args),
            "portCreatePair" => bindings.PortCreatePair(ctx),
            "portTarget" => bindings.PortTarget(ctx, args),
            "portPost" => bindings.PortPost(ctx, args),
            "portTransferPrepare" => bindings.PortTransferPrepare(ctx, args),
            "portAdopt" => bindings.PortAdopt(ctx, args),
            "portRegister" => bindings.PortRegister(ctx, args),
            "portStart" => bindings.PortStart(ctx, args),
            "portClose" => bindings.PortClose(ctx, args),
            "adoptedCheck" => bindings.AdoptedCheckValue(ctx, args, out exception),
            "adoptedCommit" => bindings.AdoptedCommitList(ctx, args, out exception),
            "adoptedSnapshot" => bindings.AdoptedSnapshotForScope(ctx, args, out exception),

            "makeFormData" => bindings.MakeFormDataObject(ctx, args, out exception),
            "makeBlob" => bindings.MakeBlobFromHost(ctx, args, out exception),
            "makeXPathEvaluator" => bindings.MakeXPathEvaluatorFromHost(ctx, args, out exception),
            "idb.keyRangeOnly" => bindings.IdbKeyRangeOnly(ctx, args, out exception),
            "idb.keyRangeLowerBound" => bindings.IdbKeyRangeLowerBound(ctx, args, out exception),
            "idb.keyRangeUpperBound" => bindings.IdbKeyRangeUpperBound(ctx, args, out exception),
            "idb.keyRangeBound" => bindings.IdbKeyRangeBound(ctx, args, out exception),
            "makeFile" => bindings.MakeFileFromHost(ctx, args, out exception),
            "makeFileReader" => bindings.MakeFileReaderObject(ctx),
            "makeDataTransfer" => bindings.MakeDataTransferObject(ctx),
            "urlCanParse" => bindings.UrlCanParse(ctx, args, out exception),
            "urlParse" => bindings.UrlParse(ctx, args, out exception),
            "urlCreateObjectURL" => bindings.UrlCreateObjectURL(ctx, args, out exception),
            "urlRevokeObjectURL" => bindings.UrlRevokeObjectURL(ctx, args, out exception),
            "getSelection" => bindings.MakeSelectionObject(),
            "getComputedStyle" => bindings.CallGetComputedStyle(ctx, args),
        "computedGetPropertyValue" => bindings.CallComputedGetPropertyValue(ctx, args),
                "styleSetPropertyCall" => bindings.CallStyleSetProperty(ctx, args),
                "styleGetPropertyValueCall" => bindings.CallStyleGetPropertyValue(ctx, args),
                "styleGetPropertyPriorityCall" => bindings.CallStyleGetPropertyPriority(ctx, args),
                "styleRemovePropertyCall" => bindings.CallStyleRemoveProperty(ctx, args),
                "styleItemCall" => bindings.CallStyleItem(ctx, args),
                "fetch" => bindings.StartFetch(ctx, args),
            "fetchAbort" => bindings.FetchAbort(ctx, host),
            "canvasFillRect" => bindings.CanvasRect(ctx, host, args, stroke: false),
            "canvasIsContextLost" => bindings.CanvasIsContextLost(ctx, host),
            "webglGetContextAttributes" => bindings.WebGlGetContextAttributes(ctx, host, args),
            "webglIsContextLost" => WebGlIsContextLost(ctx, host, args),
            "webglGetSupportedExtensions" => bindings.WebGlGetSupportedExtensions(ctx, host, args),
            "webglGetExtension" => bindings.WebGlGetExtension(ctx, host, args),
            "webglLoseContext" => bindings.WebGlLoseContext(ctx, host, args),
            "webglRestoreContext" => bindings.WebGlRestoreContext(ctx, host, args),
            "webglDrawBuffersWEBGL" => bindings.WebGlDrawBuffersWEBGL(ctx, host, args),
            "webglCopyBufferSubData" => bindings.WebGlCopyBufferSubData(ctx, host, args),
            "webglGetBufferSubData" => bindings.WebGlGetBufferSubData(ctx, host, args),
            "webglBlitFramebuffer" => bindings.WebGlBlitFramebuffer(ctx, host, args),
            "webglFramebufferTextureLayer" => bindings.WebGlFramebufferTextureLayer(ctx, host, args),
            "webglInvalidateFramebuffer" => bindings.WebGlInvalidateFramebuffer(ctx, host, args),
            "webglInvalidateSubFramebuffer" => bindings.WebGlInvalidateSubFramebuffer(ctx, host, args),
            "webglReadBuffer" => bindings.WebGlReadBuffer(ctx, host, args),
            "webglGetInternalformatParameter" => bindings.WebGlGetInternalformatParameter(ctx, host, args),
            "webglRenderbufferStorageMultisample" => bindings.WebGlRenderbufferStorageMultisample(ctx, host, args),
            "webglTexStorage2D" => bindings.WebGlTexStorage2D(ctx, host, args),
            "webglTexStorage3D" => bindings.WebGlTexStorage3D(ctx, host, args),
            "webglGetFragDataLocation" => bindings.WebGlGetFragDataLocation(ctx, host, args),
            "webglUniform1ui" => bindings.WebGlUniformUi(ctx, host, args, 1),
            "webglUniform2ui" => bindings.WebGlUniformUi(ctx, host, args, 2),
            "webglUniform3ui" => bindings.WebGlUniformUi(ctx, host, args, 3),
            "webglUniform4ui" => bindings.WebGlUniformUi(ctx, host, args, 4),
            "webglUniform1uiv" => bindings.WebGlUniformUiv(ctx, host, args, 1),
            "webglUniform2uiv" => bindings.WebGlUniformUiv(ctx, host, args, 2),
            "webglUniform3uiv" => bindings.WebGlUniformUiv(ctx, host, args, 3),
            "webglUniform4uiv" => bindings.WebGlUniformUiv(ctx, host, args, 4),
            "webglUniformMatrix3x2fv" => bindings.WebGlUniformMatrixRect(ctx, host, args, 3, 2),
            "webglUniformMatrix4x2fv" => bindings.WebGlUniformMatrixRect(ctx, host, args, 4, 2),
            "webglUniformMatrix2x3fv" => bindings.WebGlUniformMatrixRect(ctx, host, args, 2, 3),
            "webglUniformMatrix4x3fv" => bindings.WebGlUniformMatrixRect(ctx, host, args, 4, 3),
            "webglUniformMatrix2x4fv" => bindings.WebGlUniformMatrixRect(ctx, host, args, 2, 4),
            "webglUniformMatrix3x4fv" => bindings.WebGlUniformMatrixRect(ctx, host, args, 3, 4),
            "webglVertexAttribI4i" => bindings.WebGlVertexAttribI(ctx, host, args, false, false),
            "webglVertexAttribI4ui" => bindings.WebGlVertexAttribI(ctx, host, args, true, false),
            "webglVertexAttribI4iv" => bindings.WebGlVertexAttribI(ctx, host, args, false, true),
            "webglVertexAttribI4uiv" => bindings.WebGlVertexAttribI(ctx, host, args, true, true),
            "webglVertexAttribIPointer" => bindings.WebGlVertexAttribIPointer(ctx, host, args),
            "webglVertexAttribDivisor" => bindings.WebGlVertexAttribDivisor(ctx, host, args),
            "webglDrawArraysInstanced" => bindings.WebGlDrawArraysInstanced(ctx, host, args),
            "webglDrawElementsInstanced" => bindings.WebGlDrawElementsInstanced(ctx, host, args),
            "webglDrawRangeElements" => bindings.WebGlDrawRangeElements(ctx, host, args),
            "webglDrawBuffers" => bindings.WebGlDrawBuffers(ctx, host, args),
            "webglClearBufferfv" => bindings.WebGlClearBuffer(ctx, host, args, 0),
            "webglClearBufferiv" => bindings.WebGlClearBuffer(ctx, host, args, 1),
            "webglClearBufferuiv" => bindings.WebGlClearBuffer(ctx, host, args, 2),
            "webglClearBufferfi" => bindings.WebGlClearBuffer(ctx, host, args, 3),
            "webglCreateQuery" => bindings.WebGlCreate(ctx, host, GlObjectKind.Query),
            "webglDeleteQuery" => bindings.WebGlDeleteQuery(ctx, host, args),
            "webglIsQuery" => bindings.WebGlIs(ctx, host, args, GlObjectKind.Query, false),
            "webglBeginQuery" => bindings.WebGlBeginQuery(ctx, host, args),
            "webglEndQuery" => bindings.WebGlEndQuery(ctx, host, args),
            "webglGetQuery" => bindings.WebGlGetQuery(ctx, host, args),
            "webglGetQueryParameter" => bindings.WebGlGetQueryParameter(ctx, host, args),
            "webglCreateSampler" => bindings.WebGlCreate(ctx, host, GlObjectKind.Sampler),
            "webglDeleteSampler" => bindings.WebGlDelete(ctx, host, args, GlObjectKind.Sampler, false, "deleteSampler"),
            "webglIsSampler" => bindings.WebGlIs(ctx, host, args, GlObjectKind.Sampler, false),
            "webglBindSampler" => bindings.WebGlBindSampler(ctx, host, args),
            "webglSamplerParameteri" => bindings.WebGlSamplerParameter(ctx, host, args, false),
            "webglSamplerParameterf" => bindings.WebGlSamplerParameter(ctx, host, args, true),
            "webglGetSamplerParameter" => bindings.WebGlGetSamplerParameter(ctx, host, args),
            "webglFenceSync" => bindings.WebGlFenceSync(ctx, host, args),
            "webglIsSync" => bindings.WebGlIsSync(ctx, host, args),
            "webglDeleteSync" => bindings.WebGlDeleteSync(ctx, host, args),
            "webglClientWaitSync" => bindings.WebGlClientWaitSync(ctx, host, args),
            "webglWaitSync" => bindings.WebGlWaitSync(ctx, host, args),
            "webglGetSyncParameter" => bindings.WebGlGetSyncParameter(ctx, host, args),
            "webglCreateTransformFeedback" => bindings.WebGlCreate(ctx, host, GlObjectKind.TransformFeedback),
            "webglDeleteTransformFeedback" => bindings.WebGlDelete(ctx, host, args, GlObjectKind.TransformFeedback, false, "deleteTransformFeedback"),
            "webglIsTransformFeedback" => bindings.WebGlIs(ctx, host, args, GlObjectKind.TransformFeedback, false),
            "webglBindTransformFeedback" => bindings.WebGlBindTransformFeedback(ctx, host, args),
            "webglBeginTransformFeedback" => bindings.WebGlBeginTransformFeedback(ctx, host, args),
            "webglEndTransformFeedback" => bindings.WebGlEndTransformFeedback(ctx, host, args),
            "webglPauseTransformFeedback" => bindings.WebGlPauseTransformFeedback(ctx, host, args, false),
            "webglResumeTransformFeedback" => bindings.WebGlPauseTransformFeedback(ctx, host, args, true),
            "webglTransformFeedbackVaryings" => bindings.WebGlTransformFeedbackVaryings(ctx, host, args),
            "webglGetTransformFeedbackVarying" => bindings.WebGlGetTransformFeedbackVarying(ctx, host, args),
            "webglBindBufferBase" => bindings.WebGlBindBufferBase(ctx, host, args, false),
            "webglBindBufferRange" => bindings.WebGlBindBufferBase(ctx, host, args, true),
            "webglGetIndexedParameter" => bindings.WebGlGetIndexedParameter(ctx, host, args),
            "webglGetUniformIndices" => bindings.WebGlGetUniformIndices(ctx, host, args),
            "webglGetActiveUniforms" => bindings.WebGlGetActiveUniforms(ctx, host, args),
            "webglGetUniformBlockIndex" => bindings.WebGlGetUniformBlockIndex(ctx, host, args),
            "webglGetActiveUniformBlockParameter" => bindings.WebGlGetActiveUniformBlockParameter(ctx, host, args),
            "webglGetActiveUniformBlockName" => bindings.WebGlGetActiveUniformBlockName(ctx, host, args),
            "webglUniformBlockBinding" => bindings.WebGlUniformBlockBinding(ctx, host, args),
            "webglCreateVertexArray" => bindings.WebGlCreate(ctx, host, GlObjectKind.VertexArray),
            "webglDeleteVertexArray" => bindings.WebGlDelete(ctx, host, args, GlObjectKind.VertexArray, false, "deleteVertexArray"),
            "webglIsVertexArray" => bindings.WebGlIs(ctx, host, args, GlObjectKind.VertexArray, false),
            "webglBindVertexArray" => bindings.WebGlBindVertexArray(ctx, host, args),
            "webglGetParameter" => bindings.WebGlGetParameter(ctx, host, args),
            "webglGetError" => bindings.WebGlGetError(ctx, host, args),
            "webglEnable" => bindings.WebGlEnable(ctx, host, args),
            "webglDisable" => bindings.WebGlDisable(ctx, host, args),
            "webglIsEnabled" => bindings.WebGlIsEnabled(ctx, host, args),
            "webglBlendColor" => bindings.WebGlBlendColor(ctx, host, args),
            "webglBlendEquation" => bindings.WebGlBlendEquation(ctx, host, args),
            "webglBlendEquationSeparate" => bindings.WebGlBlendEquationSeparate(ctx, host, args),
            "webglBlendFunc" => bindings.WebGlBlendFunc(ctx, host, args),
            "webglBlendFuncSeparate" => bindings.WebGlBlendFuncSeparate(ctx, host, args),
            "webglClearColor" => bindings.WebGlClearColor(ctx, host, args),
            "webglClearDepth" => bindings.WebGlClearDepth(ctx, host, args),
            "webglClearStencil" => bindings.WebGlClearStencil(ctx, host, args),
            "webglClear" => bindings.WebGlClear(ctx, host, args),
            "webglColorMask" => bindings.WebGlColorMask(ctx, host, args),
            "webglDepthMask" => bindings.WebGlDepthMask(ctx, host, args),
            "webglDepthFunc" => bindings.WebGlDepthFunc(ctx, host, args),
            "webglDepthRange" => bindings.WebGlDepthRange(ctx, host, args),
            "webglStencilFunc" => bindings.WebGlStencilFunc(ctx, host, args),
            "webglStencilFuncSeparate" => bindings.WebGlStencilFuncSeparate(ctx, host, args),
            "webglStencilMask" => bindings.WebGlStencilMask(ctx, host, args),
            "webglStencilMaskSeparate" => bindings.WebGlStencilMaskSeparate(ctx, host, args),
            "webglStencilOp" => bindings.WebGlStencilOp(ctx, host, args),
            "webglStencilOpSeparate" => bindings.WebGlStencilOpSeparate(ctx, host, args),
            "webglCullFace" => bindings.WebGlCullFace(ctx, host, args),
            "webglFrontFace" => bindings.WebGlFrontFace(ctx, host, args),
            "webglLineWidth" => bindings.WebGlLineWidth(ctx, host, args),
            "webglPolygonOffset" => bindings.WebGlPolygonOffset(ctx, host, args),
            "webglSampleCoverage" => bindings.WebGlSampleCoverage(ctx, host, args),
            "webglHint" => bindings.WebGlHint(ctx, host, args),
            "webglPixelStorei" => bindings.WebGlPixelStorei(ctx, host, args),
            "webglScissor" => bindings.WebGlScissor(ctx, host, args),
            "webglViewport" => bindings.WebGlViewport(ctx, host, args),
            "webglFinish" => bindings.WebGlFinish(ctx, host, args),
            "webglFlush" => bindings.WebGlFlush(ctx, host, args),
            "webglCreateBuffer" => bindings.WebGlCreateBuffer(ctx, host, args),
            "webglDeleteBuffer" => bindings.WebGlDeleteBuffer(ctx, host, args),
            "webglIsBuffer" => bindings.WebGlIsBuffer(ctx, host, args),
            "webglCreateFramebuffer" => bindings.WebGlCreateFramebuffer(ctx, host, args),
            "webglDeleteFramebuffer" => bindings.WebGlDeleteFramebuffer(ctx, host, args),
            "webglIsFramebuffer" => bindings.WebGlIsFramebuffer(ctx, host, args),
            "webglCreateRenderbuffer" => bindings.WebGlCreateRenderbuffer(ctx, host, args),
            "webglDeleteRenderbuffer" => bindings.WebGlDeleteRenderbuffer(ctx, host, args),
            "webglIsRenderbuffer" => bindings.WebGlIsRenderbuffer(ctx, host, args),
            "webglCreateTexture" => bindings.WebGlCreateTexture(ctx, host, args),
            "webglDeleteTexture" => bindings.WebGlDeleteTexture(ctx, host, args),
            "webglIsTexture" => bindings.WebGlIsTexture(ctx, host, args),
            "webglCreateProgram" => bindings.WebGlCreateProgram(ctx, host, args),
            "webglDeleteProgram" => bindings.WebGlDeleteProgram(ctx, host, args),
            "webglIsProgram" => bindings.WebGlIsProgram(ctx, host, args),
            "webglCreateShader" => bindings.WebGlCreateShader(ctx, host, args),
            "webglDeleteShader" => bindings.WebGlDeleteShader(ctx, host, args),
            "webglIsShader" => bindings.WebGlIsShader(ctx, host, args),
            "webglBindBuffer" => bindings.WebGlBindBuffer(ctx, host, args),
            "webglBufferData" => bindings.WebGlBufferData(ctx, host, args),
            "webglBufferSubData" => bindings.WebGlBufferSubData(ctx, host, args),
            "webglGetBufferParameter" => bindings.WebGlGetBufferParameter(ctx, host, args),
            "webglEnableVertexAttribArray" => bindings.WebGlEnableVertexAttribArray(ctx, host, args),
            "webglDisableVertexAttribArray" => bindings.WebGlDisableVertexAttribArray(ctx, host, args),
            "webglVertexAttribPointer" => bindings.WebGlVertexAttribPointer(ctx, host, args),
            "webglVertexAttrib1f" => bindings.WebGlVertexAttrib(ctx, host, args, 1),
            "webglVertexAttrib2f" => bindings.WebGlVertexAttrib(ctx, host, args, 2),
            "webglVertexAttrib3f" => bindings.WebGlVertexAttrib(ctx, host, args, 3),
            "webglVertexAttrib4f" => bindings.WebGlVertexAttrib(ctx, host, args, 4),
            "webglVertexAttrib1fv" => bindings.WebGlVertexAttribV(ctx, host, args, 1),
            "webglVertexAttrib2fv" => bindings.WebGlVertexAttribV(ctx, host, args, 2),
            "webglVertexAttrib3fv" => bindings.WebGlVertexAttribV(ctx, host, args, 3),
            "webglVertexAttrib4fv" => bindings.WebGlVertexAttribV(ctx, host, args, 4),
            "webglGetVertexAttrib" => bindings.WebGlGetVertexAttrib(ctx, host, args),
            "webglGetVertexAttribOffset" => bindings.WebGlGetVertexAttribOffset(ctx, host, args),
            "webglBindFramebuffer" => bindings.WebGlBindFramebuffer(ctx, host, args),
            "webglCheckFramebufferStatus" => bindings.WebGlCheckFramebufferStatus(ctx, host, args),
            "webglFramebufferTexture2D" => bindings.WebGlFramebufferTexture2D(ctx, host, args),
            "webglFramebufferRenderbuffer" => bindings.WebGlFramebufferRenderbuffer(ctx, host, args),
            "webglGetFramebufferAttachmentParameter" => bindings.WebGlGetFramebufferAttachmentParameter(ctx, host, args),
            "webglBindRenderbuffer" => bindings.WebGlBindRenderbuffer(ctx, host, args),
            "webglRenderbufferStorage" => bindings.WebGlRenderbufferStorage(ctx, host, args),
            "webglGetRenderbufferParameter" => bindings.WebGlGetRenderbufferParameter(ctx, host, args),
            "webglBindTexture" => bindings.WebGlBindTexture(ctx, host, args),
            "webglActiveTexture" => bindings.WebGlActiveTexture(ctx, host, args),
            "webglTexParameteri" => bindings.WebGlTexParameter(ctx, host, args, false),
            "webglTexParameterf" => bindings.WebGlTexParameter(ctx, host, args, true),
            "webglGetTexParameter" => bindings.WebGlGetTexParameter(ctx, host, args),
            "webglTexImage2D" => bindings.WebGlTexImage2D(ctx, host, args),
            "webglTexSubImage2D" => bindings.WebGlTexSubImage2D(ctx, host, args),
            "webglCopyTexImage2D" => bindings.WebGlCopyTexImage2D(ctx, host, args),
            "webglCopyTexSubImage2D" => bindings.WebGlCopyTexSubImage2D(ctx, host, args),
            "webglTexImage3D" => bindings.WebGlTexImage3D(ctx, host, args),
            "webglTexSubImage3D" => bindings.WebGlTexSubImage3D(ctx, host, args),
            "webglCopyTexSubImage3D" => bindings.WebGlCopyTexSubImage3D(ctx, host, args),
            "webglCompressedTexImage3D" => bindings.WebGlCompressedTexImage3D(ctx, host, args),
            "webglCompressedTexSubImage3D" => bindings.WebGlCompressedTexSubImage3D(ctx, host, args),
            "webglGenerateMipmap" => bindings.WebGlGenerateMipmap(ctx, host, args),
            "webglCompressedTexImage2D" => bindings.WebGlCompressedTexImage2D(ctx, host, args),
            "webglCompressedTexSubImage2D" => bindings.WebGlCompressedTexSubImage2D(ctx, host, args),
            "webglDrawArrays" => bindings.WebGlDrawArrays(ctx, host, args),
            "webglDrawElements" => bindings.WebGlDrawElements(ctx, host, args),
            "webglReadPixels" => bindings.WebGlReadPixels(ctx, host, args),
            "webglShaderSource" => bindings.WebGlShaderSource(ctx, host, args),
            "webglCompileShader" => bindings.WebGlCompileShader(ctx, host, args),
            "webglGetShaderParameter" => bindings.WebGlGetShaderParameter(ctx, host, args),
            "webglGetShaderInfoLog" => bindings.WebGlGetShaderInfoLog(ctx, host, args),
            "webglAttachShader" => bindings.WebGlAttachShader(ctx, host, args),
            "webglDetachShader" => bindings.WebGlDetachShader(ctx, host, args),
            "webglLinkProgram" => bindings.WebGlLinkProgram(ctx, host, args),
            "webglGetProgramParameter" => bindings.WebGlGetProgramParameter(ctx, host, args),
            "webglGetProgramInfoLog" => bindings.WebGlGetProgramInfoLog(ctx, host, args),
            "webglUseProgram" => bindings.WebGlUseProgram(ctx, host, args),
            "webglValidateProgram" => bindings.WebGlValidateProgram(ctx, host, args),
            "webglGetActiveAttrib" => bindings.WebGlGetActive(ctx, host, args, false),
            "webglGetActiveUniform" => bindings.WebGlGetActive(ctx, host, args, true),
            "webglGetAttribLocation" => bindings.WebGlGetAttribLocation(ctx, host, args),
            "webglGetUniformLocation" => bindings.WebGlGetUniformLocation(ctx, host, args),
            "webglGetUniform" => bindings.WebGlGetUniform(ctx, host, args),
            "webglUniform1f" => bindings.WebGlUniform(ctx, host, args, 1, true),
            "webglUniform2f" => bindings.WebGlUniform(ctx, host, args, 2, true),
            "webglUniform3f" => bindings.WebGlUniform(ctx, host, args, 3, true),
            "webglUniform4f" => bindings.WebGlUniform(ctx, host, args, 4, true),
            "webglUniform1i" => bindings.WebGlUniform(ctx, host, args, 1, false),
            "webglUniform2i" => bindings.WebGlUniform(ctx, host, args, 2, false),
            "webglUniform3i" => bindings.WebGlUniform(ctx, host, args, 3, false),
            "webglUniform4i" => bindings.WebGlUniform(ctx, host, args, 4, false),
            "webglUniform1fv" => bindings.WebGlUniformV(ctx, host, args, 1, true),
            "webglUniform2fv" => bindings.WebGlUniformV(ctx, host, args, 2, true),
            "webglUniform3fv" => bindings.WebGlUniformV(ctx, host, args, 3, true),
            "webglUniform4fv" => bindings.WebGlUniformV(ctx, host, args, 4, true),
            "webglUniform1iv" => bindings.WebGlUniformV(ctx, host, args, 1, false),
            "webglUniform2iv" => bindings.WebGlUniformV(ctx, host, args, 2, false),
            "webglUniform3iv" => bindings.WebGlUniformV(ctx, host, args, 3, false),
            "webglUniform4iv" => bindings.WebGlUniformV(ctx, host, args, 4, false),
            "webglUniformMatrix2fv" => bindings.WebGlUniformMatrix(ctx, host, args, 2),
            "webglUniformMatrix3fv" => bindings.WebGlUniformMatrix(ctx, host, args, 3),
            "webglUniformMatrix4fv" => bindings.WebGlUniformMatrix(ctx, host, args, 4),
            "webglBindAttribLocation" => bindings.WebGlBindAttribLocation(ctx, host, args),
            "webglGetShaderPrecisionFormat" => bindings.WebGlGetShaderPrecisionFormat(ctx, host, args),
            "canvasStrokeRect" => bindings.CanvasRect(ctx, host, args, stroke: true),
            "canvasClearRect" => bindings.CanvasClearRect(ctx, host, args),
            "canvasBeginPath" => bindings.CanvasBeginPath(ctx, host),
            "canvasMoveTo" => bindings.CanvasPathTo(ctx, host, args, move: true),
            "canvasLineTo" => bindings.CanvasPathTo(ctx, host, args, move: false),
            "canvasQuadraticCurveTo" => bindings.CanvasCurve(ctx, host, args, 'Q'),
            "canvasBezierCurveTo" => bindings.CanvasCurve(ctx, host, args, 'C'),
            "canvasRect" => bindings.CanvasCurve(ctx, host, args, 'R'),
            "canvasArc" => bindings.CanvasArc(ctx, host, args),
            "canvasArcTo" => bindings.CanvasArcTo(ctx, host, args),
            "canvasEllipse" => bindings.CanvasEllipse(ctx, host, args),
            "canvasRoundRect" => bindings.CanvasRoundRect(ctx, host, args),
            "canvasClosePath" => bindings.CanvasClosePath(ctx, host),
            "canvasSave" => bindings.CanvasSaveRestore(ctx, host, true),
            "canvasRestore" => bindings.CanvasSaveRestore(ctx, host, false),
            "canvasFill" => bindings.CanvasPathPaint(ctx, host, args, stroke: false),
            "canvasStroke" => bindings.CanvasPathPaint(ctx, host, args, stroke: true),
            "canvasClip" => bindings.CanvasClip(ctx, host, args),
            "canvasReset" => bindings.CanvasReset(ctx, host),
            "canvasIsPointInPath" => bindings.CanvasHitTest(ctx, host, args, stroke: false),
            "canvasIsPointInStroke" => bindings.CanvasHitTest(ctx, host, args, stroke: true),
            "canvasSetTransform" => bindings.CanvasSetTransform(ctx, host, args),
            "canvasResetTransform" => bindings.CanvasResetTransform(ctx, host),
            "canvasGetTransform" => bindings.CanvasGetTransform(ctx, host),
            "canvasTranslate" => bindings.CanvasTranslate(ctx, host, args),
            "canvasScale" => bindings.CanvasScale(ctx, host, args),
            "canvasRotate" => bindings.CanvasRotate(ctx, host, args),
            "canvasTransform" => bindings.CanvasTransform(ctx, host, args),
            "canvasSetLineDash" => bindings.CanvasSetLineDash(ctx, host, args),
            "canvasGetLineDash" => bindings.CanvasGetLineDash(ctx, host),
            "canvasCreateLinearGradient" => bindings.CanvasCreateLinearGradient(ctx, host, args),
            "canvasCreateRadialGradient" => bindings.CanvasCreateRadialGradient(ctx, host, args),
            "canvasCreateConicGradient" => bindings.CanvasCreateConicGradient(ctx, host, args),
            "canvasCreatePattern" => bindings.CanvasCreatePattern(ctx, host, args),
            "canvasCreateImageData" => bindings.CanvasCreateImageData(ctx, host, args),
            "canvasCreateImageBitmapGlobal" => bindings.CanvasCreateImageBitmapGlobal(ctx, args),
            "canvasGetImageData" => bindings.CanvasGetImageData(ctx, host, args),
            "canvasPutImageData" => bindings.CanvasPutImageData(ctx, host, args),
            "canvasGetContextAttributes" => bindings.CanvasGetContextAttributes(ctx, host),
            "canvasDrawImage" => bindings.CanvasDrawImage(ctx, host, args),
            "canvasFillText" => bindings.CanvasText(ctx, host, args, stroke: false),
            "canvasStrokeText" => bindings.CanvasText(ctx, host, args, stroke: true),
            "canvasMeasureText" => bindings.CanvasMeasureText(ctx, host, args),
            "canvasStyleGet" => bindings.CanvasStyleGet(ctx, host),
            "canvasStyleSet" => bindings.CanvasStyleSet(ctx, host, args),
            "canvasGradientStop" => bindings.CanvasGradientStop(ctx, host, args),
            "canvasPatternTransform" => bindings.CanvasPatternTransform(ctx, host, args),
            "canvasBitmapClose" => bindings.CanvasBitmapClose(ctx, host),
            "canvasP2DMoveTo" => bindings.CanvasP2DTo(ctx, host, args, move: true),
            "canvasP2DLineTo" => bindings.CanvasP2DTo(ctx, host, args, move: false),
            "canvasP2DQuadraticCurveTo" => bindings.CanvasP2DCurve(ctx, host, args, 'Q'),
            "canvasP2DBezierCurveTo" => bindings.CanvasP2DCurve(ctx, host, args, 'C'),
            "canvasP2DRect" => bindings.CanvasP2DCurve(ctx, host, args, 'R'),
            "canvasP2DArc" => bindings.CanvasP2DArc(ctx, host, args),
            "canvasP2DArcTo" => bindings.CanvasP2DArcTo(ctx, host, args),
            "canvasP2DEllipse" => bindings.CanvasP2DEllipse(ctx, host, args),
            "canvasP2DRoundRect" => bindings.CanvasP2DRoundRect(ctx, host, args),
            "canvasP2DClosePath" => bindings.CanvasP2DClosePath(ctx, host),
            "canvasP2DAddPath" => bindings.CanvasP2DAddPath(ctx, host, args),
            "responseStaticError" => bindings.ResponseStaticError(ctx, host),
            "responseStaticRedirect" => bindings.ResponseStaticRedirect(ctx, host, args),
            "responseStaticJson" => bindings.ResponseStaticJson(ctx, host, args),
            "collectionItem" => bindings.CollectionItemCall(ctx, host, args),
            "collectionNamedItem" => bindings.CollectionNamedItemCall(ctx, host, args),
            "collectionItemProto" => bindings.CollectionItemCallProto(ctx, thisObject, args),
            "collectionNamedItemProto" => bindings.CollectionNamedItemCallProto(ctx, thisObject, args),
            "collectionLengthProtoGet" => bindings.CollectionLengthGetProto(ctx, thisObject),
            "namedNodeMapItem" => bindings.NamedNodeMapItemCall(ctx, host, args),
            "classListAdd" => bindings.ClassListAddCall(ctx, host, args),
            "classListRemove" => bindings.ClassListRemoveCall(ctx, host, args),
            "classListContains" => bindings.ClassListContainsCall(ctx, host, args),
            "classListToggle" => bindings.ClassListToggleCall(ctx, host, args),
            "classListItem" => bindings.ClassListItemCall(ctx, host, args),
            "classListToString" => bindings.ClassListToStringCall(ctx, host, args),
            "nodeListItemMethod" => bindings.NodeListItemCall(ctx, host, args),
            "namedNodeMapGetNamedItem" => bindings.NamedNodeMapGetNamedItemCall(ctx, host, args),
            "namedNodeMapGetNamedItemNS" => bindings.NamedNodeMapGetNamedItemNSCall(ctx, host, args),
            "namedNodeMapSetNamedItem" => bindings.NamedNodeMapSetNamedItemCall(ctx, host, args),
            "namedNodeMapSetNamedItemNS" => bindings.NamedNodeMapSetNamedItemCall(ctx, host, args),
            "namedNodeMapRemoveNamedItem" => bindings.NamedNodeMapRemoveNamedItemCall(ctx, host, args),
            "namedNodeMapRemoveNamedItemNS" => bindings.NamedNodeMapRemoveNamedItemNSCall(ctx, host, args),
            _ => JSValueMakeUndefined(ctx),
        };
        // Host functions return values, never exceptions; a host
        // function that must throw (Response.redirect's argument
        // validation) stages the error here instead.
        if (bindings.pendingHostException != IntPtr.Zero)
        {
            exception = bindings.pendingHostException;
            bindings.pendingHostException = IntPtr.Zero;
            return JSValueMakeUndefined(ctx);
        }
        return result;
    }

    // The delay is a WebIDL long (timer initialization steps): the
    // number converts with ECMAScript ToInt32, so 2**32 wraps to 0
    // (the type-long WPT cases), and a negative result waits 0 ms.
    // Extra arguments after the delay are forwarded to the callback
    // (the arguments.html case); each is protected for the timer's
    // life beside the callback. A string handler is not evaluated —
    // script compilation from timers is out of this slice — so a
    // non-function first argument schedules nothing (handle 0).
    private static int TimerDelayMs(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2 || JSValueIsUndefined(ctx, args[1])) return 0;
        var ms = ToInt32(JSValueToNumber(ctx, args[1], out _));
        return Math.Max(0, ms);
    }

    private static int ToInt32(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0) return 0;
        var truncated = Math.Truncate(value) % 4294967296.0;
        if (truncated < 0) truncated += 4294967296.0;
        if (truncated >= 2147483648.0) truncated -= 4294967296.0;
        return (int)truncated;
    }

    private static long ToUint32Long(double value)
    {
        if (!double.IsFinite(value) || value == 0) return 0;
        var truncated = Math.Truncate(value) % 4294967296.0;
        if (truncated < 0) truncated += 4294967296.0;
        return (long)truncated;
    }

    private IntPtr StartTimer(IntPtr ctx, IntPtr[] args, bool interval)
    {
        if (args.Length == 0 || !IsFunctionValue(ctx, args[0])) return JSValueMakeNumber(ctx, 0);
        var function = args[0];
        var ms = TimerDelayMs(ctx, args);
        var extra = new IntPtr[Math.Max(0, args.Length - 2)];
        for (var i = 0; i < extra.Length; i++) { extra[i] = args[i + 2]; JSValueProtect(context, extra[i]); }
        JSValueProtect(context, function);
        var id = 0;
        var action = () =>
        {
            var argv = IntPtr.Zero;
            try
            {
                if (extra.Length > 0)
                {
                    argv = Marshal.AllocHGlobal(IntPtr.Size * extra.Length);
                    for (var i = 0; i < extra.Length; i++) Marshal.WriteIntPtr(argv, i * IntPtr.Size, extra[i]);
                }
                JSObjectCallAsFunction(context, function, JSContextGetGlobalObject(context), (nuint)extra.Length, argv, out var ex);
                if (ex != IntPtr.Zero) scheduler.Errors.Add($"timer {id}: {ToManagedString(context, ex)}");
            }
            finally
            {
                if (argv != IntPtr.Zero) Marshal.FreeHGlobal(argv);
                if (!interval) ReleaseTimerCallback(id);
            }
        };
        id = scheduler.Schedule(action, TimeSpan.FromMilliseconds(ms), interval ? TimeSpan.FromMilliseconds(ms) : null);
        timerCallbacks[id] = function;
        if (extra.Length > 0) timerExtraArgs[id] = extra;
        return JSValueMakeNumber(ctx, id);
    }

    private IntPtr StopTimer(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length > 0)
        {
            var id = (int)JSValueToNumber(ctx, args[0], out _);
            scheduler.Cancel(id);
            ReleaseTimerCallback(id);
        }
        return JSValueMakeUndefined(ctx);
    }

    private void ReleaseTimerCallback(int id)
    {
        if (timerCallbacks.Remove(id, out var function)) JSValueUnprotect(context, function);
        if (timerExtraArgs.Remove(id, out var extra)) foreach (var value in extra) JSValueUnprotect(context, value);
    }

    // ---- performance and location ------------------------------------------

    private void InstallPerformanceAndLocation()
    {
        performanceClass = CreateClass("NctPerformance", [], []);
        var performance = JSObjectMake(context, performanceClass, IntPtr.Zero);
        SetProp(performance, "now", MakeHostFunction("performanceNow"));
        SetProp(performance, "timeOrigin", JSValueMakeNumber(context, timeOriginMs));
        SetProp(performance, "mark", MakeHostFunction("perf.mark"));
        SetProp(performance, "measure", MakeHostFunction("perf.measure"));
        SetProp(performance, "clearMarks", MakeHostFunction("perf.clearMarks"));
        SetProp(performance, "clearMeasures", MakeHostFunction("perf.clearMeasures"));
        SetProp(performance, "getEntries", MakeHostFunction("perf.getEntries"));
        SetProp(performance, "getEntriesByType", MakeHostFunction("perf.getEntriesByType"));
        SetProp(performance, "getEntriesByName", MakeHostFunction("perf.getEntriesByName"));
        timingClass = CreateClass("NctPerformanceTiming", TimingValues(), []);
        var timing = JSObjectMake(context, timingClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        JSValueProtect(context, timing);
        timingObject = timing;
        SetProp(performance, "timing", timing);
        SetGlobal("performance", performance);

        if (navigation is null) return;
        locationClass = CreateClass("NctLocation",
        [
            ("href", getLocationHref, setLocationHref, 0),
            ("protocol", getLocationProtocol, null, 2),
            ("host", getLocationHost, null, 2),
            ("hostname", getLocationHostname, null, 2),
            ("port", getLocationPort, null, 2),
            ("pathname", getLocationPathname, null, 2),
            ("search", getLocationSearch, null, 2),
            ("hash", getLocationHash, null, 2),
            ("origin", getLocationOrigin, null, 2)
        ],
        [
            ("assign", callLocationAssign, 0),
            ("replace", callLocationReplace, 0),
            ("reload", callLocationReload, 0),
            ("toString", callLocationToString, 0)
        ]);
        var location = JSObjectMake(context, locationClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        locationObject = location;
        // The Location object is rooted ONLY here: the window
        // accessor's getter returns it, but no JS property holds it
        // (the descriptor holds the get/set functions, not the
        // object), so without protection the GC collects it under
        // real-page pressure and the stale pointer later reads as
        // whatever object reused the slot — observed live on Tom's
        // Hardware as window.location returning an event object in
        // one run and a {href: <last module URL>} object in
        // another, which is also why the Slashdot location reads
        // failed live but never in fixtures. Every other natively
        // held value in this class is protected or SetGlobal'd;
        // this one was missed. Unprotected in Dispose.
        JSValueProtect(context, locationObject);
        InstallLocationAccessor();
        InstallHistory();
    }

    /// <summary>The page-visible history object: the view owns the
    /// session-history list (it outlives this document's realm);
    /// the bindings own only the state serialization — state is
    /// stored as its JSON.stringify form, the structured-clone
    /// subset recorded in the API programme — and the popstate /
    /// hashchange delivery on traversal.</summary>
    private void InstallHistory()
    {
        historyClass = CreateClass("NctHistory",
        [
            ("length", getHistoryLength, null, 2),
            ("state", getHistoryState, null, 2),
            ("scrollRestoration", getScrollRestoration, setScrollRestoration, 0)
        ],
        [
            ("pushState", callHistoryPushState, 0),
            ("replaceState", callHistoryReplaceState, 0),
            ("back", callHistoryBack, 0),
            ("forward", callHistoryForward, 0),
            ("go", callHistoryGo, 0)
        ]);
        var history = JSObjectMake(context, historyClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        SetGlobal("history", history);
    }

    private static IntPtr GetHistoryLength(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, BindingsOfObject(obj)?.navigation?.HistoryLength ?? 0);
    }

    private static IntPtr GetHistoryState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(obj);
        if (bindings is null) return JSValueMakeNull(ctx);
        return bindings.navigation?.HistoryStateJson is { } json ? bindings.JsonParse(ctx, json) : JSValueMakeNull(ctx);
    }

    private static IntPtr GetScrollRestoration(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, BindingsOfObject(obj)?.scrollRestoration ?? "auto");
    }

    private static bool SetScrollRestoration(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(obj) is { } bindings)
        {
            var text = ToManagedString(ctx, value);
            if (text is "auto" or "manual") bindings.scrollRestoration = text;
        }
        return true;
    }

    private static IntPtr CallHistoryPushState(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        HistoryStateCall(ctx, thisObject, count, arguments, out exception, replace: false);

    private static IntPtr CallHistoryReplaceState(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        HistoryStateCall(ctx, thisObject, count, arguments, out exception, replace: true);

    private static IntPtr HistoryStateCall(IntPtr ctx, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception, bool replace)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(thisObject);
        if (bindings?.navigation is not { } nav) return JSValueMakeUndefined(ctx);
        var stateJson = bindings.JsonStringify(ctx, count >= 1 ? ReadArg(arguments, 0) : JSValueMakeUndefined(ctx), out var serError);
        if (serError != IntPtr.Zero) { exception = serError; return JSValueMakeUndefined(ctx); }
        string? url = null;
        if (count >= 3 && !JSValueIsUndefined(ctx, ReadArg(arguments, 2)) && !JSValueIsNull(ctx, ReadArg(arguments, 2)))
            url = ToManagedString(ctx, ReadArg(arguments, 2));
        try
        {
            if (replace) nav.ReplaceHistoryState(stateJson, url);
            else nav.PushHistoryState(stateJson, url);
        }
        catch (HistoryBridgeException ex) { exception = bindings.MakeNamedError(ex.ErrorName, ex.Message); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHistoryBack(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        BindingsOfObject(thisObject)?.navigation?.TraverseHistory(-1);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHistoryForward(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        BindingsOfObject(thisObject)?.navigation?.TraverseHistory(1);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHistoryGo(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject)?.navigation is { } nav && count >= 1)
        {
            var delta = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
            if (delta == 0) { if (nav.CurrentUrl is { } url) nav.Navigate(url); }
            else nav.TraverseHistory(delta);
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Serializes a state value with the realm's own
    /// JSON.stringify: an undefined result (undefined, functions,
    /// symbols) stores as null state; a throw (cyclic structures,
    /// BigInt) becomes a DataCloneError, the name browsers use for
    /// uncloneable state.</summary>
    private string? JsonStringify(IntPtr ctx, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var json = GetGlobalProp("JSON");
        var stringify = GetNamedProp(ctx, json, "stringify");
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, value);
            var result = JSObjectCallAsFunction(ctx, stringify, json, 1, args, out var ex);
            if (ex != IntPtr.Zero) { exception = MakeNamedError("DataCloneError", "The provided value cannot be serialized into history state."); return null; }
            return JSValueIsUndefined(ctx, result) ? null : ToManagedString(ctx, result);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr JsonParse(IntPtr ctx, string json)
    {
        var jsonObject = GetGlobalProp("JSON");
        var parse = GetNamedProp(ctx, jsonObject, "parse");
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, MakeString(ctx, json));
            var result = JSObjectCallAsFunction(ctx, parse, jsonObject, 1, args, out var ex);
            return ex != IntPtr.Zero || result == IntPtr.Zero ? JSValueMakeNull(ctx) : result;
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    /// <summary>Fires popstate at the window with the traversed
    /// entry's state (parsed back into this realm). Called by the
    /// view through the engine when a traversal settles.</summary>
    internal bool DispatchPopStateEvent(string? stateJson)
    {
        if (!listeners.TryGetValue(WindowListenerKey, out var byType) || !byType.TryGetValue("popstate", out var list) || list.Count == 0) return false;
        var state = new EventState { Type = "popstate", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        SetProp(eventObject, "state", stateJson is null ? JSValueMakeNull(context) : JsonParse(context, stateJson));
        DeliverToWindowListeners(state, eventObject, list);
        return state.Prevented;
    }

    /// <summary>Fires hashchange at the window for a traversal (or
    /// fragment navigation) where the fragment changed.</summary>
    internal bool DispatchHashChangeEvent(string oldUrl, string newUrl)
    {
        // F2: a bare window.onhashchange (no addEventListener)
        // still receives the event -- the message-event paths
        // below already guard this way.
        List<ListenerEntry>? listenerList = null;
        if (listeners.TryGetValue(WindowListenerKey, out var byType) && byType.TryGetValue("hashchange", out var found) && found.Count > 0)
            listenerList = found;
        if (listenerList is null && !eventHandlers.ContainsKey(HandlerKey(WindowListenerKey, "hashchange"))) return false;
        var list = listenerList ?? [];
        var state = new EventState { Type = "hashchange", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        SetProp(eventObject, "oldURL", MakeString(context, oldUrl));
        SetProp(eventObject, "newURL", MakeString(context, newUrl));
        DeliverToWindowListeners(state, eventObject, list);
        return state.Prevented;
    }

    private void DeliverToWindowListeners(EventState state, IntPtr eventObject, List<ListenerEntry> list)
    {
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            var global = JSContextGetGlobalObject(context);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(WindowListenerKey, state.Type, entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, global, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
            RunEventHandler(WindowListenerKey, state.Type, global, args, state);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    // window.onmessage / window.onmessageerror (T6): global-object
    // ACCESSORS on the location pattern (host get/set, no setup
    // script): the getter returns the stored window handler or
    // null, the setter stores a function or removes on
    // non-objects. The handlers run where the window listeners
    // run (see DeliverToWindowListeners and the window dispatch
    // paths in DomBindings.Events).
    private void InstallWindowEventHandlers()
    {
        InstallGlobalAccessor("onmessage", "windowOnMessageGet", "windowOnMessageSet");
        InstallGlobalAccessor("onmessageerror", "windowOnMessageErrorGet", "windowOnMessageErrorSet");
    }

    // ---- Wider on* name registration (A3) -----------------------------------
    // Window includes GlobalEventHandlers AND WindowEventHandlers
    // (pinned IDL): the 76 GlobalEventHandlers names and the 14
    // WindowEventHandlers names not already installed (message and
    // messageerror keep their T6 native accessors; the rejection
    // pair keeps its InstallPromiseRejectionReporting install to
    // avoid a double defineProperty). All 90 ride the generic
    // __nctGet/SetWindowHandler pair: one listener-list slot per
    // type, running where the window listeners run.
    private void InstallWindowEventHandlerProperties()
    {
        var types = new List<string>(A3GlobalHandlerTypes) { "click" };
        types.AddRange(A3WindowOnlyHandlerTypes);
        foreach (var type in types)
        {
            var prop = "on" + type;
            var source = JSStringCreateWithUTF8CString(
                $"Object.defineProperty(globalThis, '{prop}', {{ get: function () {{ return __nctGetWindowHandler('{type}'); }}, set: function (f) {{ __nctSetWindowHandler('{type}', f); }}, configurable: true, enumerable: true }})");
            try { JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out _); }
            finally { JSStringRelease(source); }
        }
    }

    private void InstallGlobalAccessor(string name, string getter, string setter)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction(getter));
        SetProp(descriptor, "set", MakeHostFunction(setter));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var global = JSContextGetGlobalObject(context);
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, global);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, name));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr WindowOnMessageGet() => GetEventHandler(WindowListenerKey, "message");

    private IntPtr WindowOnMessageSet(IntPtr ctx, IntPtr[] args)
    {
        SetEventHandler(WindowListenerKey, "message", args.Length > 0 ? args[0] : IntPtr.Zero);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WindowOnMessageErrorGet() => GetEventHandler(WindowListenerKey, "messageerror");

    private IntPtr WindowOnMessageErrorSet(IntPtr ctx, IntPtr[] args)
    {
        SetEventHandler(WindowListenerKey, "messageerror", args.Length > 0 ? args[0] : IntPtr.Zero);
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>window.location is an ACCESSOR on the global object,
    /// not a plain value (the HTML [LegacyUnforgeable] shape):
    /// reading it returns the Location object, and ASSIGNING to it
    /// (location = url) navigates — the form real pages use and a
    /// plain SetGlobal value silently swallowed (the assignment
    /// just rebound the global variable). The descriptor is built
    /// natively and applied through Object.defineProperty; its
    /// get/set are host functions, so no setup script or helper
    /// globals pollute the realm.</summary>
    private void InstallLocationAccessor()
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction("locationAccessorGet"));
        SetProp(descriptor, "set", MakeHostFunction("locationAccessorSet"));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, false));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var global = JSContextGetGlobalObject(context);
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, global);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, "location"));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr LocationAccessorGet() => locationObject;

    private IntPtr LocationAccessorSet(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length > 0 && navigation is { } nav && ToManagedString(ctx, args[0]) is { } url) nav.Navigate(url);
        return JSValueMakeUndefined(ctx);
    }

    // document.URL / document.location: the same navigation bridge
    // (and the same Location object) as window.location, read through
    // the document. Slashdot scripts 4/22/24/25 died on
    // document.URL.indexOf and script 29 on document.location.href.
    private static IntPtr GetDocumentURL(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target is null ? "about:blank" : target.Bindings.BaseUrlString(target) ?? "about:blank");
    }

    private static IntPtr GetDocumentLocation(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        // The child has no Window and therefore no Location
        // (checklist flag F2): null, never the parent's object.
        if (target?.Scope is not null) return JSValueMakeNull(ctx);
        var location = target?.Bindings.locationObject ?? IntPtr.Zero;
        return location != IntPtr.Zero ? location : JSValueMakeNull(ctx);
    }

    private static bool SetDocumentLocation(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        // A child document navigating would navigate the PARENT
        // (the only navigation bridge in the pilot) -- actively
        // wrong, and spec navigation of the child is the named
        // F8 gap. Diagnosed and dropped, never applied.
        if (target?.Scope is not null)
        {
            target.Bindings.browsingContexts.Diagnose("iframe navigation from a child document is outside the pilot (dropped).");
            return true;
        }
        if (target?.Bindings.navigation is { } nav && ToManagedString(ctx, value) is { } url) nav.Navigate(url);
        return true;
    }

    private static DomBindings? BindingsOfObject(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : ((BindingsHolder)GCHandle.FromIntPtr(priv).Target!).Bindings;
    }

    private static Uri? LocationUri(IntPtr obj) =>
        BindingsOfObject(obj)?.navigation?.CurrentUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;

    private static IntPtr GetLocationHref(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, BindingsOfObject(obj)?.navigation?.CurrentUrl ?? "about:blank");
    }

    private static bool SetLocationHref(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(obj)?.navigation is { } nav && ToManagedString(ctx, value) is { } url) nav.Navigate(url);
        return true;
    }

    private static IntPtr LocationPart(IntPtr ctx, IntPtr obj, out IntPtr exception, Func<Uri, string> part)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, LocationUri(obj) is { } uri ? part(uri) : "");
    }

    private static IntPtr GetLocationProtocol(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Scheme + ":");

    private static IntPtr GetLocationHost(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Authority);

    private static IntPtr GetLocationHostname(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Host);

    private static IntPtr GetLocationPort(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.IsDefaultPort ? "" : uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static IntPtr GetLocationPathname(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.AbsolutePath);

    private static IntPtr GetLocationSearch(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Query);

    private static IntPtr GetLocationHash(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Fragment);

    private static IntPtr GetLocationOrigin(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Scheme is "http" or "https" ? $"{uri.Scheme}://{uri.Authority}" : "null");

    private static IntPtr CallLocationAssign(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var argv = ReadArgs(arguments, (int)count);
        if (BindingsOfObject(thisObject)?.navigation is { } nav && argv.Length > 0 && ToManagedString(ctx, argv[0]) is { } url) nav.Navigate(url);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallLocationReplace(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        CallLocationAssign(ctx, function, thisObject, count, arguments, out exception);

    private static IntPtr CallLocationReload(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject)?.navigation is { } nav && nav.CurrentUrl is { } url) nav.Navigate(url);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallLocationToString(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, BindingsOfObject(thisObject)?.navigation?.CurrentUrl ?? "about:blank");
    }

    private void InstallAbortAndFetch()
    {
        abortSignalClass = CreateConstructibleClass("AbortSignal",
            [("aborted", getAborted, null, 2), ("reason", getReason, null, 2), ("onabort", getOnAbort, setOnAbort, 0)],
            [("addEventListener", callSignalAddEventListener, 0), ("removeEventListener", callSignalRemoveEventListener, 0), ("throwIfAborted", callThrowIfAborted, 0)],
            constructAbortSignal);
        abortControllerClass = CreateConstructibleClass("AbortController",
            [("signal", getSignal, null, 2)],
            [("abort", callControllerAbort, 0)],
            constructAbortController);
        // Real constructor functions (evaluated factories, the
        // Event/Blob shape — JSObjectMakeConstructor objects report
        // typeof 'object' on this build, section 83 follow-on).
        // The MakeConstructor objects below only donate their
        // .prototype linkage (and carry statics until the
        // migration below moves them); the globals are factories.
        abortSignalCtorObject = JSObjectMakeConstructor(context, abortSignalClass, constructAbortSignal);
        SetProp(abortSignalCtorObject, "abort", MakeHostFunction("AbortSignal.abort"));
        SetProp(abortSignalCtorObject, "timeout", MakeHostFunction("AbortSignal.timeout"));
        abortControllerCtorObject = JSObjectMakeConstructor(context, abortControllerClass, constructAbortController);
        var abortSignalFunc = EvaluateFunction("(function AbortSignal() { if (!new.target) throw new TypeError(\"Constructor AbortSignal requires 'new' operator.\"); var o = __nctMakeAbortSignal(); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        var abortControllerFunc = EvaluateFunction("(function AbortController() { if (!new.target) throw new TypeError(\"Constructor AbortController requires 'new' operator.\"); var o = __nctMakeAbortController(); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("__nctMakeAbortSignal", MakeHostFunction("makeCtor.AbortSignal", new CtorTarget(abortSignalFunc, constructAbortSignal)));
        SetGlobal("__nctMakeAbortController", MakeHostFunction("makeCtor.AbortController", new CtorTarget(abortControllerFunc, constructAbortController)));
        MigrateCtorToFactory(ref abortSignalCtorObject, abortSignalFunc, "AbortSignal", ["abort", "timeout"]);
        MigrateCtorToFactory(ref abortControllerCtorObject, abortControllerFunc, "AbortController", []);
        if (network is not null) SetGlobal("fetch", MakeHostFunction("fetch"));
    }

    private IntPtr CreateConstructibleClass(string name, (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] values, (string, CallAsFunctionCallback, uint)[] functions, CallAsConstructorCallback constructor, CallAsFunctionCallback? callAsFunction = null)
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8(name),
            staticValues = BuildStaticValues(values),
            staticFunctions = BuildStaticFunctions(functions),
            callAsFunction = callAsFunction is null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(callAsFunction),
            callAsConstructor = Marshal.GetFunctionPointerForDelegate(constructor),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private static IntPtr ThrowWithoutNew(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        var bindings = BindingsOfRegisteredConstructor(function);
        exception = bindings is null
            ? MakeString(ctx, "TypeError: Constructor requires 'new' operator.")
            : bindings.MakeNamedError("TypeError", "Constructor requires 'new' operator.");
        return JSValueMakeUndefined(ctx);
    }

    // ---- Constructor-function migration (section 83 follow-on) ------------
    // JSObjectMakeConstructor objects report typeof 'object' on this
    // JavaScriptCore build (measured in section 83), which breaks
    // Function.prototype.toString and every isNative/wrapNativeSuper
    // helper transpiled bundles rely on — a missing-subtree boot
    // failure on real sites (duckduckgo). The migrated constructors
    // are evaluated JS factory functions (the Event/Blob shape):
    // typeof 'function', the correct name and length, a new.target
    // guard for bare calls, and the host-built instance re-homed
    // onto new.target.prototype so subclassing works. Each factory
    // delegates construction to the existing construct callback
    // through a makeCtor.* host function carrying its target.
    private sealed record CtorTarget(IntPtr Ctor, CallAsConstructorCallback Construct);

    private IntPtr ConstructFromHost(IntPtr ctx, HostFunction host, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (host.State is not CtorTarget target || target.Ctor == IntPtr.Zero || target.Construct is null)
        {
            exception = MakeNamedError("TypeError", "Constructor target is unavailable.");
            return JSValueMakeUndefined(ctx);
        }
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * Math.Max(args.Length, 1));
        try
        {
            for (var i = 0; i < args.Length; i++) Marshal.WriteIntPtr(buffer, i * IntPtr.Size, args[i]);
            return target.Construct(ctx, target.Ctor, (nuint)args.Length, buffer, out exception);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private void SetProp(IntPtr obj, string name, IntPtr value)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        JSObjectSetProperty(context, obj, jsName, value, 0, out _);
        JSStringRelease(jsName);
    }

    private static void SetProp(IntPtr context, IntPtr obj, string name, IntPtr value)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        JSObjectSetProperty(context, obj, jsName, value, 0, out _);
        JSStringRelease(jsName);
    }

    private IntPtr GetGlobalProp(string name)
    {
        var global = JSContextGetGlobalObject(context);
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(context, global, jsName, out _);
        JSStringRelease(jsName);
        return value;
    }

    private static DomBindings? BindingsOfConstructor(IntPtr constructor)
    {
        var priv = JSObjectGetPrivate(constructor);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as BindingsHolder)?.Bindings;
    }

    private static IntPtr ConstructAbortController(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        var state = new AbortControllerState(bindings, bindings.NewAbortSignal());
        return JSObjectMake(ctx, bindings.abortControllerClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
    }

    private static IntPtr ConstructAbortSignal(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        return bindings.NewAbortSignal().Wrapper;
    }

    // ---- navigator ------------------------------------------------------------

    private static IntPtr GetNavigatorLanguage(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, "en-US");
    }

    // userAgent and appVersion share the wire identity: appVersion
    // is defined as the user-agent string without a leading
    // "Mozilla/" prefix, and this browser's UA carries none, so
    // both properties return the fetcher's UA string. (Slashdot's
    // bundle died at load because userAgent was absent: its
    // uaMatch(navigator.userAgent) received undefined and threw on
    // a.toLowerCase() — Checks section 63.)
    private static IntPtr GetNavigatorUserAgent(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, PageFetcher.EffectiveUserAgent);
    }

    // Section 280: navigator.platform was absent (feature probes
    // read undefined). The value is the platform token of the
    // operating system this browser runs on, which is what the
    // user agent already implies: Chrome 158 on Windows reports
    // "Win32", and that is the honest value here -- it describes
    // the OS, not a borrowed browser identity.
    private static IntPtr GetNavigatorPlatform(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, "Win32");
    }

    private static DomBindings? ScreenBindingsOf(IntPtr obj)
        => JSObjectGetPrivate(obj) is var p && p != IntPtr.Zero
           && GCHandle.FromIntPtr(p).Target is BindingsHolder holder ? holder.Bindings : null;

    private static IntPtr GetScreenWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, ScreenBindingsOf(obj)?.ViewportMetric("innerWidth") ?? 0);
    }

    private static IntPtr GetScreenHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, ScreenBindingsOf(obj)?.ViewportMetric("innerHeight") ?? 0);
    }

    private static IntPtr GetScreenAvailLeft(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, 0);
    }

    private static IntPtr GetScreenAvailTop(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, 0);
    }

    private static IntPtr GetScreenColorDepth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, 24);
    }

    private static IntPtr GetScreenIsExtended(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, false);
    }

    private static IntPtr GetScreenOrientation(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = ScreenBindingsOf(obj);
        var width = bindings?.ViewportMetric("innerWidth") ?? 0;
        var height = bindings?.ViewportMetric("innerHeight") ?? 0;
        var orientation = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        // A plain object carrying the two read values (a real
        // ScreenOrientation interface is not built; recorded).
        bindings?.SetProp(orientation, "type", MakeString(ctx, width >= height ? "landscape-primary" : "portrait-primary"));
        bindings?.SetProp(orientation, "angle", JSValueMakeNumber(ctx, 0));
        return orientation;
    }

    private void InstallScreenInterface()
    {
        if (screenInterfaceInstalled) return;
        screenInterfaceInstalled = true;
        MakeInterface("Screen", IntPtr.Zero, InterfaceKind.Illegal);
        var objectProto = GetNamedProp(context, GetGlobalProp("Object"), "prototype");
        var screenPrototype = AdoptClassPrototype(screenClass, "Screen", objectProto);
        DefineSymbolProperty(screenPrototype, "Symbol.toStringTag", MakeString(context, "Screen"), writable: false, enumerable: false);
    }

    private static IntPtr GetNavigatorLanguages(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var items = new[] { MakeString(ctx, "en-US"), MakeString(ctx, "en") };
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * items.Length);
        try
        {
            Marshal.Copy(items, 0, buffer, items.Length);
            return JSObjectMakeArray(ctx, (nuint)items.Length, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    

    // Section 280: document.defaultView was absent (undefined),
    // which broke python.org's Modernizr at
    // document.defaultView.getComputedStyle. The DOM Standard:
    // a document with a browsing context returns its window
    // proxy -- here the realm's global object, the same object
    // window/self/top name (UIEvent.view already returns it);
    // a document without one (the detached class below) returns
    // null. Chrome 158 measured: an accessor on
    // Document.prototype, identity with window, null for
    // createHTMLDocument documents.
    private static IntPtr GetDefaultView(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        // The child has no Window (checklist flag F2), so its
        // document has no defaultView: null, on the detached-
        // document precedent, never the parent's global.
        if (target.Scope is not null) return JSValueMakeNull(ctx);
        return JSContextGetGlobalObject(ctx);
    }

    // ---- window platform surface (web-platform API programme, slice 1) ------

    //
    // self, atob/btoa, crypto (OS randomness + SHA digests),
    // performance entries (mark/measure), and the interface
    // constructors (EventTarget, Node, Element, HTMLElement,
    // Document, Event, CustomEvent) whose absence was the first
    // causal failure on Tom's Hardware and NVIDIA's scripts.

    private void InstallWindowPlatform()
    {
        var global = JSContextGetGlobalObject(context);
        SetGlobal("__nctConstructHTMLElement", MakeHostFunction("constructHTMLElementHost"));
        SetGlobal("self", global);
        SetGlobal("atob", MakeHostFunction("base64.atob"));
        SetGlobal("btoa", MakeHostFunction("base64.btoa"));
        InstallStructuredClone();
        InstallIndexedDb();
        InstallTraversal();
        InstallMessageChannel();
        InstallDOMParser();

        var cryptoClass = CreateClass("NctCrypto", [], []);
        var crypto = JSObjectMake(context, cryptoClass, IntPtr.Zero);
        SetProp(crypto, "getRandomValues", MakeHostFunction("crypto.getRandomValues"));
        SetProp(crypto, "randomUUID", MakeHostFunction("crypto.randomUUID"));
        var subtleClass = CreateClass("NctSubtleCrypto", [], []);
        var subtle = JSObjectMake(context, subtleClass, IntPtr.Zero);
        SetProp(subtle, "digest", MakeHostFunction("crypto.digest"));
        SetProp(crypto, "subtle", subtle);
        SetGlobal("crypto", crypto);

        InstallInterfaces();
        AdoptImagePrototype();
        InstallCustomElements();
        InstallTextBlobAndFile();
        InstallXhrAndFormData();
        InstallGeometryAndObservers();
    }

    // Iteration protocols for the collection classes. Chrome
    // measurement (Chrome for Testing 158, recorded in
    // tasks-lists/youtube-capability-programme.md): the
    // collection prototypes hold the realm's OWN Array iteration
    // functions -- DOMTokenList.prototype.values ===
    // Array.prototype.values (identity, not a wrapper), NodeList
    // likewise, HTMLCollection.prototype[Symbol.iterator] ===
    // Array.prototype.values, NamedNodeMap likewise, and forEach
    // === Array.prototype.forEach where present -- so the
    // iterators are genuine ArrayIterators over the list object,
    // which is what produces Chrome's index-based live mutation
    // semantics (an appended item is visited; removing the
    // visited item skips the next) and its generic receiver
    // behaviour (no brand check: null/undefined receivers throw
    // the Array TypeError, a plain array-like iterates its
    // length/indices). The surface matrix per Web IDL + Chrome:
    // DOMTokenList and NodeList get values/keys/entries/forEach
    // + Symbol.iterator (=== values); HTMLCollection and
    // NamedNodeMap get Symbol.iterator ONLY. The intrinsics are
    // captured here, at realm initialization, before any page
    // script can patch Array.prototype; each collection class
    // serves live length + indexed access from its native
    // storage, so the shared ArrayIterator stepping is live for
    // DOMTokenList / childNodes / HTMLCollection / NamedNodeMap
    // and static for querySelectorAll NodeLists (whose storage
    // is a creation-time snapshot). This is the one shared
    // indexed-iteration abstraction: (current length, indexed
    // value, position) read from the native collection storage.
    // The Symbol.toStringTag definitions below are the spec
    // surface; note the engine ALSO synthesizes an own
    // @@toStringTag on callback-class objects from the C class
    // name (Object.prototype.toString on any NCT host object
    // reads "[object <class name>]" -- NctElement, NctDocument),
    // so the four collection classes are named after their
    // interfaces (DOMTokenList / NodeList / HTMLCollection /
    // NamedNodeMap), which makes their Object.prototype.toString
    // results match Chrome exactly.
    private void InstallCollectionIteration()
    {
        var arrayPrototype = EvaluateFunction("(Array.prototype)");
        arrayValuesIntrinsic = GetNamedProp(context, arrayPrototype, "values");
        arrayKeysIntrinsic = GetNamedProp(context, arrayPrototype, "keys");
        arrayEntriesIntrinsic = GetNamedProp(context, arrayPrototype, "entries");
        arrayForEachIntrinsic = GetNamedProp(context, arrayPrototype, "forEach");
        JSValueProtect(context, arrayValuesIntrinsic);
        JSValueProtect(context, arrayKeysIntrinsic);
        JSValueProtect(context, arrayEntriesIntrinsic);
        JSValueProtect(context, arrayForEachIntrinsic);
        SpliceClassPrototype(classListClass, domTokenListPrototype);
        SpliceClassPrototype(nodeListClass, nodeListPrototype);
        SpliceClassPrototype(liveCollectionClass, htmlCollectionPrototype);
        SpliceClassPrototype(allCollectionClass, htmlAllCollectionPrototype);
        SpliceClassPrototype(namedNodeMapClass, namedNodeMapPrototype);
        foreach (var proto in new[] { domTokenListPrototype, nodeListPrototype })
        {
            SetProp(proto, "values", arrayValuesIntrinsic);
            SetProp(proto, "keys", arrayKeysIntrinsic);
            SetProp(proto, "entries", arrayEntriesIntrinsic);
            SetProp(proto, "forEach", arrayForEachIntrinsic);
            DefineSymbolProperty(proto, "Symbol.iterator", arrayValuesIntrinsic, writable: true, enumerable: false);
        }
        DefineSymbolProperty(htmlCollectionPrototype, "Symbol.iterator", arrayValuesIntrinsic, writable: true, enumerable: false);
        DefineSymbolProperty(htmlAllCollectionPrototype, "Symbol.iterator", arrayValuesIntrinsic, writable: true, enumerable: false);
        DefineSymbolProperty(namedNodeMapPrototype, "Symbol.iterator", arrayValuesIntrinsic, writable: true, enumerable: false);
        InstallCollectionNamedSurface();
        DefineSymbolProperty(domTokenListPrototype, "Symbol.toStringTag", MakeString(context, "DOMTokenList"), writable: false, enumerable: false);
        DefineSymbolProperty(nodeListPrototype, "Symbol.toStringTag", MakeString(context, "NodeList"), writable: false, enumerable: false);
        DefineSymbolProperty(htmlCollectionPrototype, "Symbol.toStringTag", MakeString(context, "HTMLCollection"), writable: false, enumerable: false);
        DefineSymbolProperty(htmlAllCollectionPrototype, "Symbol.toStringTag", MakeString(context, "HTMLAllCollection"), writable: false, enumerable: false);
        DefineSymbolProperty(namedNodeMapPrototype, "Symbol.toStringTag", MakeString(context, "NamedNodeMap"), writable: false, enumerable: false);
    }

    // G5: the HTMLCollection named surface on the prototype.
    // item / namedItem ride the prototype as enumerable methods
    // and length as an enumerable accessor, so for-in sees exactly
    // indices plus the interface members while getOwnPropertyNames
    // stays indices plus the supported names (LegacyUnenumerable
    // NamedProperties). Reads still resolve through the instance
    // class callbacks first, so behavior is unchanged; the
    // prototype members are enumeration filler plus fallback. The
    // constructor is demoted to non-enumerable on this prototype
    // only (other interface prototypes keep today's shape) so it
    // does not leak into the legacy for-in order.
    private void InstallCollectionNamedSurface()
    {
        if (collectionStoreHelper == IntPtr.Zero)
            collectionStoreHelper = EvaluateFunction("((function (o, n, v) { Object.defineProperty(o, n, { value: v, writable: true, enumerable: true, configurable: true }); }))");
        if (collectionSyncHelper == IntPtr.Zero)
            collectionSyncHelper = EvaluateFunction("((function (o, n, v) { Object.defineProperty(o, n, { value: v, writable: false, enumerable: false, configurable: true }); }))");
        if (collectionNeutralizeHelper == IntPtr.Zero)
            collectionNeutralizeHelper = EvaluateFunction("((function (o, n, v) { Object.defineProperty(o, n, { value: v }); }))");
        SetProp(htmlCollectionPrototype, "item", MakeHostFunction("collectionItemProto"));
        SetProp(htmlCollectionPrototype, "namedItem", MakeHostFunction("collectionNamedItemProto"));
        DefineAccessor(htmlCollectionPrototype, "length", MakeHostFunction("collectionLengthProtoGet"), IntPtr.Zero);
        MakeNonEnumerable(htmlCollectionPrototype, "constructor");
    }

    private void MakeNonEnumerable(IntPtr obj, string name)
    {
        // The C API put never changes attributes on an existing
        // property, so redefining needs delete + define. The sync
        // shape ({writable:false, enumerable:false,
        // configurable:true}) is close enough for an interface
        // constructor (only enumerability is observed anywhere).
        var jsName = JSStringCreateWithUTF8CString(name);
        try
        {
            var current = JSObjectGetProperty(context, obj, jsName, out _);
            if (JSObjectDeleteProperty(context, obj, jsName, out _))
                CallStoreHelper(collectionSyncHelper, obj, name, current);
        }
        finally { JSStringRelease(jsName); }
    }

    private void DefineSymbolProperty(IntPtr obj, string symbolExpression, IntPtr value, bool writable, bool enumerable)
    {
        if (symbolDefineHelper == IntPtr.Zero)
            symbolDefineHelper = EvaluateFunction("(function (o, s, v, w, e) { Object.defineProperty(o, s, { value: v, writable: w, enumerable: e, configurable: true }); })");
        var symbol = EvaluateFunction("(" + symbolExpression + ")");
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 5);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, obj);
            Marshal.WriteIntPtr(buffer, IntPtr.Size, symbol);
            Marshal.WriteIntPtr(buffer, IntPtr.Size * 2, value);
            Marshal.WriteIntPtr(buffer, IntPtr.Size * 3, JSValueMakeBoolean(context, writable));
            Marshal.WriteIntPtr(buffer, IntPtr.Size * 4, JSValueMakeBoolean(context, enumerable));
            JSObjectCallAsFunction(context, symbolDefineHelper, JSContextGetGlobalObject(context), 5, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>The Node interface's WebIDL constants (nodeType
    /// discriminants). Frameworks and polyfills branch on them
    /// constantly -- the webcomponents bundle's composed-tree walk
    /// tests node.nodeType === Node.ELEMENT_NODE for every node, so
    /// with the constants absent (undefined) every comparison
    /// misclassifies: real elements fail the === test (the composed
    /// querySelector search finds nothing) and the polyfill's own
    /// root objects, whose nodeType is also undefined, pass the !==
    /// guard into code that calls getAttribute on them (the emulated
    /// shadow-root append throws). Installed on the interface object
    /// and the interface prototype with the WebIDL constant
    /// descriptor (read-only, enumerable, non-configurable), so
    /// instances read them through the prototype chain.</summary>
    private void InstallNodeConstants()
    {
        RunScript("""
            (function () {
              var values = {
                ELEMENT_NODE: 1, ATTRIBUTE_NODE: 2, TEXT_NODE: 3,
                CDATA_SECTION_NODE: 4, ENTITY_REFERENCE_NODE: 5, ENTITY_NODE: 6,
                PROCESSING_INSTRUCTION_NODE: 7, COMMENT_NODE: 8, DOCUMENT_NODE: 9,
                DOCUMENT_TYPE_NODE: 10, DOCUMENT_FRAGMENT_NODE: 11, NOTATION_NODE: 12,
                // S5: the DOCUMENT_POSITION_* constants (Chrome
                // carries both sets on Node and Node.prototype).
                DOCUMENT_POSITION_DISCONNECTED: 1, DOCUMENT_POSITION_PRECEDING: 2,
                DOCUMENT_POSITION_FOLLOWING: 4, DOCUMENT_POSITION_CONTAINS: 8,
                DOCUMENT_POSITION_CONTAINED_BY: 16, DOCUMENT_POSITION_IMPLEMENTATION_SPECIFIC: 32
              };
              var descriptors = {};
              for (var name in values)
                descriptors[name] = { value: values[name], writable: false, enumerable: true, configurable: false };
              Object.defineProperties(Node, descriptors);
              Object.defineProperties(Node.prototype, descriptors);
            })()
            """);
    }

    private void InstallInterfaces()
    {
        SetGlobal("postMessage", MakeHostFunction("windowPostMessage"));
        SetGlobal("matchMedia", MakeHostFunction("matchMedia"));
        SetGlobal("__nctConstructEvent", MakeHostFunction("constructEventHost"));
        SetGlobal("__nctConstructPromiseRejectionEvent", MakeHostFunction("constructPromiseRejectionEvent"));
        SetGlobal("__nctConstructText", MakeHostFunction("constructTextHost"));
        SetGlobal("__nctConstructComment", MakeHostFunction("constructCommentHost"));
        SetGlobal("__nctConstructCssStyleSheet", MakeHostFunction("constructCssStyleSheetHost"));
        var eventTargetPrototype = InstallEventTargetInterface();
        nodePrototype = MakeInterface("Node", eventTargetPrototype, InterfaceKind.Illegal);
        InstallNodeConstants();
        elementPrototype = MakeInterface("Element", nodePrototype, InterfaceKind.Illegal);
        htmlElementPrototype = MakeInterface("HTMLElement", elementPrototype, InterfaceKind.HtmlElement);
        documentPrototype = MakeInterface("Document", nodePrototype, InterfaceKind.Illegal);
        documentTypePrototype = MakeInterface("DocumentType", nodePrototype, InterfaceKind.Illegal);
        // S3: Attr is a genuine interface. Its prototype parents
        // on Node.prototype (the spec chain Attr -> Node ->
        // EventTarget), and the Attr class's class prototype is
        // ADOPTED as Attr.prototype, so attribute wrappers carry
        // exact immediate identity and instanceof Attr / Node /
        // EventTarget resolve (the membership arms read the
        // AttrState). Until this step window.Attr did not exist
        // (a ReferenceError on reference) and attribute objects
        // were bare class instances behind no interface; the
        // class is named Attr so the inherited @@toStringTag
        // reads "[object Attr]".
        MakeInterface("Attr", nodePrototype, InterfaceKind.Illegal);
        attrPrototype = AdoptClassPrototype(attrClass, "Attr", nodePrototype);
        templateElementPrototype = MakeInterface("HTMLTemplateElement", htmlElementPrototype, InterfaceKind.Illegal);
        documentFragmentPrototype = MakeInterface("DocumentFragment", nodePrototype, InterfaceKind.Illegal);
        // S3: the fragment class's class prototype is ADOPTED as
        // DocumentFragment.prototype (exact immediate identity;
        // its parent is Node.prototype, the spec chain). Every
        // later registration on documentFragmentPrototype -- the
        // group (5) ParentNode surface, the ShadowRoot
        // interface's parentage -- lands on the adopted object.
        documentFragmentPrototype = AdoptClassPrototype(fragmentClass, "DocumentFragment", nodePrototype);
        // CharacterData's prototype parent is Node.prototype --
        // the spec chain. Until S2's pulled-forward piece it was
        // Element.prototype (the recorded ancestry inversion):
        // character-data chains then reached the registered
        // Element accessors, whose brand rejected text and
        // comment receivers with a TypeError where Chrome leaves
        // the names absent -- and the rejection aborted kevlar's
        // template stamp walk (it reads localName on every node
        // it visits; the S2 landmark deficit, see the ledger).
        // S3 owned the fix; the landmark evidence pulled it
        // forward into S2 -- the S1 Text precedent applied to
        // the parent interface itself. The one Element-prototype
        // surface character data legitimately keeps is the
        // NonDocumentTypeChildNode pair, and it keeps it by
        // homing, not by ancestry: the pair is registered on
        // CharacterData.prototype as well (InstallMigratedMembers
        // group 8b), the WebIDL shape -- the mixin is included
        // by both Element and CharacterData. instanceof is
        // hasInstance-based, not chain-based, so the
        // re-parenting does not move it.
        characterDataPrototype = MakeInterface("CharacterData", nodePrototype, InterfaceKind.Illegal);
        // Text.prototype's parent is CharacterData.prototype
        // (the spec chain, and the S1 splice's coherence
        // condition): text wrappers splice onto Text.prototype,
        // and the registered CharacterData members (data /
        // length, the data methods, the sibling accessors) must
        // stay reachable through it. Before S1 it parented to
        // Node.prototype and no instance chain passed through
        // it at all.
        // S3: the Text and Comment classes' class prototypes are
        // ADOPTED as the interface prototypes, so text and
        // comment instances carry exact immediate identity
        // (Object.getPrototypeOf(text) === Text.prototype -- the
        // census expectations the S1 splice could not promote).
        // Comment.prototype's parent is CharacterData.prototype
        // (the spec chain; until this step it was the plain
        // MakeInterface object parented on Node.prototype, and
        // comment wrappers took the character-data class).
        textPrototype = MakeInterface("Text", characterDataPrototype, InterfaceKind.Text);
        textPrototype = AdoptClassPrototype(textClass, "Text", characterDataPrototype);
        commentPrototype = MakeInterface("Comment", characterDataPrototype, InterfaceKind.Comment);
        commentPrototype = AdoptClassPrototype(commentClass, "Comment", characterDataPrototype);
        // Tranche 4 (missing-interface census): the two character-data
        // kinds the ShadyDOM patch table patches unconditionally. The
        // DOM model has no CDATA or processing-instruction node kind
        // (BrowserNodeKind is Document / Element / Text / Comment),
        // so these are patchable interface shells whose instanceof is
        // never true for an engine node - recorded in the ledger.
        MakeInterface("CDATASection", textPrototype, InterfaceKind.Illegal);
        MakeInterface("ProcessingInstruction", characterDataPrototype, InterfaceKind.Illegal);
        // Referenced by the kevlar build family: window.Range is
        // read on a deferred path in the downloaded build, and the
        // build served in the tranche-4 close-out (dj9j8Ua1l2Y)
        // references the bare global during evaluation - script 27
        // died on it after this tranche's first attempt. The
        // interface stub below exists so feature detection sees
        // Range; InstallRange (right after) replaces the global
        // with the script-implemented constructor and wires the
        // prototype onto AbstractRange.
        var abstractRangePrototype = MakeInterface("AbstractRange", IntPtr.Zero, InterfaceKind.Illegal);
        MakeInterface("Range", abstractRangePrototype, InterfaceKind.Illegal);
        InstallRange();
        domTokenListPrototype = MakeInterface("DOMTokenList", IntPtr.Zero, InterfaceKind.Illegal);
        nodeListPrototype = MakeInterface("NodeList", IntPtr.Zero, InterfaceKind.Illegal);
        htmlCollectionPrototype = MakeInterface("HTMLCollection", IntPtr.Zero, InterfaceKind.Illegal);
        htmlAllCollectionPrototype = MakeInterface("HTMLAllCollection", htmlCollectionPrototype, InterfaceKind.Illegal);
        namedNodeMapPrototype = MakeInterface("NamedNodeMap", IntPtr.Zero, InterfaceKind.Illegal);
        InstallCollectionIteration();
        var eventPrototype = MakeInterface("Event", IntPtr.Zero, InterfaceKind.Event);
        MakeInterface("CustomEvent", eventPrototype, InterfaceKind.CustomEvent);
        MakeInterface("PromiseRejectionEvent", eventPrototype, InterfaceKind.PromiseRejectionEvent);
        var uiEventPrototype = MakeInterface("UIEvent", eventPrototype, InterfaceKind.UIEvent);
        var mouseEventPrototype = MakeInterface("MouseEvent", uiEventPrototype, InterfaceKind.MouseEvent);
        MakeInterface("PointerEvent", mouseEventPrototype, InterfaceKind.PointerEvent);
        MakeInterface("KeyboardEvent", uiEventPrototype, InterfaceKind.KeyboardEvent);
        MakeInterface("FocusEvent", uiEventPrototype, InterfaceKind.FocusEvent);
        MakeInterface("ErrorEvent", eventPrototype, InterfaceKind.ErrorEvent);
        MakeInterface("WheelEvent", mouseEventPrototype, InterfaceKind.WheelEvent);
        MakeInterface("InputEvent", uiEventPrototype, InterfaceKind.InputEvent);
        MakeInterface("CompositionEvent", uiEventPrototype, InterfaceKind.CompositionEvent);
        MakeInterface("AnimationEvent", eventPrototype, InterfaceKind.AnimationEvent);
        MakeInterface("TransitionEvent", eventPrototype, InterfaceKind.TransitionEvent);
        MakeInterface("MediaQueryList", eventTargetPrototype, InterfaceKind.Illegal);
        MakeInterface("MediaQueryListEvent", eventPrototype, InterfaceKind.MediaQueryListEvent);
        MakeInterface("StorageEvent", eventPrototype, InterfaceKind.StorageEvent);
        MakeInterface("MessageEvent", eventPrototype, InterfaceKind.MessageEvent);
        InstallElementInterfaces();
        // Section 287: the media companion surface (MSE,
        // track lists, TrackEvent, the Audio constructor,
        // the media WebIDL constants). Called after
        // InstallElementInterfaces: the constants script
        // reads the HTMLMediaElement / HTMLVideoElement /
        // HTMLAudioElement globals that function installs,
        // and the video/audio interface constructors use
        // the media construction kinds.
        InstallMedia(htmlElementPrototype, eventTargetPrototype, eventPrototype);
        // S3 / S2b: the minimal SVG chain. SVGElement parents on
        // Element.prototype; SVGAElement on SVGElement.prototype
        // directly -- Chrome interposes SVGGraphicsElement (and
        // the SVGURIReference mixin) between them; those are NOT
        // built (the recorded minimal-chain deviation: the
        // SVGAElement parent measurement differs, while
        // membership, ancestry to Element and the member homes
        // are spec-shaped). SVGAnimatedString is SVGAElement
        // .href's value interface (dedicated state, no node).
        svgElementPrototype = MakeInterface("SVGElement", elementPrototype, InterfaceKind.Illegal);
        // S5: SVGGraphicsElement takes its spec place between
        // SVGElement and SVGAElement -- the one chain level S3
        // recorded missing (its parentage deviation closes here).
        svgGraphicsElementPrototype = MakeInterface("SVGGraphicsElement", svgElementPrototype, InterfaceKind.Illegal);
        svgAElementPrototype = MakeInterface("SVGAElement", svgGraphicsElementPrototype, InterfaceKind.Illegal);
        MakeInterface("SVGAnimatedString", IntPtr.Zero, InterfaceKind.Illegal);
        InstallDOMException();
        InstallCssNamespace();
        InstallCssStyleSheet();
        InstallStorageInterface();
        InstallCssStyleDeclarationInterface();
        InstallElementInternalsInterface();
        InstallXPath();
        InstallScreenInterface();
        InstallWindowInterface(eventTargetPrototype);
        InstallWindowEventHandlers();
        InstallWindowEventHandlerProperties();
        InstallNamedAccess();
        InstallMigratedMembers();
    }

    /// <summary>A3.3: the descriptor migration proper. Every member
    /// below is defined as a real own descriptor on its
    /// authoritative interface prototype (the general registry),
    /// dispatching to the SAME managed implementation that served
    /// it from the class tables until this tranche, behind the
    /// brand adapter; the corresponding names were removed from
    /// the class tables in the same change (a table name shadows
    /// the chain -- probe-measured), so lookup now genuinely
    /// traverses the prototypes and a page patch of a prototype
    /// member governs lookup (the A2 acceptance shape, generalized).
    /// Groups follow the brief: (1) Node traversal, (2) Node
    /// mutation, (3) Element traversal, (4) Element attributes,
    /// (5) Document operations, (6) HTMLElement base -- plus the
    /// DocumentFragment (ParentNode) surface the shadow chain
    /// needs and Node.isConnected
    /// (beyond the 71 saves: the polyfill extracts that getter
    /// when present, inventory Table 2). Document creation members
    /// stay table-served (no creation member is in the inventory's
    /// Document saves); detached documents are not migrated (their
    /// class is not spliced and their table is untouched).</summary>
    private void InstallMigratedMembers()
    {
        // (1) Node traversal.
        DefineRegisteredAccessors(nodePrototype, ReceiverBrand.Node,
            ("parentNode", GetParentNode, null),
            ("parentElement", GetParentElement, null),
            ("firstChild", GetFirstChild, null),
            ("lastChild", GetLastChild, null),
            ("previousSibling", GetPreviousSibling, null),
            ("nextSibling", GetNextSibling, null),
            ("childNodes", GetChildNodes, null),
            ("textContent", GetTextContent, SetTextContent),
            ("isConnected", GetIsConnected, null));
        // (2) Node mutation.
        DefineRegisteredMethods(nodePrototype, ReceiverBrand.Node,
            ("appendChild", CallAppendChild, 1),
            ("insertBefore", CallInsertBefore, 2),
            ("removeChild", CallRemoveChild, 1),
            ("replaceChild", CallReplaceChild, 2),
            ("cloneNode", CallCloneNode, 0),
            ("contains", CallContains, 1));
        // (3) Element traversal. S3: the brand is Element (the
        // unified pure population), no longer Node -- the direct
        // face and the .call face enforce the declaring
        // interface's brand identically (the H5 unification).
        DefineRegisteredAccessors(elementPrototype, ReceiverBrand.Element,
            ("children", GetChildren, null),
            ("firstElementChild", GetFirstElementChild, null),
            ("lastElementChild", GetLastElementChild, null),
            ("childElementCount", GetChildElementCount, null),
            ("previousElementSibling", GetPreviousElementSibling, null),
            ("nextElementSibling", GetNextElementSibling, null),
            ("attributes", getAttributes, null),
            ("innerHTML", GetInnerHTML, SetInnerHTML),
            ("outerHTML", GetOuterHTML, SetOuterHTML),
            ("className", GetClassName, SetClassName));
        // (4) Element attributes, ParentNode mutation. S3: the
        // brand is Element (unified with groups 3 and 10 and
        // matches); focus / blur leave this group for their
        // declaring homes (HTMLElement.prototype group 6 and
        // SVGElement.prototype group 11) -- Chrome places them
        // there, never on Element.prototype.
        DefineRegisteredMethods(elementPrototype, ReceiverBrand.Element,
            ("getAttribute", CallGetAttribute, 1),
            ("setAttribute", CallSetAttribute, 2),
            ("hasAttribute", CallHasAttribute, 1),
            ("hasAttributes", CallHasAttributes, 0),
            ("removeAttribute", CallRemoveAttribute, 1),
            ("toggleAttribute", CallToggleAttribute, 1),
            ("querySelector", CallQuerySelector, 1),
            ("querySelectorAll", CallQuerySelectorAll, 1),
            ("append", CallAppend, 0),
            ("prepend", CallPrepend, 0),
            ("replaceChildren", CallReplaceChildren, 0));
        // Element.matches: the strict Element brand (see
        // BrandTarget). Registered on the Element prototype, where
        // prototype-capturing consumers read it.
        // Element.matches: under the unified Element brand since
        // S3 (it was the last ElementStrict member; the strict
        // brand is retired into the unified population).
        DefineRegisteredMethods(elementPrototype, ReceiverBrand.Element,
            ("matches", CallMatches, 1));
        // (5) Document operations.
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            ("children", GetChildren, null),
            ("firstElementChild", GetFirstElementChild, null),
            ("lastElementChild", GetLastElementChild, null),
            ("childElementCount", GetChildElementCount, null),
            ("activeElement", GetActiveElement, null),
            ("defaultView", GetDefaultView, null));
        // A3: Document includes GlobalEventHandlers (pinned IDL) plus
        // onreadystatechange: the full GlobalEventHandlers name set
        // (click included) on the same generic getter/setter the
        // elements use (routed by property name; document targets
        // carry a node, so the bucket math is unchanged).
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            [.. HandlerAccessorEntries(A3GlobalHandlerTypes, includeClick: true),
                ("onreadystatechange", GetElementHandler, SetElementHandler)]);
        DefineRegisteredMethods(documentPrototype, ReceiverBrand.Document,
            ("importNode", CallImportNode, 1),
            ("getElementById", CallGetElementById, 1),
            ("querySelector", CallQuerySelector, 1),
            ("querySelectorAll", CallQuerySelectorAll, 1),
            ("append", CallAppend, 0),
            ("prepend", CallPrepend, 0),
            ("replaceChildren", CallReplaceChildren, 0),
            ("elementFromPoint", CallElementFromPoint, 2),
            ("elementsFromPoint", CallElementsFromPoint, 2),
            ("write", CallDocumentWrite, 1),
            ("writeln", CallDocumentWriteln, 1),
            ("evaluate", CallDocumentEvaluate, 5),
            ("createExpression", CallDocumentCreateExpression, 2),
            ("createNSResolver", CallDocumentCreateNSResolver, 1));
        // DocumentFragment: the ParentNode surface, reached by
        // shadow roots through the spliced shadow chain.
        DefineRegisteredAccessors(documentFragmentPrototype, ReceiverBrand.Fragment,
            ("children", GetChildren, null),
            ("firstElementChild", GetFirstElementChild, null),
            ("lastElementChild", GetLastElementChild, null),
            ("childElementCount", GetChildElementCount, null));
        DefineRegisteredMethods(documentFragmentPrototype, ReceiverBrand.Fragment,
            ("querySelector", CallQuerySelector, 1),
            ("querySelectorAll", CallQuerySelectorAll, 1),
            ("append", CallAppend, 0),
            ("prepend", CallPrepend, 0),
            ("replaceChildren", CallReplaceChildren, 0));
        // (6) HTMLElement base. S3 resolves the A3.3 duplicate
        // saves: parentElement and contains keep their
        // registrations here -- Node is their declaring
        // interface and their brand, and the polyfill's save
        // machinery reads own descriptors from this prototype
        // (the A3.3 inventory recorded the saves as lookup-
        // effective); the saves whose authoritative homes are
        // elsewhere (children, innerHTML, className) are
        // REMOVED -- one authoritative operation per member, on
        // Element.prototype, which every element chain reaches
        // through this prototype, and Chrome's own-descriptor
        // landscape for HTMLElement.prototype carries none of
        // them (measured on the S3 faces page). The installer's
        // save reads tolerate absence (own descriptors, missing
        // tolerated -- the A3.3 diagnosis). focus / blur become
        // the authoritative registrations here, under the
        // HTMLElement brand: their declaring interface's home,
        // vacated from group (4) in this step.
        DefineRegisteredAccessors(htmlElementPrototype, ReceiverBrand.Node,
            ("parentElement", GetParentElement, null));
        DefineRegisteredMethods(htmlElementPrototype, ReceiverBrand.Node,
            ("contains", CallContains, 1));
        DefineRegisteredMethods(htmlElementPrototype, ReceiverBrand.HtmlElement,
            ("focus", CallFocus, 0),
            ("blur", CallBlur, 0));
        // HTMLTemplateElement.innerHTML: the A3.3 save is
        // removed in S3 on the same resolution -- template
        // elements resolve innerHTML through Element.prototype
        // in their chain, and Chrome has no own innerHTML on
        // HTMLTemplateElement.prototype.
        // (7) HTMLScriptElement (DS1): the genuine interface
        // surface, registered on the interface prototype under
        // the ScriptElement brand -- before DS1 the prototype
        // carried no own members at all and was not in a script
        // element's chain (the DS1 step-0 census). src reuses the
        // shared table implementation (the same reflection,
        // reached through the brand-validating adapter now that
        // the dedicated class's table omits the name). integrity
        // is attribute reflection only: no SRI enforcement
        // exists anywhere in the fetch pipeline, and none is
        // implied by the surface (recorded DS1 scope).
        DefineRegisteredAccessors(scriptElementPrototype, ReceiverBrand.ScriptElement,
            ("src", GetSrc, SetSrc),
            ("async", GetScriptAsync, SetScriptAsync),
            ("defer", GetScriptDefer, SetScriptDefer),
            ("type", GetScriptType, SetScriptType),
            ("text", GetScriptText, SetScriptText),
            ("crossOrigin", GetScriptCrossOrigin, SetScriptCrossOrigin),
            ("referrerPolicy", GetScriptReferrerPolicy, SetScriptReferrerPolicy),
            ("integrity", GetScriptIntegrity, SetScriptIntegrity),
            ("noModule", GetScriptNoModule, SetScriptNoModule),
            ("onload", GetScriptOnload, SetScriptOnload),
            ("onerror", GetScriptOnerror, SetScriptOnerror));
        // (8) CharacterData (guide-400/home-feed diagnosis):
        // data and length, the CharacterData members the shared
        // element table used to claim for every node, registered
        // here on their authoritative prototype under the
        // CharacterData brand. Text and comment wrappers reach
        // them through the dedicated character-data class,
        // spliced below.
        DefineRegisteredAccessors(characterDataPrototype, ReceiverBrand.CharacterData,
            ("data", GetData, SetData),
            ("length", GetDataLength, null));
        // (9) CharacterData methods and Text.splitText
        // (interface migration S1): the first table-function
        // family to move home. The five data methods register
        // here under the CharacterData brand -- the brand
        // adapter is now the receiver gate (the implementations'
        // own kind gates remain as the second line, as with the
        // data / length accessors above). splitText registers
        // on Text.prototype under the new Text brand. The six
        // names left ElementFunctions() in the same change: on
        // elements they are absent (Chrome's shape), and the
        // ShadyDOM patch census is re-run for this step because
        // CharacterData.prototype gaining real members changes
        // what the polyfill's patch tables find there.
        DefineRegisteredMethods(characterDataPrototype, ReceiverBrand.CharacterData,
            ("substringData", CallSubstringData, 2),
            ("appendData", CallAppendData, 1),
            ("insertData", CallInsertData, 2),
            ("deleteData", CallDeleteData, 2),
            ("replaceData", CallReplaceData, 3));
        DefineRegisteredMethods(textPrototype, ReceiverBrand.Text,
            ("splitText", CallSplitText, 1));
        // (8b) NonDocumentTypeChildNode on CharacterData (S2's
        // pulled-forward re-parenting): the sibling pair is
        // included by CharacterData as well as by Element, so
        // alongside the re-parenting (CharacterData.prototype's
        // parent is Node.prototype now, not Element.prototype)
        // the pair is homed here under the CharacterData brand
        // -- the same getters group (3) registered on
        // Element.prototype under the Node brand, one
        // authoritative operation per including interface, the
        // WebIDL mixin shape. Until this change text and comment
        // wrappers reached the pair through the inversion;
        // section 165 pins their service on a text node.
        DefineRegisteredAccessors(characterDataPrototype, ReceiverBrand.CharacterData,
            ("previousElementSibling", GetPreviousElementSibling, null),
            ("nextElementSibling", GetNextElementSibling, null));
        // (10) Interface migration S2: the 47 ElementValues table
        // accessors move home -- Node's four to Node.prototype,
        // Element's eleven to Element.prototype, the mixin
        // members to their mixin surfaces as homed here
        // (dataset and style on HTMLElement.prototype under the
        // Element brand, assignedSlot on Element.prototype and
        // Text.prototype), HTMLElement's own on
        // HTMLElement.prototype, and the per-element-interface
        // accessors on their individual interfaces under
        // per-interface brands, each behind a dedicated wrapper
        // class spliced onto the interface prototype (below).
        // The S0 inventory's over-serving corrections land in
        // the same change, in the implementations: checked is
        // input-only, the validity set is the six candidates
        // (form excluded, fieldset and output included), the
        // rel gate gains form, labels is registered on the
        // labelable interfaces only. SVGAElement's href and rel
        // were the recorded exception (S2b) at this step: no SVG
        // interface chain existed in the bindings to home them
        // on; S3 builds the minimal chain and homes them in
        // group (11) below.
        DefineRegisteredAccessors(nodePrototype, ReceiverBrand.Node,
            ("nodeType", GetNodeType, null),
            ("nodeName", GetNodeName, null),
            ("nodeValue", GetNodeValue, SetNodeValue),
            ("ownerDocument", GetOwnerDocument, null));
        DefineRegisteredAccessors(elementPrototype, ReceiverBrand.Element,
            ("tagName", GetTagName, null),
            ("namespaceURI", GetNamespaceURI, null),
            ("prefix", GetPrefix, null),
            ("localName", GetLocalName, null),
            ("id", GetId, SetId),
            ("classList", GetClassList, null),
            ("shadowRoot", GetShadowRoot, null),
            ("clientWidth", GetClientWidth, null),
            ("clientHeight", GetClientHeight, null),
            ("clientLeft", GetClientLeft, null),
            ("clientTop", GetClientTop, null));
        DefineRegisteredAccessors(elementPrototype, ReceiverBrand.Element,
            ("assignedSlot", GetAssignedSlot, null));
        // Enumerated ARIA reflection (T4): the 20 members of
        // elements-aria-enumerated.js, shared Get/Set dispatching on
        // the registered name through the transcribed enum table.
        DefineRegisteredAccessors(elementPrototype, ReceiverBrand.Element,
            ("ariaAtomic", GetAriaEnum, SetAriaEnum),
            ("ariaAutoComplete", GetAriaEnum, SetAriaEnum),
            ("ariaBusy", GetAriaEnum, SetAriaEnum),
            ("ariaChecked", GetAriaEnum, SetAriaEnum),
            ("ariaCurrent", GetAriaEnum, SetAriaEnum),
            ("ariaDisabled", GetAriaEnum, SetAriaEnum),
            ("ariaExpanded", GetAriaEnum, SetAriaEnum),
            ("ariaHasPopup", GetAriaEnum, SetAriaEnum),
            ("ariaHidden", GetAriaEnum, SetAriaEnum),
            ("ariaInvalid", GetAriaEnum, SetAriaEnum),
            ("ariaLive", GetAriaEnum, SetAriaEnum),
            ("ariaModal", GetAriaEnum, SetAriaEnum),
            ("ariaMultiLine", GetAriaEnum, SetAriaEnum),
            ("ariaMultiSelectable", GetAriaEnum, SetAriaEnum),
            ("ariaOrientation", GetAriaEnum, SetAriaEnum),
            ("ariaPressed", GetAriaEnum, SetAriaEnum),
            ("ariaReadOnly", GetAriaEnum, SetAriaEnum),
            ("ariaRequired", GetAriaEnum, SetAriaEnum),
            ("ariaSelected", GetAriaEnum, SetAriaEnum),
            ("ariaSort", GetAriaEnum, SetAriaEnum));
        // Plain string ARIA reflection (T5): the members of
        // aria-attribute-reflection.html the enumerated table
        // does not cover -- role plus the non-enumerated names.
        DefineRegisteredAccessors(elementPrototype, ReceiverBrand.Element,
            ("role", GetAriaString, SetAriaString),
            ("ariaBrailleLabel", GetAriaString, SetAriaString),
            ("ariaBrailleRoleDescription", GetAriaString, SetAriaString),
            ("ariaColCount", GetAriaString, SetAriaString),
            ("ariaColIndex", GetAriaString, SetAriaString),
            ("ariaColSpan", GetAriaString, SetAriaString),
            ("ariaKeyShortcuts", GetAriaString, SetAriaString),
            ("ariaLabel", GetAriaString, SetAriaString),
            ("ariaLevel", GetAriaString, SetAriaString),
            ("ariaPlaceholder", GetAriaString, SetAriaString),
            ("ariaPosInSet", GetAriaString, SetAriaString),
            ("ariaRelevant", GetAriaString, SetAriaString),
            ("ariaRoleDescription", GetAriaString, SetAriaString),
            ("ariaRowCount", GetAriaString, SetAriaString),
            ("ariaRowIndex", GetAriaString, SetAriaString),
            ("ariaRowSpan", GetAriaString, SetAriaString),
            ("ariaSetSize", GetAriaString, SetAriaString),
            ("ariaValueMax", GetAriaString, SetAriaString),
            ("ariaValueMin", GetAriaString, SetAriaString),
            ("ariaValueNow", GetAriaString, SetAriaString),
            ("ariaValueText", GetAriaString, SetAriaString));
        // Element-reference ARIA reflection (F4): the singular
        // plus the seven FrozenArray members. ariaErrorMessageElement
        // (singular) is deliberately absent -- the file asserts
        // `'ariaErrorMessageElement' in el` is false.
        DefineRegisteredAccessors(elementPrototype, ReceiverBrand.Element,
            ("ariaActiveDescendantElement", GetAriaElement, SetAriaElement),
            ("ariaErrorMessageElements", GetAriaElements, SetAriaElements),
            ("ariaDetailsElements", GetAriaElements, SetAriaElements),
            ("ariaControlsElements", GetAriaElements, SetAriaElements),
            ("ariaDescribedByElements", GetAriaElements, SetAriaElements),
            ("ariaFlowToElements", GetAriaElements, SetAriaElements),
            ("ariaLabelledByElements", GetAriaElements, SetAriaElements),
            ("ariaOwnsElements", GetAriaElements, SetAriaElements));
        // Event-handler IDL attribute (T6): node-level handler for
        // the only internally dispatched mouse event; page-
        // dispatched events of any type reach the same slot.
        // A3: the remaining GlobalEventHandlers names (same
        // generic getter/setter, routed by property name).
        DefineRegisteredAccessors(elementPrototype, ReceiverBrand.Element,
            HandlerAccessorEntries(A3GlobalHandlerTypes, includeClick: true));
        DefineRegisteredAccessors(textPrototype, ReceiverBrand.Text,
            ("assignedSlot", GetAssignedSlot, null));
        DefineRegisteredAccessors(htmlElementPrototype, ReceiverBrand.Element,
            ("dataset", GetDataset, null),
            ("style", GetStyle, null));
        DefineRegisteredAccessors(htmlElementPrototype, ReceiverBrand.HtmlElement,
            ("lang", GetLang, SetLang),
            ("hidden", GetHidden, SetHidden),
            ("offsetWidth", GetOffsetWidth, null),
            ("offsetHeight", GetOffsetHeight, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLInputElement"], ReceiverBrand.HtmlInputElement,
            ("value", GetValue, SetValue),
            ("checked", GetChecked, SetChecked),
            ("files", GetInputFiles, SetInputFiles),
            ("validity", GetValidity, null),
            ("validationMessage", GetValidationMessage, null),
            ("selectionStart", GetSelectionStart, SetSelectionStart),
            ("selectionEnd", GetSelectionEnd, SetSelectionEnd),
            ("selectionDirection", GetSelectionDirection, null),
            ("labels", GetLabels, null),
            ("form", GetControlForm, null),
            ("src", GetSrc, SetSrc),
            ("max", GetGaugeMax, SetGaugeMax),
            ("min", GetGaugeMin, SetGaugeMin));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTextAreaElement"], ReceiverBrand.HtmlTextAreaElement,
            ("value", GetValue, SetValue),
            ("validity", GetValidity, null),
            ("validationMessage", GetValidationMessage, null),
            ("selectionStart", GetSelectionStart, SetSelectionStart),
            ("selectionEnd", GetSelectionEnd, SetSelectionEnd),
            ("selectionDirection", GetSelectionDirection, null),
            ("form", GetControlForm, null),
            ("labels", GetLabels, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLSelectElement"], ReceiverBrand.HtmlSelectElement,
            ("value", GetValue, SetValue),
            ("validity", GetValidity, null),
            ("validationMessage", GetValidationMessage, null),
            ("selectedIndex", GetSelectedIndex, SetSelectedIndex),
            ("form", GetControlForm, null),
            ("labels", GetLabels, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLButtonElement"], ReceiverBrand.HtmlButtonElement,
            ("value", GetValue, SetValue),
            ("validity", GetValidity, null),
            ("validationMessage", GetValidationMessage, null),
            ("form", GetControlForm, null),
            ("labels", GetLabels, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLFieldSetElement"], ReceiverBrand.HtmlFieldSetElement,
            ("validity", GetValidity, null),
            ("form", GetControlForm, null),
            ("validationMessage", GetValidationMessage, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLOutputElement"], ReceiverBrand.HtmlOutputElement,
            ("value", GetValue, SetValue),
            ("validity", GetValidity, null),
            ("form", GetControlForm, null),
            ("validationMessage", GetValidationMessage, null),
            ("labels", GetLabels, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLMeterElement"], ReceiverBrand.HtmlMeterElement,
            ("value", GetValue, SetValue),
            ("min", GetGaugeMin, SetGaugeMin),
            ("max", GetGaugeMax, SetGaugeMax),
            ("low", GetGaugeLow, SetGaugeLow),
            ("high", GetGaugeHigh, SetGaugeHigh),
            ("optimum", GetGaugeOptimum, SetGaugeOptimum),
            ("labels", GetLabels, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLProgressElement"], ReceiverBrand.HtmlProgressElement,
            ("value", GetValue, SetValue),
            ("max", GetGaugeMax, SetGaugeMax),
            ("position", GetGaugePosition, null),
            ("labels", GetLabels, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLDataElement"], ReceiverBrand.HtmlDataElement,
            ("value", GetValue, SetValue));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLLIElement"], ReceiverBrand.HtmlLiElement,
            ("value", GetValue, SetValue));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLOptionElement"], ReceiverBrand.HtmlOptionElement,
            ("value", GetValue, SetValue));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLLabelElement"], ReceiverBrand.HtmlLabelElement,
            ("control", GetLabelControl, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLFormElement"], ReceiverBrand.HtmlFormElement,
            ("rel", GetRel, SetRel));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLIFrameElement"], ReceiverBrand.HtmlIFrameElement,
            ("src", GetSrc, SetSrc),
            ("srcdoc", GetIframeSrcdoc, SetIframeSrcdoc),
            ("width", GetIframeWidth, SetIframeWidth),
            ("height", GetIframeHeight, SetIframeHeight),
            ("sandbox", GetSandbox, null),
            ("contentDocument", GetContentDocument, null),
            ("contentWindow", GetContentWindow, null),
            ("align", GetIframeAlign, SetIframeAlign),
            ("scrolling", GetIframeScrolling, SetIframeScrolling),
            ("frameBorder", GetIframeFrameBorder, SetIframeFrameBorder),
            ("longDesc", GetIframeLongDesc, SetIframeLongDesc),
            ("marginHeight", GetIframeMarginHeight, SetIframeMarginHeight),
            ("marginWidth", GetIframeMarginWidth, SetIframeMarginWidth));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLAnchorElement"], ReceiverBrand.HtmlAnchorElement,
            ("href", GetAnchorPart, SetAnchorPart),
            ("origin", GetAnchorPart, null),
            ("protocol", GetAnchorPart, SetAnchorPart),
            ("username", GetAnchorPart, SetAnchorPart),
            ("password", GetAnchorPart, SetAnchorPart),
            ("host", GetAnchorPart, SetAnchorPart),
            ("hostname", GetAnchorPart, SetAnchorPart),
            ("port", GetAnchorPart, SetAnchorPart),
            ("pathname", GetAnchorPart, SetAnchorPart),
            ("search", GetAnchorPart, SetAnchorPart),
            ("hash", GetAnchorPart, SetAnchorPart),
            ("rel", GetRel, SetRel));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLAreaElement"], ReceiverBrand.HtmlAreaElement,
            ("href", GetAnchorPart, SetAnchorPart),
            ("origin", GetAnchorPart, null),
            ("protocol", GetAnchorPart, SetAnchorPart),
            ("username", GetAnchorPart, SetAnchorPart),
            ("password", GetAnchorPart, SetAnchorPart),
            ("host", GetAnchorPart, SetAnchorPart),
            ("hostname", GetAnchorPart, SetAnchorPart),
            ("port", GetAnchorPart, SetAnchorPart),
            ("pathname", GetAnchorPart, SetAnchorPart),
            ("search", GetAnchorPart, SetAnchorPart),
            ("hash", GetAnchorPart, SetAnchorPart),
            ("rel", GetRel, SetRel));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLBaseElement"], ReceiverBrand.HtmlBaseElement,
            ("href", GetHref, SetHref));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLLinkElement"], ReceiverBrand.HtmlLinkElement,
            ("href", GetHref, SetHref),
            ("rel", GetRel, SetRel));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLImageElement"], ReceiverBrand.HtmlImageElement,
            ("src", GetSrc, SetSrc));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLSourceElement"], ReceiverBrand.HtmlSourceElement,
            ("src", GetSrc, SetSrc));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTrackElement"], ReceiverBrand.HtmlTrackElement,
            ("src", GetSrc, SetSrc));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLEmbedElement"], ReceiverBrand.HtmlEmbedElement,
            ("src", GetSrc, SetSrc));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLMediaElement"], ReceiverBrand.HtmlMediaElement,
            ("src", GetSrc, SetSrc));
        // Section 287: the rest of the HTMLMediaElement
        // surface (the media block-out behind the null
        // backend). The candidate carried these members in
        // the shared element tables; on the S-architecture
        // they register on the declaring interface's
        // prototype under its brand, like every other
        // migrated member. The nine WebIDL constants are
        // excluded here: InstallMedia installs them as
        // value descriptors on the interface objects and
        // prototypes (the InstallNodeConstants pattern).
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLMediaElement"], ReceiverBrand.HtmlMediaElement,
            MediaElementValues()
                .Where(v => !MediaConstantNames.Contains(v.Item1))
                .Select(v => (v.Item1, v.Item2, v.Item3))
                .ToArray());
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLMediaElement"], ReceiverBrand.HtmlMediaElement,
            ("load", callMediaLoad, 0),
            ("canPlayType", callMediaCanPlayType, 1),
            ("play", callMediaPlay, 0),
            ("pause", callMediaPause, 0),
            ("fastSeek", callMediaFastSeek, 1),
            ("getStartDate", callMediaGetStartDate, 0),
            ("addTextTrack", callMediaAddTextTrack, 1));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLDetailsElement"], ReceiverBrand.HtmlDetailsElement,
            ("open", GetOpen, SetOpen),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLDialogElement"], ReceiverBrand.HtmlDialogElement,
            ("open", GetOpen, SetOpen),
            ("returnValue", GetReturnValue, SetReturnValue));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTemplateElement"], ReceiverBrand.HtmlTemplateElement,
            ("content", GetTemplateContent, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLSlotElement"], ReceiverBrand.HtmlSlotElement,
            ("name", GetSlotName, SetSlotName));
        // (13) IDL reflection sweep (surface 4): the reflected
        // attributes the section 288 ledger entry enumerates, homed on
        // their declaring interfaces under per-interface
        // brands. Table-driven: the generic Reflect* factories
        // serve the mechanical reflections; the named
        // Get/Set* customs serve the prose-defined ones. The
        // on* event-handler family is out (attribute-text
        // compilation subsystem -- checklist gap class).
        // HTMLElement globals: title, contentEditable,
        // translate, dir, accessKey, draggable, spellcheck,
        // writingSuggestions, autocapitalize, autocorrect,
        // autofocus, inert, tabIndex, enterKeyHint, inputMode,
        // popover, popoverTarget*, headingOffset, headingReset,
        // htmlCustomElementRegistry (lang/hidden predate).
        DefineRegisteredAccessors(htmlElementPrototype, ReceiverBrand.HtmlElement,
            ("title", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "title", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "title", value, out ex)),
            ("contentEditable", GetContentEditable, SetContentEditable),
            ("translate", GetTranslate, SetTranslate),
            ("dir", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "dir", DirKeywords, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "dir", value, out ex)),
            ("accessKey", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "accesskey", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "accesskey", value, out ex)),
            ("draggable", GetDraggable, SetDraggable),
            ("spellcheck", GetSpellcheck, SetSpellcheck),
            ("writingSuggestions", GetWritingSuggestions, SetWritingSuggestions),
            ("autocapitalize", GetAutocapitalize, SetAutocapitalize),
            ("autocorrect", GetAutocorrect, SetAutocorrect),
            ("autofocus", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "autofocus", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "autofocus", value, out ex)),
            ("inert", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "inert", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "inert", value, out ex)),
            ("tabIndex", GetTabIndex, SetTabIndex),
            ("enterKeyHint", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "enterkeyhint", EnterKeyHintKeywords, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "enterkeyhint", value, out ex)),
            ("inputMode", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "inputmode", InputModeKeywords, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "inputmode", value, out ex)),
            ("popover", (ctx, obj, name, out ex) => ReflectNullableEnumGet(ctx, obj, "popover", PopoverKeywords, null, "", out ex), (ctx, obj, name, value, out ex) => ReflectNullableEnumSet(ctx, obj, "popover", value, out ex)),
            ("popoverTargetElement", GetPopoverTargetElement, SetPopoverTargetElement),
            ("popoverTargetAction", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "popovertargetaction", PopoverTargetActionKeywords, "toggle", "toggle", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "popovertargetaction", value, out ex)),
            ("headingOffset", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "headingoffset", null, false, 0, 8, true, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "headingoffset", value, null, false, out ex)),
            ("headingReset", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "headingreset", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "headingreset", value, out ex)),
            ("htmlCustomElementRegistry", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "customelementregistry", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "customelementregistry", value, out ex)));
        // The HTMLOrSVGOrMathMLElement mixin members on the SVG
        // chain (autofocus/tabIndex; nonce needs the crypto slot
        // -- checklist gap, not served).
        DefineRegisteredAccessors(svgElementPrototype, ReceiverBrand.SvgElement,
            ("autofocus", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "autofocus", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "autofocus", value, out ex)),
            ("tabIndex", GetTabIndex, SetTabIndex));
        // Document.dir.
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            ("dir", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "dir", DirKeywords, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "dir", value, out ex)));
        // html version; base target; meta set; style media;
        // body obsoletes; heading/paragraph/hr/pre/div/br/legend
        // obsoletes share the same factories.
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLHtmlElement"], ReceiverBrand.HtmlHtmlElement,
            ("version", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "version", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "version", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLBaseElement"], ReceiverBrand.HtmlBaseElement,
            ("target", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "target", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "target", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLMetaElement"], ReceiverBrand.HtmlMetaElement,
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("httpEquiv", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "http-equiv", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "http-equiv", value, out ex)),
            ("content", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "content", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "content", value, out ex)),
            ("media", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "media", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "media", value, out ex)),
            ("scheme", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "scheme", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "scheme", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLStyleElement"], ReceiverBrand.HtmlStyleElement,
            ("media", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "media", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "media", value, out ex)),
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)),
            ("sheet", getStyleElementSheet, null),
            ("onload", GetScriptOnload, SetScriptOnload),
            ("onerror", GetScriptOnerror, SetScriptOnerror));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLBodyElement"], ReceiverBrand.HtmlBodyElement,
            ("text", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "text", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "text", value, out ex)),
            ("link", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "link", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "link", value, out ex)),
            ("vLink", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "vlink", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "vlink", value, out ex)),
            ("aLink", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "alink", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "alink", value, out ex)),
            ("bgColor", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "bgcolor", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "bgcolor", value, out ex)),
            ("background", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "background", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "background", value, out ex)));
        // Obsolete alignment surfaces (h1-h6, p, hr, pre, div,
        // ul, menu, dl, br, legend): plain reflections kept
        // for compatibility, like the rest of the sweep.
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLHeadingElement"], ReceiverBrand.HtmlHeadingElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLParagraphElement"], ReceiverBrand.HtmlParagraphElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLHRElement"], ReceiverBrand.HtmlHRElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)),
            ("color", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "color", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "color", value, out ex)),
            ("noShade", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "noshade", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "noshade", value, out ex)),
            ("size", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "size", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "size", value, out ex)),
            ("width", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "width", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "width", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLPreElement"], ReceiverBrand.HtmlPreElement,
            ("width", (ctx, obj, name, out ex) => ReflectLongGet(ctx, obj, "width", null, false, out ex), (ctx, obj, name, value, out ex) => ReflectLongSet(ctx, obj, "width", value, false, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLDivElement"], ReceiverBrand.HtmlDivElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLBRElement"], ReceiverBrand.HtmlBRElement,
            ("clear", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "clear", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "clear", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLLegendElement"], ReceiverBrand.HtmlLegendElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLOListElement"], ReceiverBrand.HtmlOListElement,
            ("reversed", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "reversed", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "reversed", value, out ex)),
            ("start", (ctx, obj, name, out ex) => ReflectLongGet(ctx, obj, "start", 1, false, out ex), (ctx, obj, name, value, out ex) => ReflectLongSet(ctx, obj, "start", value, false, out ex)),
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)),
            ("compact", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "compact", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "compact", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLUListElement"], ReceiverBrand.HtmlUListElement,
            ("compact", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "compact", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "compact", value, out ex)),
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLMenuElement"], ReceiverBrand.HtmlMenuElement,
            ("compact", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "compact", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "compact", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLDListElement"], ReceiverBrand.HtmlDListElement,
            ("compact", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "compact", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "compact", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLLIElement"], ReceiverBrand.HtmlLiElement,
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLQuoteElement"], ReceiverBrand.HtmlQuoteElement,
            ("cite", (ctx, obj, name, out ex) => ReflectUrlGet(ctx, obj, "cite", out ex), (ctx, obj, name, value, out ex) => ReflectUrlSet(ctx, obj, "cite", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLModElement"], ReceiverBrand.HtmlModElement,
            ("cite", (ctx, obj, name, out ex) => ReflectUrlGet(ctx, obj, "cite", out ex), (ctx, obj, name, value, out ex) => ReflectUrlSet(ctx, obj, "cite", value, out ex)),
            ("dateTime", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "datetime", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "datetime", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTimeElement"], ReceiverBrand.HtmlTimeElement,
            ("dateTime", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "datetime", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "datetime", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLAnchorElement"], ReceiverBrand.HtmlAnchorElement,
            ("target", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "target", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "target", value, out ex)),
            ("download", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "download", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "download", value, out ex)),
            ("ping", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "ping", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "ping", value, out ex)),
            ("referrerPolicy", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "referrerpolicy", ValidReferrerPolicies, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "referrerpolicy", value, out ex)),
            ("hreflang", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "hreflang", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "hreflang", value, out ex)),
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLAreaElement"], ReceiverBrand.HtmlAreaElement,
            ("alt", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "alt", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "alt", value, out ex)),
            ("coords", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "coords", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "coords", value, out ex)),
            ("shape", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "shape", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "shape", value, out ex)),
            ("target", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "target", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "target", value, out ex)),
            ("download", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "download", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "download", value, out ex)),
            ("ping", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "ping", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "ping", value, out ex)),
            ("referrerPolicy", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "referrerpolicy", ValidReferrerPolicies, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "referrerpolicy", value, out ex)),
            ("noHref", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "nohref", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "nohref", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLLinkElement"], ReceiverBrand.HtmlLinkElement,
            ("crossOrigin", (ctx, obj, name, out ex) => ReflectNullableEnumGet(ctx, obj, "crossorigin", CrossOriginKeywords, null, "anonymous", out ex), (ctx, obj, name, value, out ex) => ReflectNullableEnumSet(ctx, obj, "crossorigin", value, out ex)),
            ("as", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "as", AsKeywords, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "as", value, out ex)),
            ("media", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "media", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "media", value, out ex)),
            ("integrity", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "integrity", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "integrity", value, out ex)),
            ("hreflang", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "hreflang", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "hreflang", value, out ex)),
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)),
            ("imageSrcset", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "imagesrcset", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "imagesrcset", value, out ex)),
            ("imageSizes", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "imagesizes", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "imagesizes", value, out ex)),
            ("referrerPolicy", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "referrerpolicy", ValidReferrerPolicies, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "referrerpolicy", value, out ex)),
            ("disabled", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disabled", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disabled", value, out ex)),
            ("fetchPriority", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "fetchpriority", FetchPriorityKeywords, "auto", "auto", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "fetchpriority", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLSourceElement"], ReceiverBrand.HtmlSourceElement,
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)),
            ("srcset", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "srcset", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "srcset", value, out ex)),
            ("sizes", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "sizes", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "sizes", value, out ex)),
            ("media", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "media", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "media", value, out ex)),
            ("width", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "width", null, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "width", value, null, false, out ex)),
            ("height", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "height", null, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "height", value, null, false, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLImageElement"], ReceiverBrand.HtmlImageElement,
            ("alt", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "alt", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "alt", value, out ex)),
            ("srcset", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "srcset", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "srcset", value, out ex)),
            ("sizes", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "sizes", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "sizes", value, out ex)),
            ("crossOrigin", (ctx, obj, name, out ex) => ReflectNullableEnumGet(ctx, obj, "crossorigin", CrossOriginKeywords, null, "anonymous", out ex), (ctx, obj, name, value, out ex) => ReflectNullableEnumSet(ctx, obj, "crossorigin", value, out ex)),
            ("useMap", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "usemap", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "usemap", value, out ex)),
            ("isMap", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "ismap", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "ismap", value, out ex)),
            ("width", GetImageWidth, SetImageWidth),
            ("height", GetImageHeight, SetImageHeight),
            ("decoding", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "decoding", DecodingKeywords, "auto", "auto", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "decoding", value, out ex)),
            ("loading", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "loading", LoadingKeywords, "eager", "eager", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "loading", value, out ex)),
            ("referrerPolicy", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "referrerpolicy", ValidReferrerPolicies, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "referrerpolicy", value, out ex)),
            ("fetchPriority", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "fetchpriority", FetchPriorityKeywords, "auto", "auto", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "fetchpriority", value, out ex)),
            ("complete", GetImageComplete, null),
            ("naturalWidth", GetImageNaturalWidth, null),
            ("naturalHeight", GetImageNaturalHeight, null),
            ("currentSrc", GetImageCurrentSrc, null));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLImageElement"], ReceiverBrand.HtmlImageElement,
            ("decode", CallImageDecode, 0));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLIFrameElement"], ReceiverBrand.HtmlIFrameElement,
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("allow", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "allow", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "allow", value, out ex)),
            ("allowFullscreen", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "allowfullscreen", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "allowfullscreen", value, out ex)),
            ("referrerPolicy", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "referrerpolicy", ValidReferrerPolicies, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "referrerpolicy", value, out ex)),
            ("loading", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "loading", LoadingKeywords, "eager", "eager", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "loading", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLEmbedElement"], ReceiverBrand.HtmlEmbedElement,
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)),
            ("width", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "width", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "width", value, out ex)),
            ("height", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "height", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "height", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLObjectElement"], ReceiverBrand.HtmlObjectElement,
            ("data", (ctx, obj, name, out ex) => ReflectUrlGet(ctx, obj, "data", out ex), (ctx, obj, name, value, out ex) => ReflectUrlSet(ctx, obj, "data", value, out ex)),
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("width", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "width", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "width", value, out ex)),
            ("height", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "height", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "height", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLParamElement"], ReceiverBrand.HtmlParamElement,
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("value", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "value", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "value", value, out ex)),
            ("type", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "type", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "type", value, out ex)),
            ("valueType", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "valuetype", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "valuetype", value, out ex)));
        // Section 287 owns the media surface on this prototype (its
        // MediaElementValues table in MediaSurface.cs); the one member it
        // does not carry, disableRemotePlayback, is registered here
        // (section 288).
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLMediaElement"], ReceiverBrand.HtmlMediaElement,
            ("disableRemotePlayback", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disableremoteplayback", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disableremoteplayback", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLMapElement"], ReceiverBrand.HtmlMapElement,
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTableElement"], ReceiverBrand.HtmlTableElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)),
            ("bgColor", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "bgcolor", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "bgcolor", value, out ex)),
            ("border", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "border", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "border", value, out ex)),
            ("cellPadding", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "cellpadding", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "cellpadding", value, out ex)),
            ("cellSpacing", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "cellspacing", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "cellspacing", value, out ex)),
            ("frame", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "frame", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "frame", value, out ex)),
            ("rules", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "rules", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "rules", value, out ex)),
            ("summary", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "summary", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "summary", value, out ex)),
            ("width", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "width", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "width", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTableCaptionElement"], ReceiverBrand.HtmlTableCaptionElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTableColElement"], ReceiverBrand.HtmlTableColElement,
            ("span", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "span", 1, false, 1, 1000, true, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "span", value, 1, false, out ex)),
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)),
            ("ch", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "char", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "char", value, out ex)),
            ("chOff", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "charoff", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "charoff", value, out ex)),
            ("vAlign", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "valign", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "valign", value, out ex)),
            ("width", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "width", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "width", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTableSectionElement"], ReceiverBrand.HtmlTableSectionElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)),
            ("ch", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "char", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "char", value, out ex)),
            ("chOff", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "charoff", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "charoff", value, out ex)),
            ("vAlign", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "valign", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "valign", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTableRowElement"], ReceiverBrand.HtmlTableRowElement,
            ("align", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "align", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "align", value, out ex)),
            ("bgColor", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "bgcolor", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "bgcolor", value, out ex)),
            ("ch", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "char", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "char", value, out ex)),
            ("chOff", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "charoff", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "charoff", value, out ex)),
            ("vAlign", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "valign", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "valign", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTableCellElement"], ReceiverBrand.HtmlTableCellElement,
            ("colSpan", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "colspan", 1, false, 1, 1000, true, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "colspan", value, 1, false, out ex)),
            ("rowSpan", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "rowspan", 1, false, 0, 65534, true, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "rowspan", value, 1, false, out ex)),
            ("headers", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "headers", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "headers", value, out ex)),
            ("abbr", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "abbr", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "abbr", value, out ex)),
            ("scope", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "scope", ScopeKeywords, "auto", "auto", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "scope", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTrackElement"], ReceiverBrand.HtmlTrackElement,
            ("kind", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "kind", TrackKindKeywords, "subtitles", "metadata", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "kind", value, out ex)),
            ("srclang", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "srclang", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "srclang", value, out ex)),
            ("label", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "label", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "label", value, out ex)),
            ("default", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "default", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "default", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLFormElement"], ReceiverBrand.HtmlFormElement,
            ("acceptCharset", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "accept-charset", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "accept-charset", value, out ex)),
            ("action", GetAction, SetAction),
            ("autocomplete", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "autocomplete", OnOffKeywords, "on", "on", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "autocomplete", value, out ex)),
            ("enctype", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "enctype", EnctypeKeywords, "application/x-www-form-urlencoded", "application/x-www-form-urlencoded", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "enctype", value, out ex)),
            ("encoding", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "enctype", EnctypeKeywords, "application/x-www-form-urlencoded", "application/x-www-form-urlencoded", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "enctype", value, out ex)),
            ("method", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "method", MethodKeywords, "get", "get", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "method", value, out ex)),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("noValidate", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "novalidate", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "novalidate", value, out ex)),
            ("target", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "target", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "target", value, out ex)),
            ("elements", GetFormElements, null),
            ("length", GetFormLength, null));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLLabelElement"], ReceiverBrand.HtmlLabelElement,
            ("htmlFor", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "for", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "for", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLInputElement"], ReceiverBrand.HtmlInputElement,
            ("accept", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "accept", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "accept", value, out ex)),
            ("alpha", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "alpha", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "alpha", value, out ex)),
            ("alt", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "alt", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "alt", value, out ex)),
            ("autocomplete", GetAutocomplete, SetAutocomplete),
            ("defaultChecked", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "checked", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "checked", value, out ex)),
            ("colorSpace", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "colorspace", ColorSpaceKeywords, "limited-srgb", "limited-srgb", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "colorspace", value, out ex)),
            ("dirName", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "dirname", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "dirname", value, out ex)),
            ("disabled", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disabled", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disabled", value, out ex)),
            ("formAction", GetFormAction, SetFormAction),
            ("formEnctype", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "formenctype", EnctypeKeywords, "", "application/x-www-form-urlencoded", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "formenctype", value, out ex)),
            ("formMethod", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "formmethod", MethodKeywords, "", "get", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "formmethod", value, out ex)),
            ("formNoValidate", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "formnovalidate", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "formnovalidate", value, out ex)),
            ("formTarget", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "formtarget", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "formtarget", value, out ex)),
            ("height", GetInputDimension, SetInputDimension),
            ("width", GetInputDimension, SetInputDimension),
            ("maxLength", (ctx, obj, name, out ex) => ReflectLongGet(ctx, obj, "maxlength", -1, true, out ex), (ctx, obj, name, value, out ex) => ReflectLongSet(ctx, obj, "maxlength", value, true, out ex)),
            ("minLength", (ctx, obj, name, out ex) => ReflectLongGet(ctx, obj, "minlength", -1, true, out ex), (ctx, obj, name, value, out ex) => ReflectLongSet(ctx, obj, "minlength", value, true, out ex)),
            ("multiple", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "multiple", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "multiple", value, out ex)),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("pattern", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "pattern", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "pattern", value, out ex)),
            ("placeholder", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "placeholder", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "placeholder", value, out ex)),
            ("readOnly", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "readonly", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "readonly", value, out ex)),
            ("required", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "required", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "required", value, out ex)),
            ("size", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "size", 20, true, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "size", value, 20, true, out ex)),
            ("step", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "step", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "step", value, out ex)),
            ("switch", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "switch", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "switch", value, out ex)),
            ("type", GetInputTypeReflect, SetInputTypeReflect),
            ("defaultValue", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "value", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "value", value, out ex)),
            ("popoverTargetElement", GetPopoverTargetElement, SetPopoverTargetElement),
            ("popoverTargetAction", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "popovertargetaction", PopoverTargetActionKeywords, "toggle", "toggle", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "popovertargetaction", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLButtonElement"], ReceiverBrand.HtmlButtonElement,
            ("command", GetButtonCommand, SetButtonCommand),
            ("commandForElement", GetCommandForElement, SetCommandForElement),
            ("disabled", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disabled", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disabled", value, out ex)),
            ("formAction", GetFormAction, SetFormAction),
            ("formEnctype", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "formenctype", EnctypeKeywords, "", "application/x-www-form-urlencoded", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "formenctype", value, out ex)),
            ("formMethod", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "formmethod", MethodKeywords, "", "get", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "formmethod", value, out ex)),
            ("formNoValidate", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "formnovalidate", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "formnovalidate", value, out ex)),
            ("formTarget", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "formtarget", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "formtarget", value, out ex)),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("type", GetButtonType, SetButtonType),
            ("popoverTargetElement", GetPopoverTargetElement, SetPopoverTargetElement),
            ("popoverTargetAction", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "popovertargetaction", PopoverTargetActionKeywords, "toggle", "toggle", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "popovertargetaction", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLSelectElement"], ReceiverBrand.HtmlSelectElement,
            ("autocomplete", GetAutocomplete, SetAutocomplete),
            ("disabled", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disabled", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disabled", value, out ex)),
            ("multiple", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "multiple", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "multiple", value, out ex)),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("required", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "required", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "required", value, out ex)),
            ("size", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "size", 0, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "size", value, 0, false, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLOptGroupElement"], ReceiverBrand.HtmlOptGroupElement,
            ("disabled", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disabled", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disabled", value, out ex)),
            ("label", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "label", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "label", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLOptionElement"], ReceiverBrand.HtmlOptionElement,
            ("disabled", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disabled", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disabled", value, out ex)),
            ("defaultSelected", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "selected", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "selected", value, out ex)),
            ("label", GetOptionLabel, SetOptionLabel));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTextAreaElement"], ReceiverBrand.HtmlTextAreaElement,
            ("autocomplete", GetAutocomplete, SetAutocomplete),
            ("cols", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "cols", 20, true, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "cols", value, 20, true, out ex)),
            ("dirName", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "dirname", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "dirname", value, out ex)),
            ("disabled", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disabled", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disabled", value, out ex)),
            ("maxLength", (ctx, obj, name, out ex) => ReflectLongGet(ctx, obj, "maxlength", -1, true, out ex), (ctx, obj, name, value, out ex) => ReflectLongSet(ctx, obj, "maxlength", value, true, out ex)),
            ("minLength", (ctx, obj, name, out ex) => ReflectLongGet(ctx, obj, "minlength", -1, true, out ex), (ctx, obj, name, value, out ex) => ReflectLongSet(ctx, obj, "minlength", value, true, out ex)),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("placeholder", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "placeholder", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "placeholder", value, out ex)),
            ("readOnly", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "readonly", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "readonly", value, out ex)),
            ("required", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "required", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "required", value, out ex)),
            ("rows", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "rows", 2, true, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "rows", value, 2, true, out ex)),
            ("wrap", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "wrap", WrapKeywords, "soft", "soft", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "wrap", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLOutputElement"], ReceiverBrand.HtmlOutputElement,
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLFieldSetElement"], ReceiverBrand.HtmlFieldSetElement,
            ("disabled", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "disabled", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "disabled", value, out ex)),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLDialogElement"], ReceiverBrand.HtmlDialogElement,
            ("closedBy", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "closedby", ClosedByKeywords, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "closedby", value, out ex)));
        DefineRegisteredAccessors(scriptElementPrototype, ReceiverBrand.ScriptElement,
            ("fetchPriority", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "fetchpriority", FetchPriorityKeywords, "auto", "auto", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "fetchpriority", value, out ex)),
            ("charset", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "charset", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "charset", value, out ex)),
            ("event", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "event", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "event", value, out ex)),
            ("htmlFor", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "for", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "for", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLTemplateElement"], ReceiverBrand.HtmlTemplateElement,
            ("htmlFor", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "for", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "for", value, out ex)),
            ("shadowRootMode", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "shadowrootmode", ShadowRootModeKeywords, "", "", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "shadowrootmode", value, out ex)),
            ("shadowRootDelegatesFocus", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "shadowrootdelegatesfocus", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "shadowrootdelegatesfocus", value, out ex)),
            ("shadowRootSerializable", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "shadowrootserializable", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "shadowrootserializable", value, out ex)),
            ("shadowRootSlotAssignment", (ctx, obj, name, out ex) => ReflectEnumGet(ctx, obj, "shadowrootslotassignment", ShadowRootSlotAssignmentKeywords, "named", "named", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "shadowrootslotassignment", value, out ex)),
            ("shadowRootClonable", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "shadowrootclonable", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "shadowrootclonable", value, out ex)),
            ("shadowRootCustomElementRegistry", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "shadowrootcustomelementregistry", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "shadowrootcustomelementregistry", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLCanvasElement"], ReceiverBrand.HtmlCanvasElement,
            ("width", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "width", 300, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "width", value, 300, false, out ex)),
            ("height", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "height", 150, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "height", value, 150, false, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLMarqueeElement"], ReceiverBrand.HtmlMarqueeElement,
            ("behavior", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "behavior", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "behavior", value, out ex)),
            ("bgColor", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "bgcolor", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "bgcolor", value, out ex)),
            ("direction", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "direction", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "direction", value, out ex)),
            ("height", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "height", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "height", value, out ex)),
            ("width", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "width", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "width", value, out ex)),
            ("hspace", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "hspace", 0, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "hspace", value, 0, false, out ex)),
            ("vspace", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "vspace", 0, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "vspace", value, 0, false, out ex)),
            ("scrollAmount", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "scrollamount", 6, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "scrollamount", value, 6, false, out ex)),
            ("scrollDelay", (ctx, obj, name, out ex) => ReflectULongGet(ctx, obj, "scrolldelay", 85, false, 0, 0, false, out ex), (ctx, obj, name, value, out ex) => ReflectULongSet(ctx, obj, "scrolldelay", value, 85, false, out ex)),
            ("loop", GetMarqueeLoop, SetMarqueeLoop),
            ("trueSpeed", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "truespeed", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "truespeed", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLFrameSetElement"], ReceiverBrand.HtmlFrameSetElement,
            ("cols", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "cols", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "cols", value, out ex)),
            ("rows", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "rows", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "rows", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLFrameElement"], ReceiverBrand.HtmlFrameElement,
            ("frameBorder", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "frameborder", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "frameborder", value, out ex)),
            ("scrolling", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "scrolling", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "scrolling", value, out ex)),
            ("marginHeight", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "marginheight", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "marginheight", value, out ex)),
            ("marginWidth", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "marginwidth", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "marginwidth", value, out ex)),
            ("name", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "name", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "name", value, out ex)),
            ("noResize", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "noresize", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "noresize", value, out ex)),
            ("longDesc", (ctx, obj, name, out ex) => ReflectUrlGet(ctx, obj, "longdesc", out ex), (ctx, obj, name, value, out ex) => ReflectUrlSet(ctx, obj, "longdesc", value, out ex)),
            ("src", (ctx, obj, name, out ex) => ReflectUrlGet(ctx, obj, "src", out ex), (ctx, obj, name, value, out ex) => ReflectUrlSet(ctx, obj, "src", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLDirectoryElement"], ReceiverBrand.HtmlDirectoryElement,
            ("compact", (ctx, obj, name, out ex) => ReflectBoolGet(ctx, obj, "compact", out ex), (ctx, obj, name, value, out ex) => ReflectBoolSet(ctx, obj, "compact", value, out ex)));
        DefineRegisteredAccessors(tagInterfacePrototypes["HTMLFontElement"], ReceiverBrand.HtmlFontElement,
            ("color", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "color", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "color", value, out ex)),
            ("face", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "face", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "face", value, out ex)),
            ("size", (ctx, obj, name, out ex) => ReflectStringGet(ctx, obj, "size", out ex), (ctx, obj, name, value, out ex) => ReflectStringSet(ctx, obj, "size", value, out ex)));
        // document.currentScript (DS1): the coordinator-owned
        // stack's top, or null outside classic script execution.
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            ("currentScript", GetCurrentScript, null));
        // adoptedStyleSheets (Stage 3 CSSOM lane, queue 8.2): the
        // DocumentOrShadowRoot mixin member, ED CSSOM-1 6.2.3.
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            ("adoptedStyleSheets", getAdoptedStyleSheets, setAdoptedStyleSheets));
        // document.styleSheets (G2): the live document-order list
        // of the document's <style> sheets (link sheets are not
        // modelled yet -- see the G2 report's remainder).
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            ("styleSheets", getStyleSheets, null));
        // document.timeline (Web Animations): the document timeline
        // singleton, read off the bridge's animation clock.
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            ("timeline", GetDocumentTimeline, null));
        // The splices: element and document wrappers now resolve
        // through the interface prototypes. The shadow wrapper
        // class's prototype is adopted in InstallCustomElements
        // (its class is created there, after this runs).
        // S2 retarget: the shared element class splices onto
        // HTMLElement.prototype, not Element.prototype. Every
        // element chain still reaches Element.prototype (it is
        // HTMLElement.prototype's parent), but the text and
        // comment chains -- which pass through
        // CharacterData.prototype, Node.prototype's child since
        // S2's pulled-forward re-parenting removed the recorded
        // inversion -- never pass Element.prototype or
        // HTMLElement.prototype at all: a comment's dataset is
        // genuinely absent (Chrome's shape, and the census
        // expectation this step promotes), not present-but-
        // throwing under a brand.
        SpliceClassPrototype(elementClass, htmlElementPrototype);
        SpliceClassPrototype(documentClass, documentPrototype);
        SpliceClassPrototype(scriptElementClass, scriptElementPrototype);
        SpliceClassPrototype(characterDataClass, characterDataPrototype);
        // S3: no splice for the Text class -- InstallInterfaces
        // adopted its class prototype AS Text.prototype (exact
        // immediate identity), so there is no second object to
        // splice onto. The same holds for the Comment, fragment,
        // shadow-root and Attr classes (their adoptions live at
        // their interface creations in InstallInterfaces and
        // InstallCustomElements).
        // S2: the dedicated per-interface classes spliced onto
        // their interface prototypes here. S5: InstallElement-
        // Interfaces now ADOPTS each tag class's prototype as
        // the interface prototype (the per-tag identity work),
        // so there is no second object left to splice onto --
        // the same end state S3 recorded for the Text, Comment,
        // fragment, shadow-root and Attr classes.
        // (11) Interface migration S3 / S2b: the SVG chain's
        // members. dataset / style dual-home on
        // SVGElement.prototype under the Element brand (the
        // HTMLOrForeignElement and ElementCSSInlineStyle mixins
        // include SVGElement; one authoritative operation per
        // including interface, the group-8b shape) -- SVG chains
        // no longer pass HTMLElement.prototype once WrapElement
        // routes them to the SVG classes, so the mixin service
        // must live here or it would leave the SVG chain
        // entirely. focus / blur home here for SVG receivers
        // under the SVGElement brand (Chrome carries the pair on
        // SVGElement.prototype). SVGAElement: href as an
        // SVGAnimatedString (GetSvgHref's cached object) and rel,
        // under the anchor brand.
        DefineRegisteredAccessors(svgElementPrototype, ReceiverBrand.Element,
            ("dataset", GetDataset, null),
            ("style", GetStyle, null));
        DefineRegisteredMethods(svgElementPrototype, ReceiverBrand.SvgElement,
            ("focus", CallFocus, 0),
            ("blur", CallBlur, 0),
            ("createSVGRect", CallCreateSVGRect, 0));
        DefineRegisteredAccessors(svgAElementPrototype, ReceiverBrand.SvgAElement,
            ("href", GetSvgHref, null),
            ("rel", GetRel, SetRel));
        SpliceClassPrototype(svgElementClass, svgElementPrototype);
        SpliceClassPrototype(svgGraphicsElementClass, svgGraphicsElementPrototype);
        SpliceClassPrototype(svgAElementClass, svgAElementPrototype);
        // (12) Interface migration S5: Node completeness, the
        // function-table remainder and the leftover census
        // items. The 32 names the ElementFunctions table still
        // claimed at S3's count home here on their declaring
        // interfaces under their declaring brands (the S1
        // pattern), and the table itself is removed (see
        // ElementFunctions' successor note at the class tables).
        // Node completeness: baseURI and the utility methods the
        // S0 inventory measured absent.
        DefineRegisteredAccessors(nodePrototype, ReceiverBrand.Node,
            ("baseURI", GetBaseURI, null));
        DefineRegisteredMethods(nodePrototype, ReceiverBrand.Node,
            ("getRootNode", CallGetRootNode, 0),
            ("hasChildNodes", CallHasChildNodes, 0),
            ("isEqualNode", CallIsEqualNode, 1),
            ("isSameNode", CallIsSameNode, 1),
            ("normalize", CallNormalize, 0),
            ("compareDocumentPosition", CallCompareDocumentPosition, 1),
            ("lookupPrefix", CallLookupPrefix, 1),
            ("lookupNamespaceURI", CallLookupNamespaceURI, 1),
            ("isDefaultNamespace", CallIsDefaultNamespace, 1));
        // ChildNode on its spec populations: Element and
        // CharacterData here; DocumentType takes a bespoke
        // registration (its wrappers are marker objects carrying
        // no Target, so the brand machinery cannot see them).
        DefineRegisteredMethods(elementPrototype, ReceiverBrand.Element,
            ("remove", CallRemove, 0),
            ("before", CallChildNodeBefore, 0),
            ("after", CallChildNodeAfter, 0),
            ("replaceWith", CallChildNodeReplaceWith, 0));
        DefineRegisteredMethods(characterDataPrototype, ReceiverBrand.CharacterData,
            ("remove", CallRemove, 0),
            ("before", CallChildNodeBefore, 0),
            ("after", CallChildNodeAfter, 0),
            ("replaceWith", CallChildNodeReplaceWith, 0));
        DefineDoctypeChildNodeMethods();
        // Text.wholeText (the Text brand, beside splitText).
        DefineRegisteredAccessors(textPrototype, ReceiverBrand.Text,
            ("wholeText", GetWholeText, null));
        // Element: the namespace attribute family and the
        // remaining table claims (geometry, shadow, collections).
        DefineRegisteredMethods(elementPrototype, ReceiverBrand.Element,
            ("getAttributeNS", CallGetAttributeNS, 2),
            ("setAttributeNS", CallSetAttributeNS, 3),
            ("hasAttributeNS", CallHasAttributeNS, 2),
            ("removeAttributeNS", CallRemoveAttributeNS, 2),
            ("getAttributeNode", CallGetAttributeNode, 1),
            ("getAttributeNodeNS", CallGetAttributeNodeNS, 2),
            ("setAttributeNode", CallSetAttributeNode, 1),
            ("setAttributeNodeNS", CallSetAttributeNodeNS, 1),
            ("getAttributeNames", CallGetAttributeNames, 0),
            ("closest", CallClosest, 1),
            ("getElementsByTagName", CallGetElementsByTagName, 1),
            ("getElementsByClassName", CallGetElementsByClassName, 1),
            ("getElementsByTagNameNS", CallGetElementsByTagNameNS, 2),
            ("getBoundingClientRect", CallGetBoundingClientRect, 0),
            ("getClientRects", CallGetClientRects, 0),
            ("attachShadow", CallAttachShadow, 1),
            ("insertAdjacentHTML", CallInsertAdjacentHTML, 2),
            ("insertAdjacentText", CallInsertAdjacentText, 2),
            ("animate", CallAnimate, 2),
            ("getAnimations", CallGetAnimations, 0));
        // Document: the creation family (createComment included
        // -- the main document gains it here; it previously
        // existed only on detached documents), the collections,
        // animations and the three members that empty the
        // DocumentFunctions table with them.
        DefineRegisteredMethods(documentPrototype, ReceiverBrand.Document,
            ("createElement", CallCreateElement, 1),
            ("createElementNS", CallCreateElementNS, 2),
            ("createTextNode", CallCreateTextNode, 1),
            ("createComment", CallCreateComment, 1),
            ("createDocumentFragment", CallCreateDocumentFragment, 0),
            ("createEvent", CallCreateEvent, 1),
            ("createAttribute", CallCreateAttribute, 1),
            ("createAttributeNS", CallCreateAttributeNS, 2),
            ("getElementsByTagName", CallGetElementsByTagName, 1),
            ("getElementsByClassName", CallGetElementsByClassName, 1),
            ("getElementsByName", CallGetElementsByName, 1),
            ("getElementsByTagNameNS", CallGetElementsByTagNameNS, 2),
            ("getAnimations", CallDocumentGetAnimations, 0),
            ("adoptNode", CallAdoptNode, 1),
            ("hasFocus", CallDocumentHasFocus, 0),
            ("getSelection", CallDocumentGetSelection, 0));
        // DocumentFragment.getElementById (NonElementParentNode):
        // the fragment population searches its own subtree.
        DefineRegisteredMethods(documentFragmentPrototype, ReceiverBrand.Fragment,
            ("getElementById", CallFragmentGetElementById, 1));
        // The per-interface function homes.
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLCanvasElement"], ReceiverBrand.HtmlCanvasElement,
            ("getContext", CallCanvasGetContext, 1),
            ("toDataURL", CallCanvasToDataUrl, 0),
            ("toBlob", CallCanvasToBlob, 1));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLSlotElement"], ReceiverBrand.HtmlSlotElement,
            ("assignedNodes", CallSlotAssignedNodes, 0),
            ("assignedElements", CallSlotAssignedElements, 0));
        DefineRegisteredMethods(htmlElementPrototype, ReceiverBrand.HtmlElement,
            ("click", CallClickElement, 0),
            ("attachInternals", CallAttachInternals, 0));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLFormElement"], ReceiverBrand.HtmlFormElement,
            ("requestSubmit", CallRequestSubmit, 0),
            ("submit", CallSubmitFormElement, 0),
            ("reset", CallFormReset, 0),
            ("checkValidity", CallCheckValidity, 0),
            ("reportValidity", CallReportValidity, 0));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLDialogElement"], ReceiverBrand.HtmlDialogElement,
            ("show", CallDialogShow, 0),
            ("showModal", CallDialogShowModal, 0),
            ("close", CallDialogClose, 0));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLInputElement"], ReceiverBrand.HtmlInputElement,
            ("setSelectionRange", CallSetSelectionRange, 2),
            ("select", CallSelect, 0),
            ("checkValidity", CallCheckValidity, 0),
            ("reportValidity", CallReportValidity, 0),
            ("setCustomValidity", CallSetCustomValidity, 1));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLTextAreaElement"], ReceiverBrand.HtmlTextAreaElement,
            ("setSelectionRange", CallSetSelectionRange, 2),
            ("select", CallSelect, 0),
            ("checkValidity", CallCheckValidity, 0),
            ("reportValidity", CallReportValidity, 0),
            ("setCustomValidity", CallSetCustomValidity, 1));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLButtonElement"], ReceiverBrand.HtmlButtonElement,
            ("checkValidity", CallCheckValidity, 0),
            ("reportValidity", CallReportValidity, 0),
            ("setCustomValidity", CallSetCustomValidity, 1));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLSelectElement"], ReceiverBrand.HtmlSelectElement,
            ("checkValidity", CallCheckValidity, 0),
            ("reportValidity", CallReportValidity, 0),
            ("setCustomValidity", CallSetCustomValidity, 1));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLFieldSetElement"], ReceiverBrand.HtmlFieldSetElement,
            ("checkValidity", CallCheckValidity, 0),
            ("reportValidity", CallReportValidity, 0),
            ("setCustomValidity", CallSetCustomValidity, 1));
        DefineRegisteredMethods(tagInterfacePrototypes["HTMLOutputElement"], ReceiverBrand.HtmlOutputElement,
            ("checkValidity", CallCheckValidity, 0),
            ("reportValidity", CallReportValidity, 0),
            ("setCustomValidity", CallSetCustomValidity, 1));
        DefineRegisteredMethods(svgGraphicsElementPrototype, ReceiverBrand.SvgGraphicsElement,
            ("getBBox", CallGetBBox, 0));
    }

    /// <summary>Installs the EventTarget interface from the
    /// registry (Agenda A, A2): the constructor is an evaluated JS
    /// function — typeof "function", the correct name — returning
    /// the host-built class instance, the shape the Event family
    /// already uses; its prototype property IS the authoritative
    /// class prototype built in InstallRealmInfrastructure. No
    /// Symbol.hasInstance predicate is installed for EventTarget:
    /// genuine inheritance covers instanceof for every EventTarget
    /// in this realm (node, document, detached-document and MQL
    /// wrappers chain through their classes' parentClass; the
    /// global chains through the adopted Window prototype;
    /// standalone instances are made with the class itself). The
    /// hasInstance compensation remains for the interfaces A3 has
    /// not migrated yet — the rule is per interface.</summary>
    private IntPtr InstallEventTargetInterface()
    {
        SetGlobal("__nctConstructEventTarget", MakeHostFunction("constructEventTarget"));
        var ctor = EvaluateFunction("(function EventTarget() { return __nctConstructEventTarget(new.target); })");
        interfaceNames[ctor] = "EventTarget";
        InstallInterfaceIdentity(ctor, eventTargetPrototype);
        SetGlobal("EventTarget", ctor);
        return eventTargetPrototype;
    }

    // ---- tranche 4: census interfaces ----------------------------------

    private void InstallElementInterfaces()
    {
        var mediaPrototype = MakeInterface("HTMLMediaElement", htmlElementPrototype, InterfaceKind.Illegal);
        // S2: the media prototype is captured with the rest --
        // the media accessors (src) register on it in
        // InstallMigratedMembers group 10.
        tagInterfacePrototypes["HTMLMediaElement"] = mediaPrototype;
        foreach (var name in TagInterfaces.Keys)
        {
            if (name is "HTMLMediaElement") continue;
            var parent = name is "HTMLAudioElement" or "HTMLVideoElement" ? mediaPrototype : htmlElementPrototype;
            var prototype = MakeInterface(name, parent, name switch
            {
                // Section 287: the media element constructors
                // build element wrappers through the media
                // construction host functions.
                "HTMLVideoElement" => InterfaceKind.MediaVideo,
                "HTMLAudioElement" => InterfaceKind.MediaAudio,
                _ => InterfaceKind.Illegal,
            });
            // DS1: the script interface prototype is captured --
            // InstallMigratedMembers registers the genuine
            // members on it and splices the dedicated class.
            if (name is "HTMLScriptElement") scriptElementPrototype = prototype;
            // S5: per-tag identity. Every tag interface with a
            // dedicated wrapper class ADOPTS that class's
            // prototype (the S3 helper): the class prototype
            // object becomes the interface prototype, so a div's
            // chain literally passes HTMLDivElement.prototype and
            // getPrototypeOf answers the interface object --
            // replacing S2's splice, which left a class-prototype
            // layer between the instance and the interface
            // prototype (the census's per-tag identity failure).
            // TagInterfaceByTag now covers the full mapping, so
            // every interface in the table has its class; the
            // adopted objects land in tagInterfacePrototypes
            // before any registration reads them.
            if (tagInterfaceClasses.TryGetValue(name, out var tagClass))
                prototype = AdoptClassPrototype(tagClass, name, parent);
            tagInterfacePrototypes[name] = prototype;
        }
        // HTMLTemplateElement predates the table (created in
        // InstallInterfaces); S5 adopts its dedicated class the
        // same way and keeps the captured field in step.
        if (tagInterfaceClasses.TryGetValue("HTMLTemplateElement", out var templateClass))
            templateElementPrototype = AdoptClassPrototype(templateClass, "HTMLTemplateElement", htmlElementPrototype);
        tagInterfacePrototypes["HTMLTemplateElement"] = templateElementPrototype;
        MakeInterface("HTMLUnknownElement", htmlElementPrototype, InterfaceKind.Illegal);
        // S5: the unknown-element class adopts the interface
        // prototype too, and WrapElement routes the
        // classification's unknown population to it (before S5
        // unknown elements shared the generic element class and
        // HTMLUnknownElement membership was answered only by the
        // hasInstance arm).
        if (unknownElementClass != IntPtr.Zero)
            AdoptClassPrototype(unknownElementClass, "HTMLUnknownElement", htmlElementPrototype);
        // Referenced by the kevlar build's decorator metadata only;
        // the engine has no fenced-frame element kind, so this is a
        // shell: <fencedframe> elements resolve to HTMLUnknownElement
        // and instanceof HTMLFencedFrameElement is never true.
        MakeInterface("HTMLFencedFrameElement", htmlElementPrototype, InterfaceKind.Illegal);
    }

    /// <summary>An element is HTMLUnknownElement when it is an HTML
    /// element whose tag is in no known interface's tag set and is
    /// not a valid (actual or potential) custom element name - the
    /// HTML standard's create-an-element rule.</summary>
    private bool IsHtmlUnknownElement(BrowserDocument.Node node)
    {
        // The kind / name / namespace / SVG inputs are the S0
        // classification's; what remains below is tag knowledge,
        // not classification.
        var classification = Classify(node);
        // S3: fragment records, template contents and shadow
        // roots are excluded -- they are DocumentFragments, not
        // unknown elements.
        if (!classification.IsElement || classification.Name is null || classification.InSvgSubtree
            || classification.IsFragment || classification.IsTemplateContent || classification.IsShadowRoot) return false;
        if (classification.Namespace is not (null or "http://www.w3.org/1999/xhtml")) return false;
        if (KnownHtmlTags.Contains(node.Name)) return false;
        if (IsValidCustomElementName(node.Name)) return false;
        if (ChildScopeOf(node) is null && customizedElements.ContainsKey(node.Id)) return false;
        return true;
    }

    private void InstallWindowInterface(IntPtr eventTargetPrototype)
    {
        // The Window interface object: its prototype IS the adopted
        // prototype — the global object class's own prototype
        // object, re-chained to EventTarget.prototype in
        // InstallRealmInfrastructure (Agenda A, A1). The global's
        // chain is therefore global -> Window.prototype ->
        // EventTarget.prototype -> Object.prototype, and natives
        // saved from EventTarget.prototype read back through
        // window, which is the read-back the ShadyDOM installer's
        // Gb() performs. The tranche-4 blocker (an immutable global
        // [[Prototype]] with no Window position in the chain) is
        // closed by adoption, not assignment: the prototype object
        // was never replaced, only populated and re-chained (A0,
        // candidate A). The hasInstance predicate stays (it also
        // answers for the global, consistently with the now-genuine
        // chain); only EventTarget's compensation was retired.
        var ctor = EvaluateFunction("(function Window() { throw new TypeError('Illegal constructor'); })");
        interfaceNames[ctor] = "Window";
        InstallInterfaceIdentity(ctor, windowPrototype);
        SetGlobal("Window", ctor);
        InstallHasInstance("Window");
    }

    private void InstallDOMException()
    {
        // A real constructible interface (the kevlar build does
        // `new DOMException(message, name)` in its abort machinery):
        // instances are plain objects built on DOMException.prototype,
        // whose own prototype is Error.prototype, carrying message /
        // name / legacy code. The 25 legacy code constants sit on
        // both the constructor and the prototype, per spec.
        var errorPrototype = EvaluateFunction("(Error.prototype)");
        var proto = MakeInterface("DOMException", errorPrototype, InterfaceKind.DOMException);
        var ctor = GetNamedProp(context, JSContextGetGlobalObject(context), "DOMException");
        (string, double)[] codes =
        [
            ("INDEX_SIZE_ERR", 1), ("DOMSTRING_SIZE_ERR", 2), ("HIERARCHY_REQUEST_ERROR", 3),
            ("WRONG_DOCUMENT_ERR", 4), ("INVALID_CHARACTER_ERR", 5), ("NO_DATA_ALLOWED_ERR", 6),
            ("NO_MODIFICATION_ALLOWED_ERR", 7), ("NOT_FOUND_ERR", 8), ("NOT_SUPPORTED_ERR", 9),
            ("INUSE_ATTRIBUTE_ERR", 10), ("INVALID_STATE_ERR", 11), ("SYNTAX_ERR", 12),
            ("INVALID_MODIFICATION_ERR", 13), ("NAMESPACE_ERR", 14), ("INVALID_ACCESS_ERR", 15),
            ("VALIDATION_ERR", 16), ("TYPE_MISMATCH_ERR", 17), ("SECURITY_ERR", 18),
            ("NETWORK_ERR", 19), ("ABORT_ERR", 20), ("URL_MISMATCH_ERR", 21),
            ("QUOTA_EXCEEDED_ERR", 22), ("TIMEOUT_ERR", 23), ("INVALID_NODE_TYPE_ERR", 24),
            ("DATA_CLONE_ERR", 25),
        ];
        foreach (var (codeName, codeValue) in codes)
        {
            var value = JSValueMakeNumber(context, codeValue);
            SetProp(ctor, codeName, value);
            SetProp(proto, codeName, value);
        }
    }

    private void InstallCssNamespace()
    {
        // The CSS namespace object. The served bundles guard on it at
        // load (typeof CSS / !CSS.supports feature detection), so
        // `supports` stays ABSENT - that is the answer the guards are
        // written to handle - plus one deferred unguarded call,
        // CSS.escape, a pure string function implemented to spec.
        var css = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(css, "escape", EvaluateFunction("(function escape(ident) { var s = String(ident); var out = ''; for (var i = 0; i < s.length; i++) { var c = s.charCodeAt(i); if (c === 0) { out += '\\uFFFD'; continue; } if ((c >= 1 && c <= 31) || c === 127 || (i === 0 && c >= 48 && c <= 57) || (i === 1 && c >= 48 && c <= 57 && s.charCodeAt(0) === 45)) { out += '\\\\' + c.toString(16) + ' '; continue; } if (i === 0 && c === 45 && s.length === 1) { out += '\\\\-'; continue; } if (c >= 128 || c === 45 || c === 95 || (c >= 48 && c <= 57) || (c >= 65 && c <= 90) || (c >= 97 && c <= 122)) { out += s.charAt(i); continue; } out += '\\\\' + s.charAt(i); } return out; })"));
        SetGlobal("CSS", css);
    }

    // ---- matchMedia (tranche 3, item 2) ---------------------------

    //
    // One media evaluator, two consumers: the query is parsed by
    // the engine's CssStylesheetParser.TryParseMediaCondition and
    // evaluated by CssMediaContext against the live viewport -
    // the same code the cascade's @media uses. `matches` is read
    // live on every access; change events are delivered from
    // NotifyLayoutChanged when an evaluation flips.

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MediaQueryListValues() =>
    [
        ("matches", getMqlMatches, null, 2),
        ("media", getMqlMedia, null, 2),
        ("onchange", getMqlOnchange, setMqlOnchange, 0)
    ];

    private (string, CallAsFunctionCallback, uint)[] MediaQueryListFunctions() =>
    [
        ("addEventListener", callMqlAddEventListener, 0),
        ("removeEventListener", callMqlRemoveEventListener, 0),
        ("addListener", callMqlAddListener, 0),
        ("removeListener", callMqlRemoveListener, 0),
        ("dispatchEvent", callMqlDispatchEvent, 0)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MediaQueryListEventValues() =>
    [
        .. EventValues(),
        ("media", getMqlEventMedia, null, 2),
        ("matches", getMqlEventMatches, null, 2)
    ];

    private static IntPtr GetMqlEventMedia(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.MediaText ?? ""); }

    private static IntPtr GetMqlEventMatches(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.MatchesValue ?? false); }

    private IntPtr MatchMedia(IntPtr ctx, IntPtr[] args)
    {
        var query = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "";
        var state = new MqlState { Bindings = this, Media = query, Condition = CssStylesheetParser.TryParseMediaCondition(query) };
        state.LastMatches = EvaluateMql(state);
        var obj = JSObjectMake(ctx, mediaQueryListClass, GCHandle.ToIntPtr(GCHandle.Alloc(new MqlHolder(state))));
        state.Self = obj;
        JSValueProtect(ctx, obj);
        mediaQueryLists.Add(state);
        return obj;
    }

    private bool EvaluateMql(MqlState state)
    {
        if (state.Condition is null) return false;
        var viewport = layout?.GetViewportRect() ?? (0, 0, 1024, 768);
        return new CssMediaContext(viewport.Item3, viewport.Item4, "screen").Matches(state.Condition);
    }

    private void DeliverMediaQueryChanges()
    {
        if (mediaQueryLists.Count == 0) return;
        foreach (var state in mediaQueryLists.ToArray())
        {
            var now = EvaluateMql(state);
            if (now == state.LastMatches) continue;
            state.LastMatches = now;
            var evState = new EventState { Bindings = this, Type = "change", Kind = "MediaQueryListEvent", MediaText = state.Media, MatchesValue = now };
            var evObj = JSObjectMake(context, mediaQueryListEventClass, GCHandle.ToIntPtr(GCHandle.Alloc(evState)));
            JSValueProtect(context, evObj);
            foreach (var (type, callback, _) in state.Listeners.ToArray())
                if (type == "change") InvokeMqlListener(callback, state.Self, evObj);
        }
    }

    private void InvokeMqlListener(IntPtr callback, IntPtr self, IntPtr evObj)
    {
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, evObj);
            JSObjectCallAsFunction(context, callback, self, 1, args, out var ex);
            if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private static IntPtr GetMqlMatches(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(obj);
        return JSValueMakeBoolean(ctx, state is not null && state.Bindings!.EvaluateMql(state));
    }

    private static IntPtr GetMqlMedia(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, MqlOf(obj)?.Media ?? "");
    }

    private static IntPtr GetMqlOnchange(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(obj);
        if (state is null) return JSValueMakeNull(ctx);
        foreach (var (type, callback, onChange) in state.Listeners)
            if (onChange) return callback;
        return JSValueMakeNull(ctx);
    }

    private static bool SetMqlOnchange(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(obj);
        if (state is null) return true;
        state.Listeners.RemoveAll(e => e.OnChange);
        if (IsFunctionValue(ctx, value)) { JSValueProtect(ctx, value); state.Listeners.Add(("change", value, true)); }
        return true;
    }

    private static IntPtr CallMqlAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        if (state is not null && count >= 2)
        {
            var type = ToManagedString(ctx, ReadArg(arguments, 0));
            var callback = ReadArg(arguments, 1);
            if (IsFunctionValue(ctx, callback) && !state.Listeners.Any(e => e.Type == type && e.Callback == callback && !e.OnChange))
            {
                JSValueProtect(ctx, callback);
                state.Listeners.Add((type, callback, false));
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    // Legacy addListener/removeListener take ONLY the callback;
    // the type is implicitly "change".
    private static IntPtr CallMqlAddListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        if (state is not null && count >= 1)
        {
            var callback = ReadArg(arguments, 0);
            if (IsFunctionValue(ctx, callback) && !state.Listeners.Any(e => e.Type == "change" && e.Callback == callback && !e.OnChange))
            {
                JSValueProtect(ctx, callback);
                state.Listeners.Add(("change", callback, false));
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMqlRemoveListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        if (state is not null && count >= 1)
        {
            var callback = ReadArg(arguments, 0);
            state.Listeners.RemoveAll(e => e.Type == "change" && e.Callback == callback && !e.OnChange);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMqlRemoveEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        if (state is not null && count >= 2)
        {
            var type = ToManagedString(ctx, ReadArg(arguments, 0));
            var callback = ReadArg(arguments, 1);
            state.Listeners.RemoveAll(e => e.Type == type && e.Callback == callback && !e.OnChange);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMqlDispatchEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        var evState = count >= 1 ? EventStateOf(ReadArg(arguments, 0)) : null;
        if (state is null || evState is null)
        {
            if (state is not null) exception = state.Bindings!.MakeNamedError("TypeError", "dispatchEvent requires an Event object.");
            return JSValueMakeBoolean(ctx, false);
        }
        // Delivered to this list's own listeners only; the event's
        // target/currentTarget are node-shaped in this bindings
        // design and are not set for a MediaQueryList dispatch
        // (recorded deviation).
        foreach (var (type, callback, _) in state.Listeners.ToArray())
            if (type == evState.Type) state.Bindings!.InvokeMqlListener(callback, state.Self, ReadArg(arguments, 0));
        return JSValueMakeBoolean(ctx, !evState.Prevented);
    }

    // ---- window.postMessage (API programme, slice 6) ------------------

    //
    // Same-realm staging of the §7 messaging work: a window can
    // post to itself, delivered as a task with a message event
    // (data through the same JSON serialization as history state,
    // origin set to this page's serialized origin, source the
    // window). Cross-frame delivery waits on the frame-realm
    // design recorded in the iframe pilot: child realms live in
    // separate JavaScriptCore context groups today, so there is
    // no shared heap to deliver into.
    //
    // Surface 3: the payload serialises through the messaging codec
    // (structured-clone semantics + MessagePort transfer), replacing the
    // JSON subset's role on this path. Cycles, Map/Set/Date and friends
    // now clone instead of failing; history state stays on the JSON
    // subset by deliberate split (it is stored, not messaged).

    private string SerializedOrigin()
    {
        if (navigation?.CurrentUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            return $"{uri.Scheme}://{uri.Authority}";
        return "null";
    }

    private IntPtr PostMessage(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        string? targetOrigin = null;
        IntPtr transferOptions = JSValueMakeUndefined(ctx);
        if (args.Length >= 2 && !JSValueIsUndefined(ctx, args[1]) && !JSValueIsNull(ctx, args[1]))
        {
            if (JSValueIsObject(ctx, args[1]))
            {
                var prop = GetNamedProp(ctx, args[1], "targetOrigin");
                if (prop != IntPtr.Zero && !JSValueIsUndefined(ctx, prop)) targetOrigin = ToManagedString(ctx, prop);
                transferOptions = args[1];
            }
            else targetOrigin = ToManagedString(ctx, args[1]);
        }
        if (args.Length >= 3 && !JSValueIsUndefined(ctx, args[2]) && !JSValueIsNull(ctx, args[2])) transferOptions = args[2];
        var origin = SerializedOrigin();
        if (targetOrigin is not (null or "*" or "/"))
        {
            if (!Uri.TryCreate(targetOrigin, UriKind.Absolute, out var targetUri) || targetUri.Scheme is not ("http" or "https"))
            {
                exception = MakeNamedError("SyntaxError", $"'{targetOrigin}' is not a valid target origin.");
                return JSValueMakeUndefined(ctx);
            }
            if ($"{targetUri.Scheme}://{targetUri.Authority}" != origin) return JSValueMakeUndefined(ctx); // addressed elsewhere: not delivered
        }
        var envelope = TransportEncode(args.Length >= 1 ? args[0] : JSValueMakeUndefined(ctx), transferOptions, out var serError);
        if (serError != IntPtr.Zero) { exception = serError; return JSValueMakeUndefined(ctx); }
        scheduler.Post(() => DispatchMessageEvent(envelope, origin));
        return JSValueMakeUndefined(ctx);
    }

    private void DispatchMessageEvent(string? envelope, string origin)
    {
        if (disposed) return;
        List<ListenerEntry>? listenerList = null;
        if (listeners.TryGetValue(WindowListenerKey, out var byType) && byType.TryGetValue("message", out var found) && found.Count > 0)
            listenerList = found;
        if (listenerList is null && !eventHandlers.ContainsKey(HandlerKey(WindowListenerKey, "message"))) return;
        var list = listenerList ?? [];
        var state = new EventState { Type = "message", Kind = "MessageEvent", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this, Phase = 2 };
        if (envelope is not null && TransportDecode(envelope, out var value, out var ports, out _))
        {
            state.MessageDataValue = value;
            state.MessageHasData = true;
            state.MessagePortsValue = ports;
        }
        else
        {
            if (envelope is not null) DispatchWindowMessageError(origin);
            state.MessagePortsValue = MakeArray([]);
        }
        state.MessageOrigin = origin;
        state.MessageSourceValue = JSContextGetGlobalObject(context);
        var eventObject = JSObjectMake(context, messageEventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        DeliverToWindowListeners(state, eventObject, list);
    }

    /// <summary>Fires messageerror at the window when a same-realm envelope
    /// cannot be rebuilt (spec §9.4.4: deserialization failures surface as
    /// messageerror, never as message).</summary>
    private void DispatchWindowMessageError(string origin)
    {
        if (disposed) return;
        List<ListenerEntry>? errorListenerList = null;
        if (listeners.TryGetValue(WindowListenerKey, out var byType) && byType.TryGetValue("messageerror", out var found) && found.Count > 0)
            errorListenerList = found;
        if (errorListenerList is null && !eventHandlers.ContainsKey(HandlerKey(WindowListenerKey, "messageerror"))) return;
        var list = errorListenerList ?? [];
        var state = new EventState { Type = "messageerror", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        SetProp(eventObject, "data", JSValueMakeUndefined(context));
        SetProp(eventObject, "origin", MakeString(context, origin));
        SetProp(eventObject, "source", JSContextGetGlobalObject(context));
        SetProp(eventObject, "ports", MakeArray([]));
        DeliverToWindowListeners(state, eventObject, list);
    }

    // ---- Phase 8 (YouTube parity, DOM-bindings cluster) -------------------

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] TimingValues() =>
    [
        ("navigationStart", getTimingField, null, 2),
        ("unloadEventStart", getTimingField, null, 2),
        ("unloadEventEnd", getTimingField, null, 2),
        ("redirectStart", getTimingField, null, 2),
        ("redirectEnd", getTimingField, null, 2),
        ("fetchStart", getTimingField, null, 2),
        ("domainLookupStart", getTimingField, null, 2),
        ("domainLookupEnd", getTimingField, null, 2),
        ("connectStart", getTimingField, null, 2),
        ("connectEnd", getTimingField, null, 2),
        ("secureConnectionStart", getTimingField, null, 2),
        ("requestStart", getTimingField, null, 2),
        ("responseStart", getTimingField, null, 2),
        ("responseEnd", getTimingField, null, 2),
        ("domLoading", getTimingField, null, 2),
        ("domInteractive", getTimingField, null, 2),
        ("domContentLoadedEventStart", getTimingField, null, 2),
        ("domContentLoadedEventEnd", getTimingField, null, 2),
        ("domComplete", getTimingField, null, 2),
        ("loadEventStart", getTimingField, null, 2),
        ("loadEventEnd", getTimingField, null, 2)
    ];

    /// <summary>One PerformanceTiming field, read live from the
    /// navigation bridge's snapshot (the view's real stage
    /// milestones). Fields the pipeline does not produce read 0
    /// from the snapshot itself - nothing is fabricated here.</summary>
    private static IntPtr GetTimingField(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(obj);
        if (bindings is null) return JSValueMakeNumber(ctx, 0);
        var t = bindings.navigation?.Timing;
        double value = FromName(propertyName) switch
        {
            "navigationStart" => t?.NavigationStart ?? bindings.timeOriginMs,
            "unloadEventStart" => t?.UnloadEventStart ?? 0,
            "unloadEventEnd" => t?.UnloadEventEnd ?? 0,
            "redirectStart" => t?.RedirectStart ?? 0,
            "redirectEnd" => t?.RedirectEnd ?? 0,
            "fetchStart" => t?.FetchStart ?? 0,
            "domainLookupStart" => t?.DomainLookupStart ?? 0,
            "domainLookupEnd" => t?.DomainLookupEnd ?? 0,
            "connectStart" => t?.ConnectStart ?? 0,
            "connectEnd" => t?.ConnectEnd ?? 0,
            "secureConnectionStart" => t?.SecureConnectionStart ?? 0,
            "requestStart" => t?.RequestStart ?? 0,
            "responseStart" => t?.ResponseStart ?? 0,
            "responseEnd" => t?.ResponseEnd ?? 0,
            "domLoading" => t?.DomLoading ?? 0,
            "domInteractive" => t?.DomInteractive ?? 0,
            "domContentLoadedEventStart" => t?.DomContentLoadedEventStart ?? 0,
            "domContentLoadedEventEnd" => t?.DomContentLoadedEventEnd ?? 0,
            "domComplete" => t?.DomComplete ?? 0,
            "loadEventStart" => t?.LoadEventStart ?? 0,
            "loadEventEnd" => t?.LoadEventEnd ?? 0,
            _ => 0
        };
        return JSValueMakeNumber(ctx, value);
    }

    // ---- requestAnimationFrame -------------------------------------------

    private IntPtr RequestAnimationFrame(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length == 0 || !IsFunctionValue(ctx, args[0])) return JSValueMakeNumber(ctx, 0);
        var function = args[0];
        JSValueProtect(context, function);
        var id = ++nextRafId;
        rafCallbacks[id] = function;
        if (!rafFrameRequested)
        {
            rafFrameRequested = true;
            if (animations is not null) animations.RequestFrame(() => scheduler.Post(DeliverRafCallbacks));
            else scheduler.Schedule(DeliverRafCallbacks, TimeSpan.FromMilliseconds(16));
        }
        return JSValueMakeNumber(ctx, id);
    }

    private IntPtr CancelAnimationFrame(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length > 0)
        {
            var id = (int)JSValueToNumber(ctx, args[0], out _);
            if (rafCallbacks.Remove(id, out var function)) JSValueUnprotect(context, function);
        }
        return JSValueMakeUndefined(ctx);
    }

    private void DeliverRafCallbacks()
    {
        rafFrameRequested = false;
        if (disposed) { rafCallbacks.Clear(); return; }
        if (rafCallbacks.Count == 0) return;
        var due = rafCallbacks.OrderBy(kv => kv.Key).ToList();
        rafCallbacks.Clear();
        var timestamp = animations?.NowMilliseconds ?? clock.Elapsed.TotalMilliseconds;
        foreach (var (id, function) in due)
        {
            var argv = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(argv, JSValueMakeNumber(context, timestamp));
                JSObjectCallAsFunction(context, function, JSContextGetGlobalObject(context), 1, argv, out var ex);
                if (ex != IntPtr.Zero) scheduler.Errors.Add($"requestAnimationFrame {id}: {ToManagedString(context, ex)}");
            }
            finally
            {
                Marshal.FreeHGlobal(argv);
                JSValueUnprotect(context, function);
            }
        }
    }

    /// <summary>The one host primitive the script-side messaging
    /// surface needs: queue a page task (an owner task, so delivery
    /// is never synchronous) that invokes the given function with
    /// no arguments. A retired document's queued functions are
    /// dropped, never called.</summary>
    private IntPtr PostHostTask(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length == 0 || !IsFunctionValue(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var function = args[0];
        JSValueProtect(context, function);
        scheduler.Post(() =>
        {
            try
            {
                if (disposed) return;
                JSObjectCallAsFunction(context, function, JSContextGetGlobalObject(context), 0, IntPtr.Zero, out var ex);
                if (ex != IntPtr.Zero) scheduler.Errors.Add($"host task: {ToManagedString(context, ex)}");
            }
            finally { JSValueUnprotect(context, function); }
        });
        return JSValueMakeUndefined(ctx);
    }
}
