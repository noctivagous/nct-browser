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

    

    /// <summary>P2 fetch-queue trace (pipeline visibility goal):
    /// flag-gated per-entry timestamps for the ordered dynamic-script
    /// queue: fetch requested / fetch complete (outcome) / head-blocked
    /// identity / delivery posted. Off = no recording: zero new log
    /// lines, no behaviour or timing change. Timestamps come from the
    /// debug log's own line clock. Measurement only.</summary>
    private static readonly bool FetchQueueTraceEnabled =
        Environment.GetEnvironmentVariable("NCT_FETCH_QUEUE_TRACE") == "1";

    private void HoldLoadDelay(ScriptState state)
    {
        if (state.LoadDelayHeld) return;
        state.LoadDelayHeld = true;
        pendingDynamicScriptObligations++;
    }

    private void ReleaseLoadDelay(ScriptState state)
    {
        if (!state.LoadDelayHeld) return;
        state.LoadDelayHeld = false;
        pendingDynamicScriptObligations--;
    }

    // ---- DS1: the script execution coordinator -------------------

    //
    // Preparation is driven by the mutation journal's synchronous
    // event (step 0, Q1: the journal exposes individual entries
    // only -- there is no compound-operation boundary at engine
    // level), with candidates collected at fire time and drained
    // at the post-operation boundary the bindings themselves
    // define: the operation-depth counter wrapped around every
    // registered-member dispatch (InvokeRegisteredMethod /
    // Getter / Setter), plus the one table-served mutator that
    // can carry a script trigger (insertAdjacentHTML). A drain
    // may evaluate a script whose own DOM operations drain again,
    // nested -- the standard's ordering (an inline script
    // inserted by a running script executes inside the insertion
    // call), and safe here because the engine gate is a
    // reentrant Monitor (step 0, Q2).

    private static bool IsScriptElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element
        && string.Equals(node.Name, "script", StringComparison.OrdinalIgnoreCase);

    private ScriptState ScriptStateOf(BrowserDocument.Node node) =>
        scriptStates.TryGetValue(node.Id, out var state) ? state : new ScriptState();

    private ScriptState GetOrCreateScriptState(BrowserDocument.Node node)
    {
        if (!scriptStates.TryGetValue(node.Id, out var state))
            scriptStates[node.Id] = state = new ScriptState();
        return state;
    }

    private void BeginScriptOperation() => scriptOperationDepth++;

    private void EndScriptOperation()
    {
        if (scriptOperationDepth > 0) scriptOperationDepth--;
        if (scriptOperationDepth == 0) DrainScriptCandidates();
        if (scriptOperationDepth == 0) DrainStylesheetCandidates();
    }

    /// <summary>The candidate collector: a synchronous Mutated
    /// subscription resolving scope at fire time (the B0 probe's
    /// rule -- lazy journal resolution loses exactly the
    /// ReleaseDetached case). It never prepares anything itself;
    /// preparation waits for the post-operation boundary.</summary>
    private void OnDocumentMutatedForScripts(BrowserMutation mutation)
    {
        if (disposed) return;
        switch (mutation.Kind)
        {
            case "create":
                // Provenance stamping: a script the bindings see
                // created was NOT parser-inserted (the initial
                // import records no mutations), so it is a
                // script-created script: force-async until its
                // async state says otherwise. Fragment parsing
                // re-stamps its scripts in NoteFragmentScripts
                // and cloning carries state in
                // CarryScriptStateToClone; both run later in the
                // same operation, ahead of the drain.
                if (document.GetById(mutation.NodeId) is { } created && IsScriptElement(created))
                {
                    var state = GetOrCreateScriptState(created);
                    state.Provenance = ScriptProvenance.Created;
                    state.ForceAsync = true;
                }
                break;
            case "move":
                if (document.GetById(mutation.NodeId) is not { } moved) break;
                if (IsScriptElement(moved)) EnqueueScriptCandidate(moved);
                else if (moved.Kind == BrowserNodeKind.Element)
                    foreach (var descendant in document.Descendants(moved))
                        if (IsScriptElement(descendant)) EnqueueScriptCandidate(descendant);
                // A node landing inside a script element is the
                // script's child-text trigger.
                if (mutation.NewParentId is { } parentId && document.GetById(parentId) is { } newParent && IsScriptElement(newParent))
                    EnqueueScriptCandidate(newParent);
                break;
            case "text":
                if (document.GetById(mutation.NodeId)?.Parent is { } textParent && IsScriptElement(textParent))
                    EnqueueScriptCandidate(textParent);
                break;
            case "attribute":
                if (string.Equals(mutation.Attribute, "src", StringComparison.OrdinalIgnoreCase)
                    && document.GetById(mutation.NodeId) is { } attributed && IsScriptElement(attributed))
                    EnqueueScriptCandidate(attributed);
                // An async content-attribute change through any
                // path clears the force-async flag (Chrome's
                // measured semantics, base-boot verification):
                // after an explicit attribute write the IDL
                // getter is purely attribute-driven.
                if (string.Equals(mutation.Attribute, "async", StringComparison.OrdinalIgnoreCase)
                    && document.GetById(mutation.NodeId) is { } asyncAttributed && IsScriptElement(asyncAttributed))
                    GetOrCreateScriptState(asyncAttributed).ForceAsync = false;
                break;
            case "release":
                scriptStates.Remove(mutation.NodeId);
                break;
        }
    }

    private void EnqueueScriptCandidate(BrowserDocument.Node node)
    {
        if (scriptCandidateSet.Add(node.Id)) scriptCandidates.Enqueue(node.Id);
    }

    private void DrainScriptCandidates()
    {
        if (disposed) return;
        while (scriptCandidates.Count > 0)
        {
            var nodeId = scriptCandidates.Dequeue();
            scriptCandidateSet.Remove(nodeId);
            // Full revalidation per candidate: the tree may have
            // moved on since the mutation that queued it.
            if (document.GetById(nodeId) is { } node && IsScriptElement(node))
                PrepareScript(node);
        }
    }

    // ---- Post-pass dynamic stylesheets: the candidate collector --

    //
    // The bindings' half of the dynamic-stylesheet path. The
    // navigation pass collects stylesheets only while it runs, so
    // a <link> or <style> inserted at page time was never fetched
    // or applied at all (the player trace: kevlar's player-css
    // link, inserted seconds after the pass, gated the player on
    // a load event no collection would ever settle). Candidates
    // ride the script coordinator's machinery -- the journal's
    // synchronous event collects at fire time, the drain at the
    // post-operation boundary forwards -- but the bindings
    // validate nothing and own nothing here: the host reconciles
    // each candidate against the document's current state and
    // owns the fetch, the cascade position and the settle (see
    // IPageNetworkBridge.ReconcileStylesheetElement). Forwarding
    // an id whose node has since been released is deliberate:
    // the host retracts by id.
    private static bool IsStylesheetLinkElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element
        && string.Equals(node.Name, "link", StringComparison.OrdinalIgnoreCase);

    private static bool IsStyleElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element
        && string.Equals(node.Name, "style", StringComparison.OrdinalIgnoreCase);

    private void OnDocumentMutatedForStylesheets(BrowserMutation mutation)
    {
        if (disposed) return;
        switch (mutation.Kind)
        {
            case "create":
                if (document.GetById(mutation.NodeId) is { } created) EnqueueStylesheetCandidate(created);
                break;
            case "move":
                if (document.GetById(mutation.NodeId) is not { } moved) break;
                EnqueueStylesheetCandidate(moved);
                if (moved.Kind == BrowserNodeKind.Element)
                    foreach (var descendant in document.Descendants(moved))
                        EnqueueStylesheetCandidate(descendant);
                // A node landing inside a <style> element is that
                // element's content trigger (its text is the sheet).
                if (mutation.NewParentId is { } moveParentId && document.GetById(moveParentId) is { } moveParent && IsStyleElement(moveParent))
                    EnqueueStylesheetCandidate(moveParent);
                break;
            case "detach":
                if (document.GetById(mutation.NodeId) is { } detached)
                {
                    EnqueueStylesheetCandidate(detached);
                    if (detached.Kind == BrowserNodeKind.Element)
                        foreach (var descendant in document.Descendants(detached))
                            EnqueueStylesheetCandidate(descendant);
                }
                // A node leaving a <style> element changes its text.
                if (mutation.OldParentId is { } detachParentId && document.GetById(detachParentId) is { } detachParent && IsStyleElement(detachParent))
                    EnqueueStylesheetCandidate(detachParent);
                break;
            case "text":
                if (document.GetById(mutation.NodeId)?.Parent is { } textParent && IsStyleElement(textParent))
                    EnqueueStylesheetCandidate(textParent);
                break;
            case "attribute":
                // href/rel are the link's load-bearing attributes:
                // an href change opens a new load cycle, a rel
                // change can open one or retract an applied sheet.
                if (document.GetById(mutation.NodeId) is { } attributed && IsStylesheetLinkElement(attributed)
                    && (string.Equals(mutation.Attribute, "href", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mutation.Attribute, "rel", StringComparison.OrdinalIgnoreCase)))
                    EnqueueStylesheetCandidate(attributed);
                break;
            case "release":
                EnqueueStylesheetCandidateId(mutation.NodeId);
                break;
        }
    }

    private void EnqueueStylesheetCandidate(BrowserDocument.Node node)
    {
        if (IsStylesheetLinkElement(node) || IsStyleElement(node)) EnqueueStylesheetCandidateId(node.Id);
    }

    private void EnqueueStylesheetCandidateId(string nodeId)
    {
        if (stylesheetCandidateSet.Add(nodeId)) stylesheetCandidates.Enqueue(nodeId);
    }

    private void DrainStylesheetCandidates()
    {
        if (disposed) return;
        while (stylesheetCandidates.Count > 0)
        {
            var nodeId = stylesheetCandidates.Dequeue();
            stylesheetCandidateSet.Remove(nodeId);
            network?.ReconcileStylesheetElement(nodeId);
        }
    }

    /// <summary>Prepares one candidate script element, in the
    /// HTML standard's prepare-a-script shape as far as DS1
    /// reaches: eligibility and state here, synchronous execution
    /// for inline classic scripts, and for external classic
    /// scripts the start of the checked fetch, whose completion
    /// DS2 delivers asynchronously. Module scripts are
    /// classified and deferred to DS3's registry work.</summary>
    private void PrepareScript(BrowserDocument.Node node)
    {
        var state = GetOrCreateScriptState(node);
        if (state.AlreadyStarted) return;
        // Parser-inserted scripts belong to the navigation pass,
        // unconditionally: page code moving one does not make it
        // dynamic (the pass owns its one execution).
        if (state.Provenance == ScriptProvenance.Parser) return;
        if (!IsEffectivelyConnected(node)) return;
        if (DocumentKeyOf(node).Length != 0) return;
        var typeAttribute = node.GetAttribute("type")?.Trim();
        var isModule = string.Equals(typeAttribute, "module", StringComparison.OrdinalIgnoreCase);
        if (!isModule && !IsClassicScriptType(typeAttribute))
        {
            // Not a script at all in the executable sense (data
            // block, importmap, unknown type): the classification
            // is recorded but the element is NOT marked started,
            // so a later type change reconsiders it.
            state.Preparation = ScriptPreparation.NotExecutable;
            return;
        }
        if (isModule)
        {
            PrepareModuleScript(node, state);
            return;
        }
        state.Preparation = ScriptPreparation.Prepared;
        state.PreparationDocumentKey = DocumentKeyOf(node);
        var src = node.GetAttribute("src");
        if (!string.IsNullOrEmpty(src))
        {
            // External classic (DS2): preparation marks the
            // element started (a later src change does not
            // re-prepare), captures the fetch identity and the
            // scheduling category, and starts the checked fetch.
            // Execution and the load/error delivery happen when
            // the fetch completes, posted onto the page's task
            // queue -- never inline in the inserting operation,
            // and never on the transport's continuation thread.
            state.AlreadyStarted = true;
            state.Scheduling = state.ForceAsync || node.GetAttribute("async") is not null
                ? ScriptScheduling.Async : ScriptScheduling.Ordered;
            state.Sequence = ++scriptSequence;
            state.RequestUrl = ResolveScriptUrl(src);
            // DS4: the request configuration is snapshotted at
            // preparation, like the scheduling category -- the
            // crossorigin mode and the integrity metadata are
            // the element's at preparation; a later attribute
            // change does not move the fetch.
            state.CorsMode = CrossOriginModeOf(node);
            state.Integrity = node.GetAttribute("integrity");
            state.FetchState = ScriptFetchState.Fetching;
            if (FetchQueueTraceEnabled) BrowserDebugLog.Log("script", $"fetch-queue fetch-requested seq={state.Sequence} url={state.RequestUrl} scheduling={state.Scheduling}");
            if (state.Scheduling == ScriptScheduling.Ordered)
                orderedScriptQueue.Add((node, state));
            HoldLoadDelay(state);
            StartDynamicScriptFetch(node, state);
            return;
        }
        var source = ScriptTextOf(node);
        // An empty inline script is NOT marked started: it has
        // nothing to run yet, and a later src assignment or text
        // change must reconsider it (the create -> append ->
        // set src sequence depends on this).
        if (string.IsNullOrWhiteSpace(source)) return;
        state.AlreadyStarted = true;
        ExecuteDynamicInlineScript(node, source);
        // No completion event follows: Chrome measurement (DS3,
        // the ds3-chrome probe) shows a dynamically inserted
        // INLINE classic script fires NEITHER load nor error, in
        // every form measured (text set before insertion, text
        // set after insertion, handler assigned after insertion,
        // a throwing body) -- DS2's synchronous load dispatch
        // here was removed on that evidence, and section 147's
        // fixture now asserts the absence. A throw stays the
        // page's uncaught error, recorded by the evaluation;
        // error events are resource failures, and an inline
        // script has no resource.
    }

    /// <summary>The classic-script type test, mirroring the
    /// navigation pass's IsExecutableScriptType (BrowserPageView):
    /// an empty or missing type and the JavaScript MIME spellings
    /// are executable classic types. Kept in step with the pass
    /// by the section-146 fixtures, which exercise the
    /// classification on the dynamic path.</summary>
    private static bool IsClassicScriptType(string? typeAttribute)
    {
        if (string.IsNullOrEmpty(typeAttribute)) return true;
        return typeAttribute.ToLowerInvariant() is
            "text/javascript" or "application/javascript" or "text/ecmascript" or "application/ecmascript"
            or "text/jscript" or "text/livescript" or "text/x-javascript" or "application/x-javascript";
    }

    private string ScriptTextOf(BrowserDocument.Node node)
    {
        var builder = new StringBuilder();
        foreach (var descendant in document.Descendants(node))
            if (descendant.Kind == BrowserNodeKind.Text) builder.Append(descendant.Text);
        return builder.ToString();
    }

    /// <summary>Executes a dynamic inline classic script
    /// synchronously, on the inserting operation's stack: a
    /// nested JSEvaluateScript inside the host callback that
    /// triggered preparation -- supported by the engine gate's
    /// reentrancy (step 0, Q2) and proven by the section-146
    /// ordering fixture. A throw is the page's uncaught error:
    /// recorded on the state record and logged; it does not
    /// propagate into the DOM operation, and no element error
    /// event fires for it (error events are resource failures;
    /// DS2's result type keeps the two apart).</summary>
    private void ExecuteDynamicInlineScript(BrowserDocument.Node node, string source) =>
        EvaluateDynamicScript(node, source, navigation?.CurrentUrl, "inline");

    /// <summary>Evaluates one dynamic classic script's source
    /// under the coordinator's currentScript association (the
    /// shared evaluation both dynamic paths use; the navigation
    /// pass has its own, in BrowserPageView). A throw is the
    /// page's uncaught error: recorded on the state record
    /// (LastError) and logged; it never propagates to the caller
    /// and never becomes an element error event.</summary>
    private void EvaluateDynamicScript(BrowserDocument.Node node, string source, string? sourceUrl, string kindLabel)
    {
        var state = GetOrCreateScriptState(node);
        PushCurrentScript(node);
        try
        {
            var jsSource = JSStringCreateWithUTF8CString(source);
            var jsUrl = sourceUrl is { } url ? JSStringCreateWithUTF8CString(url) : IntPtr.Zero;
            try
            {
                JSEvaluateScript(context, jsSource, IntPtr.Zero, jsUrl, 1, out var exception);
                if (exception != IntPtr.Zero)
                {
                    state.LastError = ToManagedString(context, exception);
                    BrowserDebugLog.Log("script", $"dynamic {kindLabel} script threw: {state.LastError}");
                }
            }
            finally
            {
                JSStringRelease(jsSource);
                if (jsUrl != IntPtr.Zero) JSStringRelease(jsUrl);
            }
        }
        finally { PopCurrentScript(); }
    }

    // ---- DS2: dynamic external classic scripts ------------------

    // Preparation (above) starts the fetch; everything from here
    // is delivered on the page's task queue. The fetch rides the
    // network bridge (the host's checked transport: per-hop
    // policy, the private-network address gate, subresource
    // cookies -- step 0, Q6), whose completion contract delivers
    // on the engine's task queue, never inline and never on a
    // transport continuation thread. There is no second
    // task-pumping authority: a fetch completion never evaluates
    // anything itself -- it records the outcome and posts the
    // delivery (an execution, or an error event) as a task of
    // its own, and the page's existing owner/pump runs it.

    /// <summary>The crossorigin mode a script element's fetch
    /// resolves through (DS4): the CORS settings attribute's
    /// rule, the same sanitization the crossOrigin reflection
    /// applies -- an absent attribute is no CORS mode at all
    /// (the ordinary checked fetch); "use-credentials" (any
    /// case) is the credentialed CORS mode; anything else
    /// present is the anonymous CORS mode.</summary>
    private static PageScriptCorsMode CrossOriginModeOf(BrowserDocument.Node node) =>
        SubresourceCorsMode.FromCrossoriginAttribute(node.GetAttribute("crossorigin"));

    /// <summary>Subresource Integrity for a fetched dynamic
    /// classic script (DS4; the eligibility rule and the
    /// metadata grammar completed by the DS follow-up (B)):
    /// the integrity metadata's tokens (algorithm-base64, an
    /// optional ?options suffix ignored) are parsed -- the
    /// metadata is an ASCII-whitespace-separated list, not a
    /// space-separated one -- the STRONGEST recognized
    /// algorithm present decides (sha512 over sha384 over
    /// sha256), and the response bytes' digest must match at
    /// least one token of that algorithm. No metadata -- or
    /// no recognized token -- is no constraint, the platform
    /// rule. Before any digest is consulted the response must
    /// be ELIGIBLE for integrity verification (SriEligible):
    /// a matching hash does not authorize executing a
    /// response the page could not read. A mismatch -- or an
    /// ineligible response -- is a resource failure: the
    /// caller makes the error event the terminal delivery and
    /// the bytes never execute.</summary>
    /// <summary>The classic-script MIME block (G4, v7
    /// block-mime lane): an audio, video or image essence, or
    /// text/csv, in the response Content-Type. A missing or
    /// unlisted type keeps the existing load behavior
    /// (JavaScript types, text/html, text/plain all load).</summary>
    private static bool IsBlockedScriptMime(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return false;
        var essence = contentType.Split(';')[0].Trim().ToLowerInvariant();
        var slash = essence.IndexOf('/');
        if (slash <= 0) return false;
        return essence[..slash] is "audio" or "video" or "image"
            || essence == "text/csv";
    }

    private bool VerifyScriptIntegrity(ScriptState state, PageScriptFetchResult result, out bool ineligible)
    {
        ineligible = false;
        var metadata = state.Integrity;
        if (string.IsNullOrWhiteSpace(metadata)) return true;
        string? strongest = null;
        var digests = new List<(string Algorithm, byte[] Digest)>();
        foreach (var token in metadata.Split(SriMetadataWhitespace, StringSplitOptions.RemoveEmptyEntries))
        {
            var core = token.Split('?')[0];
            var dash = core.IndexOf('-');
            if (dash <= 0) continue;
            var algorithm = core[..dash].ToLowerInvariant();
            if (algorithm is not ("sha256" or "sha384" or "sha512")) continue;
            byte[] digest;
            try { digest = Convert.FromBase64String(core[(dash + 1)..]); }
            catch (FormatException) { continue; }
            digests.Add((algorithm, digest));
            if (strongest is null || SriStrength(algorithm) > SriStrength(strongest)) strongest = algorithm;
        }
        if (strongest is null) return true;
        if (!SriEligible(state, result))
        {
            ineligible = true;
            BrowserDebugLog.Log("script", $"dynamic script integrity check refused: {state.RequestUrl} (the response is not eligible for integrity verification)");
            return false;
        }
        var computed = strongest switch
        {
            "sha512" => System.Security.Cryptography.SHA512.HashData(result.Bytes),
            "sha384" => System.Security.Cryptography.SHA384.HashData(result.Bytes),
            _ => System.Security.Cryptography.SHA256.HashData(result.Bytes),
        };
        foreach (var (algorithm, digest) in digests)
            if (algorithm == strongest && digest.AsSpan().SequenceEqual(computed)) return true;
        BrowserDebugLog.Log("script", $"dynamic script integrity mismatch: {state.RequestUrl} ({strongest})");
        return false;

        static int SriStrength(string algorithm) => algorithm switch { "sha512" => 3, "sha384" => 2, _ => 1 };
    }

    /// <summary>Whether a fetched response is ELIGIBLE for
    /// integrity verification (DS follow-up (B)): a response
    /// to a CORS-mode fetch is eligible -- the host enforced
    /// the CORS grant for a cross-origin final URL before
    /// delivering it, and a same-origin final is an ordinary
    /// readable response. A no-CORS fetch's response is
    /// eligible only when its FINAL URL is same-origin with
    /// the page: a cross-origin one is opaque to the page,
    /// and Chrome refuses the script even when the hash
    /// matches (measured, section 164B). A page with no
    /// establishable URL fails closed.</summary>
    private bool SriEligible(ScriptState state, PageScriptFetchResult result)
    {
        if (state.CorsMode != PageScriptCorsMode.None) return true;
        if (navigation?.CurrentUrl is not { } pageUrl || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri)) return false;
        if (!Uri.TryCreate(result.FinalUrl, UriKind.Absolute, out var finalUri)) return false;
        return string.Equals(pageUri.Scheme, finalUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(pageUri.DnsSafeHost, finalUri.DnsSafeHost, StringComparison.OrdinalIgnoreCase)
            && pageUri.Port == finalUri.Port;
    }

    /// <summary>Resolves a script's src attribute against the
    /// page URL -- the src getter's own rule: the fetch's
    /// identity is the resolved URL, captured at preparation (a
    /// later src change does not re-prepare, so it cannot move
    /// the fetch).</summary>
    private string ResolveScriptUrl(string src)
    {
        if (navigation?.CurrentUrl is { } baseUrl
            && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(baseUri, src, out var resolved))
            return resolved.AbsoluteUri;
        return src;
    }

    private void StartDynamicScriptFetch(BrowserDocument.Node node, ScriptState state)
    {
        BrowserDebugLog.Log("script", $"dynamic script fetch started: {state.RequestUrl} (seq={state.Sequence}, {(state.Scheduling == ScriptScheduling.Ordered ? "ordered" : "async")})");
        if (network is null)
        {
            // No network bridge in this context (a bare engine):
            // the fetch fails as a resource failure, delivered
            // through the queue like any other completion --
            // never inline in the inserting operation.
            scheduler.Post(() => CompleteDynamicScriptFetch(node, state, null,
                new PageFetchFailure("dynamic script fetch has no network bridge in this context")));
            return;
        }
        network.FetchClassicScript(new PageClassicScriptRequest(state.RequestUrl!, state.CorsMode), (result, failure) => CompleteDynamicScriptFetch(node, state, result, failure));
    }

    /// <summary>The fetch completion: runs as a task on the
    /// page's queue (the bridge's delivery contract). It records
    /// the outcome on the state record and posts the terminal
    /// delivery; it never evaluates. Staleness is rejected on
    /// identity, not on ids: the state record instance and the
    /// node wrapper must both be the ones preparation captured
    /// (a released node's record is gone from scriptStates and
    /// its wrapper no longer resolves, so a completion for a
    /// retired element is discarded here -- no evaluation in a
    /// replacement realm, no event on a dead element). Removal
    /// from the tree is NOT retirement: a detached-but-live
    /// element's fetch still completes and its script still
    /// executes, as in browsers.</summary>
    private void CompleteDynamicScriptFetch(BrowserDocument.Node node, ScriptState state, PageScriptFetchResult? result, PageFetchFailure? failure)
    {
        if (state.FetchState != ScriptFetchState.Fetching) return; // a duplicate or late completion has nothing to release twice
        // The fetch is over, whatever its outcome -- but the
        // load-delay obligation is NOT released here (DS4): it
        // is released by the terminal disposition (the posted
        // execution or error delivery), so a fetched script
        // still queued behind an ordered head keeps holding it.
        // Only the retirement path below releases here, because
        // no terminal delivery will be posted for it.
        if (!DynamicDeliveryLive(node, state))
        {
            // Retired while the fetch was in flight: the outcome
            // is discarded and the obligation ends here, but an
            // ordered entry must still release its position or
            // the queue behind it would hold forever.
            ReleaseLoadDelay(state);
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = "the script element was retired while its fetch was in flight";
            if (state.Scheduling == ScriptScheduling.Ordered) DrainOrderedScriptQueue();
            return;
        }
        if (failure is not null || result is null || result.Status is < 200 or > 299)
        {
            // Resource failure: a transport or policy error, or
            // a response whose status is not an ok status (a 404
            // body is not a script, and never executes). The
            // terminal delivery is the element error event.
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = failure?.Message
                ?? (result is null ? "the fetch produced no result" : $"HTTP {result.Status}");
            BrowserDebugLog.Log("script", $"dynamic script fetch failed: {state.RequestUrl}: {state.FetchError}");
        }
        else if (!VerifyScriptIntegrity(state, result, out var sriIneligible))
        {
            // Subresource Integrity (DS4; eligibility per the
            // DS follow-up (B)): the response's bytes do not
            // match the element's integrity metadata, or the
            // response is not eligible for integrity
            // verification at all -- a resource failure, in the
            // same taxonomy as a transport failure: the error
            // event is the terminal delivery and the bytes
            // never execute.
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = sriIneligible
                ? "the response is not eligible for integrity verification (a cross-origin response the page cannot read); the source was not used"
                : "the response's bytes do not match the element's integrity metadata (SRI); the source was not used";
            BrowserDebugLog.Log("script", $"dynamic script integrity failure: {state.RequestUrl}");
        }
        else if (IsBlockedScriptMime(result.ContentType))
        {
            // G4: the classic-script MIME block (v7 block-mime
            // lane): audio/video/image essences and text/csv
            // never execute -- the terminal delivery is the
            // element error event, exactly like a resource
            // failure. Everything else keeps the existing
            // behavior (JavaScript types, text/html and
            // text/plain load).
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = $"the response MIME type '{result.ContentType}' is blocked for classic scripts; the source was not used";
            BrowserDebugLog.Log("script", $"dynamic script MIME-blocked: {state.RequestUrl}: {result.ContentType}");
        }
        else
        {
            state.FetchState = ScriptFetchState.Fetched;
            state.FinalUrl = result.FinalUrl;
            state.FetchedSource = TextDecoding.DecodeBytes(result.Bytes, result.CharacterSet);
            BrowserDebugLog.Log("script", $"dynamic script fetched: {state.RequestUrl} -> {result.FinalUrl} ({result.Bytes.Length} bytes)");
        }
        if (FetchQueueTraceEnabled) BrowserDebugLog.Log("script", $"fetch-queue fetch-complete seq={state.Sequence} url={state.RequestUrl} outcome={state.FetchState}");
        if (state.Scheduling == ScriptScheduling.Ordered) DrainOrderedScriptQueue();
        else if (state.FetchState == ScriptFetchState.Fetched)
            scheduler.Post(() => ExecuteDynamicExternalScript(node, state));
        else
            scheduler.Post(() => DeliverDynamicScriptError(node, state));
    }

    /// <summary>Releases the ordered queue's runnable prefix:
    /// entries whose fetch has reached an outcome, in
    /// preparation order. A failed entry releases its position
    /// (its delivery is the error event) and the next entry
    /// proceeds; an entry still fetching holds every entry
    /// behind it. Each delivery is posted as its own task, so
    /// executions keep the queue's one-script-per-task shape and
    /// the microtask checkpoint falls between them, as it does
    /// between the navigation pass's scripts.</summary>
    private void DrainOrderedScriptQueue()
    {
        var progressed = false;
        while (orderedScriptQueue.Count > 0)
        {
            var (node, state) = orderedScriptQueue[0];
            if (state.FetchState == ScriptFetchState.Fetching)
            {
                if (FetchQueueTraceEnabled) BrowserDebugLog.Log("script", $"fetch-queue head-blocked seq={state.Sequence} url={state.RequestUrl} behind={orderedScriptQueue.Count - 1}");
                break;
            }
            if (OrderedCrossQueueBlocked(state))
            {
                if (FetchQueueTraceEnabled) BrowserDebugLog.Log("script", $"fetch-queue cross-blocked seq={state.Sequence} url={state.RequestUrl} behind={orderedScriptQueue.Count - 1}");
                break;
            }
            orderedScriptQueue.RemoveAt(0);
            progressed = true;
            if (FetchQueueTraceEnabled) BrowserDebugLog.Log("script", $"fetch-queue delivered seq={state.Sequence} url={state.RequestUrl} outcome={state.FetchState}");
            if (state.FetchState == ScriptFetchState.Fetched)
                scheduler.Post(() => ExecuteDynamicExternalScript(node, state));
            else if (state.FetchState == ScriptFetchState.Failed)
                scheduler.Post(() => DeliverDynamicScriptError(node, state));
            // Any other state is an entry whose fetch never
            // started or whose record was superseded: drop it
            // and keep draining -- a dead head must not hold
            // the queue.
        }
        // A classic delivery posted here may release an ordered
        // module queued behind it (the cross-queue gate below).
        if (progressed) DrainOrderedModuleQueue();
    }

    /// <summary>The cross-queue half of the ordered gate (DS4,
    /// the ordered-boundary completion): the platform has ONE
    /// list of scripts that will execute in order, and this
    /// coordinator keeps it as two queues -- the ordered classic
    /// queue and the ordered module queue. An entry may proceed
    /// only when no entry with a smaller preparation sequence in
    /// the OTHER queue is still waiting: an ordered module does
    /// not kick ahead of a slow ordered classic inserted before
    /// it, and an ordered classic does not execute ahead of an
    /// ordered module inserted before it that is still
    /// discovering its graph. An entry leaves its queue when its
    /// delivery is POSTED, and the scheduler runs posted tasks
    /// in order, so a successor posted after its cross-queue
    /// predecessor's delivery still runs after it. Each drain
    /// re-invokes the other when it made progress, so a release
    /// on either side re-tests both heads; the re-invocation is
    /// progress-guarded and the queues are finite, so the pair
    /// always settles.</summary>
    private bool OrderedCrossQueueBlocked(ScriptState state)
    {
        foreach (var (_, otherState) in orderedScriptQueue)
            if (otherState.Sequence < state.Sequence) return true;
        foreach (var walk in orderedModuleQueue)
            if (walk.State.Sequence < state.Sequence) return true;
        return false;
    }

    /// <summary>The staleness revalidation every posted delivery
    /// runs first: the bindings live, the state record is still
    /// the preparation instance, and the node wrapper still
    /// resolves to the same node. This is the coordinator's
    /// generation stamp: identity, not ids, so a recycled node
    /// id can never receive a retired script's delivery.</summary>
    private bool DynamicDeliveryLive(BrowserDocument.Node node, ScriptState state) =>
        !disposed
        && scriptStates.TryGetValue(node.Id, out var current) && ReferenceEquals(current, state)
        && ReferenceEquals(document.GetById(node.Id), node);

    /// <summary>Executes one fetched dynamic classic script, as
    /// its own task on the page's queue: the navigation pass's
    /// shape (currentScript pushed around the evaluation; the
    /// source URL is the response's final URL, the script's base
    /// URL after redirects) through the coordinator's evaluation
    /// path. The load event follows the execution in the same
    /// task -- including when the script threw: the throw is the
    /// page's uncaught error (recorded as LastError by the
    /// evaluation), and the error event is reserved for resource
    /// failures.</summary>
    private void ExecuteDynamicExternalScript(BrowserDocument.Node node, ScriptState state)
    {
        // The terminal disposition (DS4): the element's
        // load-delay obligation ends with this task, whether or
        // not the element is still live to be executed -- the
        // obligation was the coordinator's, not the element's.
        ReleaseLoadDelay(state);
        if (!DynamicDeliveryLive(node, state)) return;
        var source = state.FetchedSource ?? "";
        state.FetchedSource = null;
        BrowserDebugLog.Log("script", $"dynamic script executing: {state.RequestUrl} (seq={state.Sequence})");
        EvaluateDynamicScript(node, source, state.FinalUrl ?? state.RequestUrl, "external");
        DispatchScriptEvent(node, "load");
    }

    /// <summary>Delivers a resource failure: the element error
    /// event, as its own task. The fetched body (if the failure
    /// carried one, like a 404 page) never executes.</summary>
    private void DeliverDynamicScriptError(BrowserDocument.Node node, ScriptState state)
    {
        // The terminal disposition (DS4): as for execution, the
        // load-delay obligation ends with this task.
        ReleaseLoadDelay(state);
        if (!DynamicDeliveryLive(node, state)) return;
        BrowserDebugLog.Log("script", $"dynamic script error event: {state.RequestUrl}: {state.FetchError}");
        DispatchScriptEvent(node, "error");
    }

    /// <summary>Dispatches a script load/error event: the
    /// platform's non-bubbling dispatch, built on the existing
    /// event machinery with the bubbles flag honored
    /// (DispatchEventObject's honorBubbles path) rather than a
    /// parallel mechanism. The capture phase runs from the root,
    /// so document capture listeners are reached with the
    /// element as target -- the base loader's RMb watchdog is
    /// exactly that shape, and its stopPropagation call then
    /// prevents the target delivery, as in browsers; the target
    /// phase delivers to the element's listeners and its
    /// handler property; and there is no bubble phase. This is
    /// the general mechanism for non-bubbling events, not a
    /// script special case; the historical DispatchEvent keeps
    /// its always-bubbles behaviour for the pipeline's existing
    /// callers. One standing subset limit, unchanged: window
    /// listeners are not on a node's propagation path in this
    /// codebase, so a window capture listener does not see
    /// resource events here as it would in a browser.</summary>
    private void DispatchScriptEvent(BrowserDocument.Node node, string type)
    {
        var state = new EventState { Type = type, TargetNode = node, Bindings = this, Bubbles = false, Cancelable = false };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
        DispatchEventObject(state, eventObject, honorBubbles: true);
    }

    // ---- stylesheet link load/error delivery ----------------------

    public void NotifyLinkSettled(BrowserDocument.Node node, string href, bool success)
    {
        scheduler.Post(() =>
        {
            if (disposed) return;
            if (!ReferenceEquals(document.GetById(node.Id), node)) return;
            if (!string.Equals(node.GetAttribute("href"), href, StringComparison.Ordinal)) return;
            if (!linkLoadsDelivered.Add(node.Id + "\n" + href)) return;
            DispatchScriptEvent(node, success ? "load" : "error");
        });
    }

    /// <summary>Opens a new load cycle for (element, href): the
    /// host's dynamic-stylesheet path calls this when it starts
    /// a fetch, clearing the pair's delivered record so the new
    /// cycle's settle fires its own event (an href round trip,
    /// a rel toggle or a remove/reinsert is a new load in a
    /// browser). Recollection settles, which open no cycle, keep
    /// deduping against whatever the last delivery recorded.</summary>
    internal void ResetLinkLoad(BrowserDocument.Node node, string href)
    {
        linkLoadsDelivered.Remove(node.Id + "\n" + href);
    }

    // ---- style load/error delivery (G2: dynamic <style> @import) ----
    // A dynamic style element whose text carries @import settles
    // through the engine once its imports resolve: the bindings
    // deliver the element's load or error event on the page
    // scheduler, once per (element, text), like the link path.
    // A text edit mid-flight retires the cycle (the completion
    // revalidates the text), and an override change revalidates
    // against the override.
    private readonly HashSet<string> styleLoadsDelivered = new(StringComparer.Ordinal);

    public void NotifyStyleSettled(BrowserDocument.Node node, string text, bool success)
    {
        scheduler.Post(() =>
        {
            if (disposed) return;
            if (!ReferenceEquals(document.GetById(node.Id), node)) return;
            string current;
            if (styleOverrideText.TryGetValue(node.Id, out var overridden)) current = overridden;
            else current = TextContentOf(document, node);
            if (!string.Equals(current, text, StringComparison.Ordinal)) return;
            if (!styleLoadsDelivered.Add(node.Id + "\n" + text)) return;
            DispatchScriptEvent(node, success ? "load" : "error");
        });
    }

    internal void ResetStyleLoad(BrowserDocument.Node node, string text)
    {
        styleLoadsDelivered.Remove(node.Id + "\n" + text);
    }

    // The script-override texts the host applied (mirrors the
    // host's override map for settle validation): set alongside
    // every bridge push, cleared with it.
    private readonly Dictionary<string, string> styleOverrideText = new(StringComparer.Ordinal);

    /// <summary>Opens a new load cycle for (element, src): the
    /// host's image collection calls this when a source change
    /// sends the node back to fetch, clearing the pair's delivered
    /// record so the new settle fires its own event. Same-cycle
    /// recollection settles keep deduping.</summary>
    internal void ResetImageLoad(BrowserDocument.Node node, string src)
    {
        imageLoadsDelivered.Remove(node.Id + "\n" + src);
    }

    // ---- img load/error delivery (T2a) ---------------------------
    // The view settles every collected img through the engine's
    // NotifyImageSettled. Delivery is posted to the page scheduler
    // (never made from a fetch continuation) and fires once per
    // (element, src): a recollection re-settling the same src does
    // not re-fire, a detached element receives nothing, and an
    // element whose src changed since the fetch belongs to a new
    // load cycle the next collection settles. The event reuses the
    // script path's non-bubbling delivery -- an img's load does
    // not bubble in a browser either. Until this step the engine
    // fetched and decoded images itself yet fired zero events and
    // left complete false (bcomplete-diagnosis img-firing probe).
    private readonly HashSet<string> imageLoadsDelivered = new(StringComparer.Ordinal);

    public void NotifyImageSettled(BrowserDocument.Node node, string src, bool success)
    {
        scheduler.Post(() =>
        {
            if (disposed) return;
            if (!ReferenceEquals(document.GetById(node.Id), node)) return;
            if (!string.Equals(node.GetAttribute("src"), src, StringComparison.Ordinal)) return;
            SettleImageDecodeWaiters(node, src, success);
            if (!imageLoadsDelivered.Add(node.Id + "\n" + src)) return;
            DispatchScriptEvent(node, success ? "load" : "error");
        });
    }

    // ---- DS3: dynamic module scripts ------------------------

    /// <summary>Prepares one dynamic module script: the
    /// scheduling category is snapshotted exactly as for classic
    /// scripts (force-async, or an async attribute, delivers on
    /// graph completion; async = false joins the ordered module
    /// queue, whose entries initiate in preparation order), the
    /// entry is captured, and the graph walk starts. Evaluation
    /// is never synchronous at insertion -- modules are deferred
    /// by nature, and the kick is posted as a task when the
    /// graph is ready.</summary>
    private void PrepareModuleScript(BrowserDocument.Node node, ScriptState state)
    {
        state.Preparation = ScriptPreparation.ModuleDeferred;
        state.PreparationDocumentKey = DocumentKeyOf(node);
        state.Scheduling = state.ForceAsync || node.GetAttribute("async") is not null
            ? ScriptScheduling.Async : ScriptScheduling.Ordered;
        state.Sequence = ++scriptSequence;
        if (moduleHost is null || !moduleHost.ModulesReady)
        {
            state.AlreadyStarted = true;
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = "native modules are unavailable in this JavaScriptCore build (the module shim export is missing)";
            HoldLoadDelay(state);
            scheduler.Post(() => { if (DynamicDeliveryLive(node, state)) DispatchScriptEvent(node, "error"); ReleaseLoadDelay(state); });
            return;
        }
        var src = node.GetAttribute("src");
        if (!string.IsNullOrEmpty(src))
        {
            state.AlreadyStarted = true;
            state.FetchState = ScriptFetchState.Fetching;
            HoldLoadDelay(state);
            state.RequestUrl = ResolveScriptUrl(src);
            var walk = new ModuleWalk { Node = node, State = state, EntryKey = state.RequestUrl };
            moduleWalks[node.Id] = walk;
            if (state.Scheduling == ScriptScheduling.Ordered) orderedModuleQueue.Add(walk);
            walk.Pending.Enqueue((state.RequestUrl, null));
            ProcessModuleWalk(walk);
            return;
        }
        var source = ScriptTextOf(node);
        // An empty inline module is NOT marked started, the
        // classic rule: it has nothing to run yet, and a later
        // text change must reconsider it.
        if (string.IsNullOrWhiteSpace(source)) return;
        state.AlreadyStarted = true;
        state.FetchState = ScriptFetchState.Fetching;
        HoldLoadDelay(state);
        if (navigation?.CurrentUrl is not { } pageUrl || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri))
        {
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = "an inline module has no base URI";
            scheduler.Post(() => { if (DynamicDeliveryLive(node, state)) DispatchScriptEvent(node, "error"); ReleaseLoadDelay(state); });
            return;
        }
        // An inline module's entry key is synthetic and unique
        // to the element; its specifiers resolve against the
        // page URL (the pending item's base), as the navigation
        // pass's inline modules resolve against the document.
        var entryKey = pageUrl + "#module-dyn-" + node.Id;
        state.RequestUrl = entryKey;
        var inlineWalk = new ModuleWalk { Node = node, State = state, EntryKey = entryKey };
        moduleWalks[node.Id] = inlineWalk;
        if (state.Scheduling == ScriptScheduling.Ordered) orderedModuleQueue.Add(inlineWalk);
        moduleHost.RegisterModuleSource(new ModuleRegistryKey(entryKey), source);
        inlineWalk.Pending.Enqueue((entryKey, pageUri));
        ProcessModuleWalk(inlineWalk);
    }

    /// <summary>Advances one graph walk as far as the registry
    /// lets it: available modules are scanned (their specifiers
    /// join the pending queue, resolved against the module's
    /// canonical URL), a failed module fails the walk, a module
    /// another walk is fetching parks this one on the registry's
    /// waiter, and a not-yet-requested module is claimed and its
    /// fetch started (the completion resumes the walk). When
    /// the pending queue drains, discovery is done: the walk's
    /// completion is posted (or, for an ordered module, the
    /// ordered queue is drained).</summary>
    private void ProcessModuleWalk(ModuleWalk walk)
    {
        if (walk.Completed || walk.DiscoveryDone || moduleHost is not { } host) return;
        while (walk.Pending.Count > 0)
        {
            var (key, baseOverride) = walk.Pending.Peek();
            var registryKey = new ModuleRegistryKey(key);
            switch (host.GetModuleState(registryKey))
            {
                case ModuleRegistryState.Available:
                {
                    walk.Pending.Dequeue();
                    if (!host.TryGetModuleSource(registryKey, out var source, out var canonical))
                    {
                        // Available on the state read, sourceless
                        // on this one: availability is derived
                        // from source presence and registration
                        // never removes a source, so the pairing
                        // should not occur -- fail the walk rather
                        // than kick a graph the loader cannot
                        // serve, defensively.
                        walk.Failure ??= $"the module {key} is registered as available but has no source";
                        continue;
                    }
                    if (!walk.Visited.Add(canonical)) continue;
                    walk.Visited.Add(key);
                    ScanModuleSpecifiers(walk, source, baseOverride ?? new Uri(canonical));
                    continue;
                }
                case ModuleRegistryState.Failed:
                    walk.Pending.Dequeue();
                    walk.Failure ??= host.GetModuleError(registryKey) ?? $"the module {key} failed to load";
                    continue;
                case ModuleRegistryState.Fetching:
                    // Another walk (or the pass, or the on-demand
                    // path) owns this fetch: park until the
                    // registry settles the key. The key stays at
                    // the head of the queue; resumption
                    // reprocesses it in its settled state.
                    host.WhenModuleSettled(registryKey, _ => scheduler.Post(() =>
                    {
                        if (!walk.Completed) ProcessModuleWalk(walk);
                    }));
                    return;
                case ModuleRegistryState.NotRequested:
                    if (!host.TryBeginModuleFetch(registryKey))
                        continue; // lost a claim race: re-read the state
                    walk.Pending.Dequeue();
                    StartModuleFetch(walk, key);
                    return; // the fetch completion resumes the walk
            }
        }
        walk.DiscoveryDone = true;
        if (walk.State.Scheduling == ScriptScheduling.Ordered) DrainOrderedModuleQueue();
        else if (walk.Failure is not null) scheduler.Post(() => DeliverModuleError(walk));
        else scheduler.Post(() => KickModuleWalk(walk));
    }

    /// <summary>Scans one registered module's static specifiers
    /// into the walk's pending queue, resolved against the
    /// module's own URL -- the navigation pass's discovery rules
    /// (a bare specifier without an import map fails; a
    /// specifier that does not resolve fails).</summary>
    private void ScanModuleSpecifiers(ModuleWalk walk, string source, Uri baseUri)
    {
        foreach (var specifier in ModuleGraphScanner.Specifiers(source))
        {
            if (!Uri.TryCreate(specifier, UriKind.Absolute, out _) && !specifier.StartsWith('/') && !specifier.StartsWith("./", StringComparison.Ordinal) && !specifier.StartsWith("../", StringComparison.Ordinal))
            {
                walk.Failure ??= $"the bare specifier '{specifier}' needs an import map, which is not supported; the module was not executed";
                return;
            }
            Uri depUri;
            try { depUri = new Uri(baseUri, specifier); }
            catch (Exception ex) { walk.Failure ??= $"the specifier '{specifier}' does not resolve: {ex.Message}"; return; }
            var dep = depUri.AbsoluteUri;
            if (!walk.Visited.Contains(dep)) walk.Pending.Enqueue((dep, null));
        }
    }

    private void StartModuleFetch(ModuleWalk walk, string key)
    {
        BrowserDebugLog.Log("script", $"dynamic module fetch started: {key} (seq={walk.State.Sequence})");
        // No load-delay increment here (DS4): the obligation is
        // per ELEMENT -- held at preparation, released at the
        // element's terminal disposition -- so a graph's fetch
        // count never was the obligation's lifetime. DS3 counted
        // fetches in this counter; DS4's accounting replaces
        // that with the element obligation.
        if (network is null)
        {
            // No network bridge in this context: the fetch fails
            // as a resource failure, delivered through the queue
            // like any other completion -- never inline in the
            // inserting operation.
            scheduler.Post(() => CompleteModuleFetchForWalk(walk, key, null,
                new PageFetchFailure("dynamic module fetch has no network bridge in this context")));
            return;
        }
        network.FetchModuleScript(key, (result, failure) => CompleteModuleFetchForWalk(walk, key, result, failure));
    }

    /// <summary>A dynamic module fetch's completion: runs as a
    /// task on the page's queue (the bridge's delivery
    /// contract). The REGISTRY settles first, whatever became of
    /// the element that claimed the fetch -- a claim must always
    /// be settled, because other walks may be parked on the key,
    /// and a retired element must not take their completion down
    /// with it. Only then does the claiming walk resume: a
    /// fetched module is scanned (registered under its final
    /// URL; its specifiers resolve against that URL) and
    /// discovery continues. Removal from the tree is not
    /// retirement, the classic rule; a released element retires
    /// its walk silently.</summary>
    private void CompleteModuleFetchForWalk(ModuleWalk walk, string requestedKey, PageModuleFetchResult? result, PageFetchFailure? failure)
    {
        if (moduleHost is not { } host) return;
        var registryKey = new ModuleRegistryKey(requestedKey);
        string? fetchedSource = null;
        string? finalUrl = null;
        try
        {
            if (failure is not null || result is null)
                host.FailModuleFetch(registryKey, failure?.Message ?? "the fetch produced no result");
            else if (result.Status is < 200 or > 299)
                host.FailModuleFetch(registryKey, $"HTTP {result.Status}");
            else if (result.ContentType is { } contentType && !IsJavaScriptModuleMime(contentType))
                host.FailModuleFetch(registryKey, $"the response MIME type '{contentType}' is not a JavaScript MIME type; the module was not executed");
            else
            {
                fetchedSource = TextDecoding.DecodeBytes(result.Bytes, result.CharacterSet);
                finalUrl = result.FinalUrl;
                host.CompleteModuleFetch(registryKey, fetchedSource, finalUrl);
            }
        }
        catch (ObjectDisposedException) { return; } // the realm went away mid-settle; nothing may complete
        if (walk.Completed || disposed) return;
        if (!DynamicDeliveryLive(walk.Node, walk.State)) { RetireModuleWalk(walk); return; }
        if (fetchedSource is not null && finalUrl is not null)
        {
            // The fetched module was registered (under its final
            // URL) BEFORE its specifiers are scanned, so a cycle
            // back-edge to it reads Available, never Fetching.
            if (walk.Visited.Add(finalUrl))
            {
                walk.Visited.Add(requestedKey);
                ScanModuleSpecifiers(walk, fetchedSource, new Uri(finalUrl));
            }
        }
        else if (host.GetModuleState(registryKey) == ModuleRegistryState.Failed)
        {
            walk.Failure ??= host.GetModuleError(registryKey) ?? $"the module {requestedKey} failed to load";
        }
        ProcessModuleWalk(walk);
    }

    /// <summary>The module MIME test, mirroring the navigation
    /// pass's IsJavaScriptMime (BrowserPageView): a module
    /// response whose content type is present and not a
    /// JavaScript type is a resource failure and never
    /// registers.</summary>
    private static bool IsJavaScriptModuleMime(string contentType) =>
        contentType.Trim().ToLowerInvariant() is
            "text/javascript" or "application/javascript"
            or "text/ecmascript" or "application/ecmascript"
            or "text/jscript" or "application/x-javascript" or "text/x-javascript"
            or "application/x-ecmascript" or "text/x-ecmascript";

    /// <summary>Retires a walk whose element is gone: no kick,
    /// no event, and an ordered queue behind it is released.</summary>
    private void RetireModuleWalk(ModuleWalk walk)
    {
        walk.Completed = true;
        ReleaseLoadDelay(walk.State);
        moduleWalks.Remove(walk.Node.Id);
        if (orderedModuleQueue.Remove(walk)) DrainOrderedModuleQueue();
    }

    /// <summary>Releases the ordered module queue's runnable
    /// head: an entry whose discovery has finished, in
    /// preparation order. A head still discovering holds every
    /// entry behind it; a failed head delivers its error and
    /// releases its position. Each completion is posted as its
    /// own task, the classic queues' shape.</summary>
    private void DrainOrderedModuleQueue()
    {
        var progressed = false;
        while (orderedModuleQueue.Count > 0)
        {
            var head = orderedModuleQueue[0];
            if (head.Completed) { orderedModuleQueue.RemoveAt(0); progressed = true; continue; }
            if (!head.DiscoveryDone) break;
            if (OrderedCrossQueueBlocked(head.State)) break;
            orderedModuleQueue.RemoveAt(0);
            progressed = true;
            if (head.Failure is not null) scheduler.Post(() => DeliverModuleError(head));
            else scheduler.Post(() => KickModuleWalk(head));
        }
        // A module kick posted here may release an ordered
        // classic queued behind it (the cross-queue gate above).
        if (progressed) DrainOrderedScriptQueue();
    }

    /// <summary>Delivers a module graph failure: the element
    /// error event, as its own task. Every element whose walk
    /// depended on the failed module delivers its own -- a
    /// shared failure is not one element's event.</summary>
    private void DeliverModuleError(ModuleWalk walk)
    {
        if (walk.Completed) return;
        if (!DynamicDeliveryLive(walk.Node, walk.State)) { RetireModuleWalk(walk); return; }
        walk.Completed = true;
        moduleWalks.Remove(walk.Node.Id);
        walk.State.FetchState = ScriptFetchState.Failed;
        walk.State.FetchError = walk.Failure;
        BrowserDebugLog.Log("script", $"dynamic module error event: {walk.EntryKey}: {walk.Failure}");
        DispatchScriptEvent(walk.Node, "error");
        ReleaseLoadDelay(walk.State);
    }

    /// <summary>Kicks one prepared dynamic module element
    /// through the native loader, as its own task on the page's
    /// queue. The kick's initiation is the completion the
    /// element observes: Chrome measurement (DS3, the
    /// ds3-chrome probe) puts the load event AT evaluation
    /// initiation -- a module whose evaluation throws still
    /// fires load (the throw is the page's uncaught error), and
    /// a top-level await does not hold the event (load fired
    /// with only the module's synchronous prefix run; the
    /// await's continuation landed some 300ms later). The
    /// settlement is still observed: an evaluation rejection is
    /// recorded on the state record as the page's uncaught
    /// error, the classic taxonomy. currentScript is never
    /// pushed for module evaluation, so a module reads null --
    /// DS1's contract, fixture-verified on this path in section
    /// 149.</summary>
    private void KickModuleWalk(ModuleWalk walk)
    {
        if (walk.Completed) return;
        if (!DynamicDeliveryLive(walk.Node, walk.State)) { RetireModuleWalk(walk); return; }
        if (moduleHost is not { } host) { RetireModuleWalk(walk); return; }
        walk.Completed = true;
        moduleWalks.Remove(walk.Node.Id);
        walk.State.FetchState = ScriptFetchState.Fetched;
        Task<string?> evaluation;
        try { evaluation = host.StartModuleEntry(walk.EntryKey, navigation?.CurrentUrl ?? ""); }
        catch (ObjectDisposedException) { return; }
        // The load delivery is posted, not fired inline: the
        // native evaluation's synchronous prefix runs as the
        // queue's jobs turn (the microtask checkpoint between
        // this task and the next), and Chrome's order is the
        // prefix first, the event second -- both inside the
        // same turn, some 300ms before a top-level await's
        // continuation in the measured fixture.
        var loadNode = walk.Node;
        var loadState = walk.State;
        scheduler.Post(() => { if (DynamicDeliveryLive(loadNode, loadState)) DispatchScriptEvent(loadNode, "load"); ReleaseLoadDelay(loadState); });
        _ = evaluation.ContinueWith(t =>
        {
            var error = t.Status == TaskStatus.RanToCompletion ? t.Result
                : t.Exception?.GetBaseException().Message ?? "the module evaluation faulted";
            if (error is not null) scheduler.Post(() => RecordModuleEvaluationError(walk, error));
        }, TaskScheduler.Default);
    }

    private void RecordModuleEvaluationError(ModuleWalk walk, string error)
    {
        if (disposed) return;
        if (!DynamicDeliveryLive(walk.Node, walk.State)) return;
        walk.State.LastError = error;
        BrowserDebugLog.Log("script", $"dynamic module evaluation error (the page's uncaught error): {walk.EntryKey}: {error}");
    }

    /// <summary>The coordinator-owned currentScript stack:
    /// pushed for the duration of every classic script execution
    /// (the navigation pass's, through the engine, and dynamic
    /// inline execution here) and popped on completion, so a
    /// script that synchronously inserts another script sees its
    /// own association restored afterwards. Module evaluation
    /// never pushes; timer and event callbacks run unpushed and
    /// read null.</summary>
    internal void PushCurrentScript(BrowserDocument.Node node) => currentScriptStack.Push(node);

    internal void PopCurrentScript()
    {
        if (currentScriptStack.Count > 0) currentScriptStack.Pop();
    }

    private static IntPtr GetCurrentScript(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var bindings = target.Bindings;
        return bindings.currentScriptStack.Count > 0
            ? bindings.WrapElement(bindings.currentScriptStack.Peek())
            : JSValueMakeNull(ctx);
    }

    /// <summary>Records that the navigation pass executed this
    /// script element (called through the engine from the pass's
    /// execution path): the already-started flag is what a later
    /// clone carries, so a clone of an executed parser script
    /// does not execute either.</summary>
    internal void MarkScriptExecuted(BrowserDocument.Node node)
    {
        var state = GetOrCreateScriptState(node);
        state.AlreadyStarted = true;
        if (state.Preparation == ScriptPreparation.Unprepared)
            state.Preparation = ScriptPreparation.Prepared;
    }

    /// <summary>Fragment-parsing provenance (innerHTML,
    /// insertAdjacentHTML): scripts the fragment parser produces
    /// are marked already-started at creation -- they must never
    /// execute, however they are later inserted -- EXCEPT inside
    /// template content, where inertness comes from
    /// connectedness instead, so a stamped clone of template
    /// content executes (the Chrome shape). Called at the two
    /// InsertFragment call sites with exactly the roots that
    /// parse inserted, inside the same operation -- ahead of
    /// the drain.</summary>
    private void NoteFragmentScripts(IReadOnlyList<BrowserDocument.Node> insertedRoots, BrowserDocument.Node insertionScope)
    {
        void Visit(BrowserDocument.Node node, bool inertZone)
        {
            if (IsScriptElement(node))
            {
                var state = GetOrCreateScriptState(node);
                state.Provenance = ScriptProvenance.Fragment;
                if (!inertZone) state.AlreadyStarted = true;
            }
            foreach (var child in node.Children) Visit(child, inertZone);
            if (document.TemplateContentOf(node) is { } content)
                foreach (var child in content.Children) Visit(child, true);
        }
        var scopeInert = InTemplateContent(insertionScope);
        foreach (var root in insertedRoots) Visit(root, scopeInert);
    }

    /// <summary>Cloning carries the source's already-started
    /// flag (the standard's cloning steps for script elements):
    /// a clone of a started script never executes; a clone of an
    /// unstarted one is a fresh script-created element (its
    /// creation was stamped by the create case in the mutation
    /// handler) and executes on insertion.</summary>
    /// <summary>CloneNode/importNode shadow step (DOM Standard):
    /// a deep clone of a host whose shadow root is clonable carries
    /// a copy of that root (mode and flags preserved, children
    /// deep-cloned). Non-clonable roots stay behind, and shallow
    /// clones never copy shadow content.</summary>
    private void CarryClonableShadow(BrowserDocument.Node source, BrowserDocument.Node clone, bool deep)
    {
        if (!deep) return;
        var sourceDocument = DocOfNode(source);
        var cloneDocument = DocOfNode(clone);
        if (sourceDocument.ShadowRootOf(source) is not { } sourceShadow) return;
        if (!shadowFlags.TryGetValue(StoreQualifiedId(sourceShadow), out var flags) || !flags.Clonable) return;
        if (!shadowModes.TryGetValue(StoreQualifiedId(sourceShadow), out var mode)) mode = "open";
        var cloneShadow = cloneDocument.AttachShadowRoot(clone);
        RecordCreationScope(ChildScopeOf(clone), cloneShadow);
        shadowModes[StoreQualifiedId(cloneShadow)] = mode;
        shadowFlags[StoreQualifiedId(cloneShadow)] = flags;
        foreach (var child in sourceShadow.Children) cloneDocument.Insert(cloneShadow, CloneNodeTree(cloneDocument, child, true));
    }

    private void CarryScriptStateToClone(BrowserDocument.Node source, BrowserDocument.Node clone)
    {
        void Carry(BrowserDocument.Node sourceNode, BrowserDocument.Node cloneNode)
        {
            if (IsScriptElement(sourceNode) && IsScriptElement(cloneNode))
            {
                var sourceState = ScriptStateOf(sourceNode);
                var cloneState = GetOrCreateScriptState(cloneNode);
                cloneState.AlreadyStarted = sourceState.AlreadyStarted;
                cloneState.Preparation = ScriptPreparation.Unprepared;
            }
            var sourceChildren = sourceNode.Children;
            var cloneChildren = cloneNode.Children;
            for (int i = 0; i < sourceChildren.Count && i < cloneChildren.Count; i++)
                Carry(sourceChildren[i], cloneChildren[i]);
            if (document.TemplateContentOf(sourceNode) is { } sourceContent && document.TemplateContentOf(cloneNode) is { } cloneContent)
            {
                var sourceContentChildren = sourceContent.Children;
                var cloneContentChildren = cloneContent.Children;
                for (int i = 0; i < sourceContentChildren.Count && i < cloneContentChildren.Count; i++)
                    Carry(sourceContentChildren[i], cloneContentChildren[i]);
            }
        }
        Carry(source, clone);
    }

    // ---- DS1: the HTMLScriptElement members ----------------------

    // Class-table-shaped callbacks registered on the interface
    // prototype by InstallMigratedMembers group (7), dispatched
    // through the brand-validating adapters (ScriptElement
    // brand). src is the exception: it reuses the shared table
    // implementation (GetSrc / SetSrc) directly.

    private static IntPtr GetScriptReflectedAttribute(IntPtr ctx, IntPtr obj, string name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Node.GetAttribute(name) ?? "");
    }

    private static bool SetScriptReflectedAttribute(IntPtr ctx, IntPtr obj, string name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, name, ToManagedString(ctx, value)));
    }

    private static IntPtr GetScriptBooleanAttribute(IntPtr ctx, IntPtr obj, string name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return JSValueMakeBoolean(ctx, target is not null && target.Node.GetAttribute(name) is not null);
    }

    private static bool SetScriptBooleanAttribute(IntPtr ctx, IntPtr obj, string name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueToBoolean(ctx, value)) target.Bindings.DocOf(target).SetAttribute(target.Node, name, "");
            else target.Bindings.DocOf(target).RemoveAttribute(target.Node, name);
        });
    }

    /// <summary>script.async, Chrome-measured semantics
    /// (base-boot verification, Checks section 148): the getter
    /// is the force-async state OR the content attribute. The
    /// setter clears the force-async state and reflects the
    /// value into the content attribute (present iff true) --
    /// so a parser-inserted script carrying the attribute whose
    /// async property is set false reads false, as in Chrome.
    /// An async attribute change through any other path also
    /// clears the state (the Mutated collector's attribute
    /// case). Before this correction (DS1) the setter was
    /// state-only: created scripts set true read back true but
    /// grew no attribute, and the parser-attribute case above
    /// diverged.</summary>
    private static IntPtr GetScriptAsync(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx,
            target.Bindings.ScriptStateOf(target.Node).ForceAsync || target.Node.GetAttribute("async") is not null);
    }

    private static bool SetScriptAsync(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            target.Bindings.GetOrCreateScriptState(target.Node).ForceAsync = false;
            if (JSValueToBoolean(ctx, value)) target.Bindings.DocOf(target).SetAttribute(target.Node, "async", "");
            else target.Bindings.DocOf(target).RemoveAttribute(target.Node, "async");
        });
    }

    private static IntPtr GetScriptDefer(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptBooleanAttribute(ctx, obj, "defer", out exception);

    private static bool SetScriptDefer(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptBooleanAttribute(ctx, obj, "defer", value, out exception);

    private static IntPtr GetScriptNoModule(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptBooleanAttribute(ctx, obj, "nomodule", out exception);

    private static bool SetScriptNoModule(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptBooleanAttribute(ctx, obj, "nomodule", value, out exception);

    private static IntPtr GetScriptType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptReflectedAttribute(ctx, obj, "type", out exception);

    private static bool SetScriptType(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptReflectedAttribute(ctx, obj, "type", value, out exception);

    // IDL reflection sweep (surface 4): referrerPolicy is an
    // enumerated reflection (limited to known values, missing
    // and invalid -> ""), not the plain string the script
    // surface shipped. Keywords are the shared
    // ValidReferrerPolicies table (fetch integration).
    private static IntPtr GetScriptReferrerPolicy(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        ReflectEnumGet(ctx, obj, "referrerpolicy", ValidReferrerPolicies, "", "", out exception);

    private static bool SetScriptReferrerPolicy(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        ReflectStringSet(ctx, obj, "referrerpolicy", value, out exception);

    /// <summary>script.integrity: content-attribute reflection
    /// only. No SRI enforcement exists anywhere in the fetch
    /// pipeline (step 0, Q6); the surface does not imply any.</summary>
    private static IntPtr GetScriptIntegrity(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptReflectedAttribute(ctx, obj, "integrity", out exception);

    private static bool SetScriptIntegrity(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptReflectedAttribute(ctx, obj, "integrity", value, out exception);

    /// <summary>script.text: the concatenated child text (the
    /// same walk as textContent); the setter replaces all
    /// children with one text node -- its mutations re-enter
    /// preparation through the journal like any other text
    /// change.</summary>
    private static IntPtr GetScriptText(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target is null ? "" : target.Bindings.ScriptTextOf(target.Node));
    }

    private static bool SetScriptText(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.document;
            var node = target.Node;
            foreach (var child in node.Children) document.Remove(node, child);
            var text = ToManagedString(ctx, value);
            if (text.Length > 0) document.Insert(node, document.CreateText(text));
        });
    }

    /// <summary>script.crossOrigin: the CORS settings attribute
    /// reflection -- absent reads null, "use-credentials" (any
    /// case) reads "use-credentials", anything else present
    /// reads "anonymous"; the setter sanitizes the same way and
    /// null removes the attribute.</summary>
    private static IntPtr GetScriptCrossOrigin(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var attribute = target.Node.GetAttribute("crossorigin");
        if (attribute is null) return JSValueMakeNull(ctx);
        return MakeString(ctx, string.Equals(attribute, "use-credentials", StringComparison.OrdinalIgnoreCase) ? "use-credentials" : "anonymous");
    }

    private static bool SetScriptCrossOrigin(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
                target.Bindings.DocOf(target).RemoveAttribute(target.Node, "crossorigin");
            else
            {
                var text = ToManagedString(ctx, value);
                target.Bindings.DocOf(target).SetAttribute(target.Node, "crossorigin",
                    string.Equals(text, "use-credentials", StringComparison.OrdinalIgnoreCase) ? "use-credentials" : "anonymous");
            }
        });
    }

    /// <summary>The script event-handler attributes (onload /
    /// onerror): the handler-property half of the one listeners
    /// registry, mirroring the window handler properties
    /// (WindowHandlerSet) -- replacing the property removes the
    /// old IsHandlerProp registration, a callable value is
    /// protected and registered, anything else clears the slot.
    /// The value store is per (node, type). Delivery of load /
    /// error is DS2's; the attribute surface and its
    /// registration land now.</summary>
    private static IntPtr GetScriptHandler(IntPtr ctx, IntPtr obj, string type, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        return target.Bindings.scriptHandlerValues.TryGetValue(target.Node.Id + "\n" + type, out var fn) ? fn : JSValueMakeNull(ctx);
    }

    private static bool SetScriptHandler(IntPtr ctx, IntPtr obj, string type, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var bindings = target.Bindings;
        if (!bindings.listeners.TryGetValue(target.Node.Id, out var byType)) bindings.listeners[target.Node.Id] = byType = new(StringComparer.Ordinal);
        if (!byType.TryGetValue(type, out var list)) byType[type] = list = [];
        var old = list.FindIndex(e => e.IsHandlerProp);
        if (old >= 0) { JSValueUnprotect(bindings.context, list[old].Function); list.RemoveAt(old); }
        bindings.scriptHandlerValues.Remove(target.Node.Id + "\n" + type);
        if (JSValueIsObject(ctx, value) && IsFunctionValue(ctx, value))
        {
            JSValueProtect(bindings.context, value);
            list.Add(new ListenerEntry(value, false, false, true));
            bindings.scriptHandlerValues[target.Node.Id + "\n" + type] = value;
        }
        return true;
    }

    private static IntPtr GetScriptOnload(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptHandler(ctx, obj, "load", out exception);

    private static bool SetScriptOnload(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptHandler(ctx, obj, "load", value, out exception);

    private static IntPtr GetScriptOnerror(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptHandler(ctx, obj, "error", out exception);

    private static bool SetScriptOnerror(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptHandler(ctx, obj, "error", value, out exception);

    private void ForEachInComposedTree(BrowserDocument.Node node, Action<BrowserDocument.Node> action)
    {
        action(node);
        foreach (var child in document.Descendants(node))
        {
            action(child);
            if (document.ShadowRootOf(child) is { } shadow)
                ForEachInComposedTree(shadow, action);
        }
        if (document.ShadowRootOf(node) is { } own)
            ForEachInComposedTree(own, action);
    }

    /// <summary>Insertion/removal detection for lifecycle callbacks,
    /// off the same mutation journal MutationObserver uses.
    /// Delivery is synchronous at the mutation point. A move across
    /// the connected boundary fires disconnected (for a connected
    /// old parent) then connected (for a connected new parent), as
    /// the removal-then-insertion steps do.</summary>
    /// <summary>QS-trace only: watch the mutation journal for the
    /// kevlar stamp moves -- fragment insertions and any mutation
    /// whose node or parent is a yt-icon-button. Never throws.</summary>
    private void OnDocumentMutatedForQsTrace(BrowserMutation mutation)
    {
        if (!QsTraceEnabled || disposed) return;
        if (mutation.Kind is "attribute" or "text") return;
        try
        {
            var node = document.GetById(mutation.NodeId);
            if (node is null) return;
            var newParent = mutation.NewParentId is { } np ? document.GetById(np) : null;
            var oldParent = mutation.OldParentId is { } op ? document.GetById(op) : null;
            var isFrag = node.Name == "#document-fragment";
            var isIcon = node.Name == "yt-icon-button";
            var parentIcon = newParent?.Name == "yt-icon-button" || oldParent?.Name == "yt-icon-button";
            if (!isFrag && !isIcon && !parentIcon) return;
            var kids = isFrag || isIcon
                ? $" kids={node.Children.Count} [{string.Join(",", node.Children.Take(8).Select(c => c.Name ?? "?"))}]"
                : "";
            var btn = isFrag ? BrowserSelector.Parse("#button").QueryAll(document, node).FirstOrDefault() : null;
            BrowserDebugLog.Log("qstrace", $"mut kind={mutation.Kind} node={node.Name}#{node.Id}{kids} oldParent={(oldParent is null ? "null" : oldParent.Name + "#" + oldParent.Id)} newParent={(newParent is null ? "null" : newParent.Name + "#" + newParent.Id)}" + (isFrag ? $" fragHasButton={(btn is null ? "no" : btn.Name + "#" + btn.Id)}" : ""));
        }
        catch { /* trace only */ }
    }

    private void OnDocumentMutatedForCustomElements(BrowserMutation mutation)
    {
        if (disposed) return;
        if (mutation.Kind == "release")
        {
            customizedElements.Remove(mutation.NodeId);
            return;
        }
        if (mutation.Kind is not ("move" or "detach" or "attribute")) return;
        if (customizedElements.Count == 0 && customElementRegistry.Count == 0 && internalsByHost.Count == 0) return;
        var node = document.GetById(mutation.NodeId);
        if (node is null) return;
        // T2c: a form= attribute change re-homes form-associated
        // custom elements (the element itself and any descendants).
        if (mutation.Kind == "attribute" && string.Equals(mutation.Attribute, "form", StringComparison.OrdinalIgnoreCase))
        {
            ForEachInComposedTree(node, EvaluateFormAssociation);
            return;
        }
        if (mutation.Kind == "attribute") return;
        var oldParent = mutation.OldParentId is null ? null : document.GetById(mutation.OldParentId);
        var wasConnected = oldParent is not null && IsEffectivelyConnected(oldParent);
        var isConnected = IsEffectivelyConnected(node);
        if (mutation.Kind == "detach" && node.Parent is not null) return;
        if (wasConnected) ForEachInComposedTree(node, FireDisconnected);
        if (isConnected)
        {
            // An element can enter the connected tree carrying a
            // definition it was never upgraded with - the template
            // case: it sat in inert content while its definition
            // registered, unreachable by the define sweep and by
            // upgrade-on-wrap's inert guard. Upgrade such elements
            // now, on entry; UpgradeElement fires their connected
            // callback itself, so the pass below skips them.
            var upgradedOnEntry = new HashSet<string>();
            ForEachInComposedTree(node, n =>
            {
                var wasCustomized = customizedElements.ContainsKey(n.Id);
                MaybeUpgradeOnWrap(n);
                if (!wasCustomized && customizedElements.ContainsKey(n.Id)) upgradedOnEntry.Add(n.Id);
            });
            ForEachInComposedTree(node, n => { if (!upgradedOnEntry.Contains(n.Id)) FireConnected(n); });
            // T2c: moved subtrees re-home form-associated custom
            // elements (association fires on change, with null on
            // disassociation).
            ForEachInComposedTree(node, EvaluateFormAssociation);
        }
        else ForEachInComposedTree(node, EvaluateFormAssociation);
    }

    private IntPtr InterfaceHasInstance(IntPtr ctx, IntPtr thisObject, IntPtr[] args)
    {
        if (args.Length < 1 || !JSValueIsObject(ctx, args[0]))
            return JSValueMakeBoolean(ctx, false);
        if (!interfaceNames.TryGetValue(thisObject, out var name))
        {
            // A user constructor that inherited a platform
            // Symbol.hasInstance (class X extends HTMLElement):
            // fall back to the ordinary prototype-chain walk
            // (isPrototypeOf), without which every such
            // instanceof reads false. The walk runs in script:
            // the native prototype accessor is unreliable on
            // class-object wrappers in this build.
            if (ordinaryInstanceOfHelper == IntPtr.Zero) return JSValueMakeBoolean(ctx, false);
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.WriteIntPtr(buffer, 0, args[0]);
                Marshal.WriteIntPtr(buffer, IntPtr.Size, thisObject);
                var result = JSObjectCallAsFunction(ctx, ordinaryInstanceOfHelper, JSContextGetGlobalObject(ctx), 2, buffer, out _);
                return JSValueMakeBoolean(ctx, result != IntPtr.Zero && JSValueToBoolean(ctx, result));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        var obj = args[0];
        if (obj == JSContextGetGlobalObject(ctx))
            return JSValueMakeBoolean(ctx, name is "EventTarget" or "Window");
        // MSE / track / TimeRanges / MediaError / TrackEvent objects
        // (class instances and array-backed lists alike).
        try
        {
            if (MediaInstanceOf(obj, name)) return JSValueMakeBoolean(ctx, true);
        }
        catch (InvalidCastException) { }
        if (name == "Screen")
            return JSValueMakeBoolean(ctx, obj == screenObject);
        if (name == "NodeList")
        {
            if (JSValueToBoolean(ctx, GetNamedProp(ctx, obj, "__nctNodeList")))
                return JSValueMakeBoolean(ctx, true);
            NodeListTarget? listTarget = null;
            try { listTarget = NodeListTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, listTarget is not null);
        }
        if (name == "DOMTokenList")
        {
            ClassListTarget? tokenTarget = null;
            try { tokenTarget = ClassListTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, tokenTarget is not null);
        }
        MqlState? mql = null;
        try { mql = MqlOf(obj); } catch (InvalidCastException) { }
        if (mql is not null)
            return JSValueMakeBoolean(ctx, name is "MediaQueryList" or "EventTarget");
        if (name == "HTMLCollection")
        {
            LiveCollectionTarget? live = null;
            try { live = LiveTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, live is not null);
        }
        if (name == "HTMLAllCollection")
        {
            LiveCollectionTarget? live = null;
            try { live = LiveTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, live is not null && live.Kind == "all");
        }
        if (name == "NamedNodeMap")
        {
            NamedNodeMapTarget? mapTarget = null;
            try { mapTarget = NamedNodeMapTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, mapTarget is not null);
        }
        if (name == "DocumentType")
            return JSValueMakeBoolean(ctx, JSValueToBoolean(ctx, GetNamedProp(ctx, obj, "__nctDocumentType")));
        // S3: Attr instances carry an AttrState (not a node
        // Target): an attribute node is an Attr, a Node and an
        // EventTarget, and nothing else. SVGAnimatedString
        // objects carry their own state and answer only their
        // own name.
        if (name is "Attr" or "Node" or "EventTarget")
        {
            AttrState? attrState = null;
            try { attrState = AttrStateOf(obj); } catch (InvalidCastException) { }
            if (attrState is not null)
                return JSValueMakeBoolean(ctx, true);
            if (name == "Attr")
                return JSValueMakeBoolean(ctx, false);
            // Every IndexedDB wrapper is an EventTarget (their
            // classes parent on the migrated EventTarget class);
            // the IDB-name arms below answer the narrow query.
            if (name == "EventTarget")
            {
                try { return JSValueMakeBoolean(ctx, IdbTargetOf(ctx, obj) is not null); }
                catch (InvalidCastException) { }
            }
        }
        if (name == "SVGAnimatedString")
        {
            SvgAnimatedStringState? sasState = null;
            try { sasState = SvgAnimatedStringStateOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, sasState is not null);
        }
        // Web Animations wrappers carry their state in the private
        // data (AnimationTarget, JsEffectHolder, TimelineHolder),
        // answered here the way the Attr/SVG arms answer theirs.
        // Group/sequence effects answer their own constructors
        // (spec text; Chrome 158 ships neither); anything else in
        // a JsEffectHolder is a KeyframeEffect.
        if (name is "Animation" or "KeyframeEffect" or "GroupEffect" or "SequenceEffect" or "DocumentTimeline")
        {
            var priv = JSObjectGetPrivate(obj);
            object? waState = null;
            try { waState = priv == IntPtr.Zero || !IsLivePrivateData(obj, priv) ? null : GCHandle.FromIntPtr(priv).Target; }
            catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, waState switch
            {
                AnimationTarget => name == "Animation",
                JsEffectHolder h => name == (h.State.Kind switch
                {
                    "group" => "GroupEffect",
                    "sequence" => "SequenceEffect",
                    _ => "KeyframeEffect",
                }),
                TimelineHolder => name == "DocumentTimeline",
                _ => false,
            });
        }
        if (JSValueToBoolean(ctx, GetNamedProp(ctx, obj, "__nctDetachedDocument")))
            return JSValueMakeBoolean(ctx, name is "EventTarget" or "Node" or "Document");
        // Rule declaration objects carry a rule holder, not a
        // Target: they answer CSSStyleDeclaration here, before the
        // Target-based arms below (which they never reach).
        if (name == "CSSStyleDeclaration")
        {
            try { if (CssomRuleDeclarationHolderOf(obj) is not null) return JSValueMakeBoolean(ctx, true); }
            catch (InvalidCastException) { }
        }
        // Node wrappers carry a Target in their private data and
        // event objects an EventState; SafeTargetOf (not the blind
        // TargetOf: it AVs on stale private data, which no catch
        // can contain) validates the allocation record first, and
        // the EventState cast is attempted under a guard on a miss.
        Target? target = null;
        try { target = SafeTargetOf(obj); } catch (InvalidCastException) { }
        if (target is not null)
        {
            if (name == "CSSStyleDeclaration")
                return JSValueMakeBoolean(ctx,
                    (target.Bindings.styleWrappers.TryGetValue(target.Node.Id, out var styleObject) && styleObject == obj)
                    || target.Bindings.computedStyleObjects.Contains(obj));
            var node = target.Node;
            // Every membership population below is composed from
            // the S0 classification (Classify) -- the same fields
            // WrapElement and BrandTarget consult.
            var classification = target.Bindings.Classify(node);
            if (name == "HTMLUnknownElement")
                return JSValueMakeBoolean(ctx, target.Bindings.IsHtmlUnknownElement(node));
            if (TagInterfaces.TryGetValue(name, out var tagSet))
                return JSValueMakeBoolean(ctx, classification.IsElement && !classification.InSvgSubtree
                    && classification.Name is not null && tagSet.Contains(classification.Name));
            // S3: the Element / HTMLElement / DocumentFragment
            // arms compose the classification's pure populations
            // -- the same predicates the brands validate (X1-X3
            // resolve on the composition): fragments, template
            // contents and shadow roots are DocumentFragments,
            // not Elements; HTMLElement adds the namespace
            // condition its brand carries; the SVG arms serve
            // the S2b chain.
            return JSValueMakeBoolean(ctx, name switch
            {
                "EventTarget" or "Node" => true,
                "Document" => classification.IsDocument,
                "Element" => classification.IsPureElement,
                "HTMLElement" => classification.IsPureElement && !classification.InSvgSubtree
                    && classification.Namespace is null or "http://www.w3.org/1999/xhtml",
                "SVGElement" => classification.IsSvgElement,
                "SVGAElement" => classification.IsSvgElement
                    && classification.Name is not null
                    && classification.Name.Equals("a", StringComparison.OrdinalIgnoreCase),
                "SVGGraphicsElement" => classification.IsSvgGraphicsElement,
                "ShadowRoot" => classification.IsElement && classification.IsShadowRoot,
                "HTMLTemplateElement" => classification.IsTemplateElement,
                "DocumentFragment" => classification.IsFragment || classification.IsTemplateContent || classification.IsShadowRoot,
                "CharacterData" => classification.IsCharacterData,
                "Text" => classification.IsText,
                "Comment" => classification.IsComment,
                _ => false,
            });
        }
        if (name == "Storage")
            return JSValueMakeBoolean(ctx, StorageHolderOf(obj) is not null);
        if (name is "IDBFactory" or "IDBRequest" or "IDBOpenDBRequest" or "IDBDatabase" or "IDBTransaction" or "IDBObjectStore" or "IDBIndex" or "IDBKeyRange" or "IDBCursor" or "IDBCursorWithValue" or "IDBRecord")
        {
            IdbTarget? idb = null;
            try { idb = IdbTargetOf(ctx, obj); } catch (InvalidCastException) { }
            if (idb?.State is null)
                return JSValueMakeBoolean(ctx, name is "IDBFactory" && idb is not null);
            return JSValueMakeBoolean(ctx, name switch
            {
                "IDBRequest" => idb.State is IdbRequestState,
                "IDBOpenDBRequest" => idb.State is IdbRequestState { IsOpenRequest: true },
                "IDBDatabase" => idb.State is IdbConnectionState,
                "IDBTransaction" => idb.State is IdbTransactionState,
                "IDBObjectStore" => idb.State is IdbStoreState,
                "IDBIndex" => idb.State is IdbIndexState,
                "IDBCursor" => idb.State is IdbCursorState,
                "IDBCursorWithValue" => idb.State is IdbCursorState { WithValue: true },
                "IDBKeyRange" => idb.State is IdbKeyRangeState,
                "IDBRecord" => idb.State is IdbRecordView,
                _ => false,
            });
        }
        EventState? state = null;
        try { state = EventStateOf(obj); } catch (InvalidCastException) { }
        if (state is not null)
            return JSValueMakeBoolean(ctx, name switch
            {
                "Event" => true,
                "CustomEvent" => state.IsCustom,
                "PromiseRejectionEvent" => state.IsPromiseRejection,
                "UIEvent" => state.Kind is "UIEvent" or "MouseEvent" or "PointerEvent" or "KeyboardEvent" or "FocusEvent" or "WheelEvent" or "InputEvent" or "CompositionEvent",
                "MouseEvent" => state.Kind is "MouseEvent" or "PointerEvent" or "WheelEvent",
                "PointerEvent" => state.Kind == "PointerEvent",
                "KeyboardEvent" => state.Kind == "KeyboardEvent",
                "FocusEvent" => state.Kind == "FocusEvent",
                "WheelEvent" => state.Kind == "WheelEvent",
                "InputEvent" => state.Kind == "InputEvent",
                "CompositionEvent" => state.Kind == "CompositionEvent",
                "AnimationEvent" => state.Kind == "AnimationEvent",
                "MediaQueryListEvent" => state.Kind == "MediaQueryListEvent",
                "StorageEvent" => state.Kind == "StorageEvent",
                "MessageEvent" => state.Kind == "MessageEvent",
                "ErrorEvent" => state.Kind == "ErrorEvent",
                "IDBVersionChangeEvent" => state.Kind == "IDBVersionChangeEvent",
                _ => false
            });
        if (name is "DOMException" or "CustomElementRegistry")
        {
            // Plain-object interfaces whose instances are not node
            // wrappers: resolve by the ordinary prototype walk
            // (DOMException instances are built on
            // DOMException.prototype; the customElements object is
            // chained to CustomElementRegistry.prototype).
            if (ordinaryInstanceOfHelper == IntPtr.Zero) return JSValueMakeBoolean(ctx, false);
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.WriteIntPtr(buffer, 0, obj);
                Marshal.WriteIntPtr(buffer, IntPtr.Size, thisObject);
                var result = JSObjectCallAsFunction(ctx, ordinaryInstanceOfHelper, JSContextGetGlobalObject(ctx), 2, buffer, out _);
                return JSValueMakeBoolean(ctx, result != IntPtr.Zero && JSValueToBoolean(ctx, result));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        // Constructable stylesheets (section 266): brand by holder state.
        // The DOMException arm above resolves plain objects by prototype
        // walk; these arms resolve the class wrappers by their private
        // data, so instanceof keeps working through the adopted
        // prototypes (the walk alone would also pass, but the explicit
        // brand keeps forged receivers out, per the house discipline).
        if (name is "StyleSheet" or "CSSStyleSheet")
        {
            try { return JSValueMakeBoolean(ctx, CssomSheetOf(obj) is not null); }
            catch (InvalidCastException) { return JSValueMakeBoolean(ctx, false); }
        }
        if (name is "CSSRule" or "CSSStyleRule" or "CSSMediaRule" or "CSSSupportsRule" or "CSSFontFaceRule" or "CSSPageRule" or "CSSKeyframesRule" or "CSSKeyframeRule" or "CSSNamespaceRule"
            or "CSSImportRule" or "CSSContainerRule" or "CSSLayerBlockRule" or "CSSLayerStatementRule" or "CSSScopeRule" or "CSSCounterStyleRule" or "CSSConditionRule"
            or "CSSFontFeatureValuesRule")
        {
            CssomRuleHolder? ruleHolder;
            try { ruleHolder = CssomRuleHolderOf(obj); }
            catch (InvalidCastException) { return JSValueMakeBoolean(ctx, false); }
            if (ruleHolder is null) return JSValueMakeBoolean(ctx, false);
            if (name == "CSSRule") return JSValueMakeBoolean(ctx, true);
            // CSSConditionRule is the abstract grouping parent
            // (media, supports, container): no rule carries the
            // name directly.
            if (name == "CSSConditionRule")
                return JSValueMakeBoolean(ctx, ruleHolder.Rule.Kind is CssomRuleKind.Media or CssomRuleKind.Supports or CssomRuleKind.Container);
            return JSValueMakeBoolean(ctx, CssomRuleInterfaceName(ruleHolder.Rule.Kind) == name);
        }
        if (name == "CSSRuleList")
        {
            try { return JSValueMakeBoolean(ctx, CssomRuleListHolderOf(obj) is not null || CssomChildListHolderOf(obj) is not null); }
            catch (InvalidCastException) { return JSValueMakeBoolean(ctx, false); }
        }
        if (name == "StyleSheetList")
        {
            try { return JSValueMakeBoolean(ctx, CssomSheetListHolderOf(obj) is not null); }
            catch (InvalidCastException) { return JSValueMakeBoolean(ctx, false); }
        }
        if (name == "CSSFontFeatureValuesMap")
        {
            try { return JSValueMakeBoolean(ctx, CssomFontMapHolderOf(obj) is not null); }
            catch (InvalidCastException) { return JSValueMakeBoolean(ctx, false); }
        }
        if (name == "MediaList")
        {
            try { return JSValueMakeBoolean(ctx, CssomMediaListHolderOf(obj) is not null); }
            catch (InvalidCastException) { return JSValueMakeBoolean(ctx, false); }
        }
        // F4: Attr.prototype carries no private data (the class
        // prototype is a plain object), so no brand arm above
        // resolves it and the fallthrough below reads false --
        // but the adopted chain runs Attr.prototype through
        // Node.prototype, and the recorded attributes-are-nodes
        // subtest asserts Attr.prototype instanceof Node. The
        // answer is by identity against the adopted prototype
        // (a general walk would also flip Document.prototype and
        // other peer-less prototypes -- out of scope): Node and
        // EventTarget read true, Attr reads false, every other
        // name keeps the fallthrough.
        if (attrPrototype != IntPtr.Zero && obj == attrPrototype && name is "Attr" or "Node" or "EventTarget")
            return JSValueMakeBoolean(ctx, name is "Node" or "EventTarget");
        // T2c: ElementInternals wrappers carry an
        // ElementInternalsState (not a node Target), so the
        // generic Target arm misses them; resolve by the holder
        // state so instanceof keeps working through the adopted
        // prototype. The record check keeps a stale or recycled
        // slot from reading garbage (the prototype-receiver AV).
        if (name == "ElementInternals")
        {
            try
            {
                var priv = JSObjectGetPrivate(obj);
                if (priv != IntPtr.Zero && IsLivePrivateData(obj, priv))
                    return JSValueMakeBoolean(ctx, InternalsTargetOf(obj) is not null);
            }
            catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, false);
        }
        return JSValueMakeBoolean(ctx, false);
    }

    private static IntPtr GetEventDetail(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        return state is null || state.Detail == IntPtr.Zero ? JSValueMakeUndefined(ctx) : state.Detail;
    }

    private static IntPtr GetEventBubbles(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, EventStateOf(obj)?.Bubbles ?? false);
    }

    private static IntPtr GetEventCancelable(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, EventStateOf(obj)?.Cancelable ?? false);
    }

    private static IntPtr GetEventComposed(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, EventStateOf(obj)?.Composed ?? false);
    }

    /// <summary>Event.composedPath (shadow DOM): the path the event
    /// takes, innermost first. The walk follows parents and, for a
    /// composed event, hops from a shadow root to its host (the
    /// flat-tree crossing); a non-composed event's path stops at
    /// its shadow root. A path reaching the document ends with
    /// the window (the realm global, the defaultView identity).
    /// No retargeting adjustment is applied: dispatch never
    /// crosses trees here, so every listener sees the same
    /// target. Outside dispatch (phase 0, including before the
    /// first dispatch and after it completes) the answer is [].</summary>
    private static IntPtr CallComposedPath(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(thisObject);
        if (state?.TargetNode is null || state.Bindings is null || state.Phase is 0) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        var bindings = state.Bindings;
        var items = new List<IntPtr>();
        var node = state.TargetNode;
        while (node is not null)
        {
            items.Add(bindings.WrapNode(node));
            if (node.Parent is { } parent) { node = parent; continue; }
            if (state.Composed && bindings.DocOfNode(node).HostOf(node) is { } host) { node = host; continue; }
            break;
        }
        if (node is not null && node.Kind == BrowserNodeKind.Document)
            items.Add(JSContextGetGlobalObject(ctx));
        return bindings.MakeArray([.. items]);
    }

    private static IntPtr GetEventDefaultPrevented(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, EventStateOf(obj)?.Prevented ?? false);
    }

    private IntPtr PlatformDispatch(IntPtr ctx, string name, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        switch (name)
        {
            case "base64.atob": return Base64(ctx, args, decode: true, ref exception);
            case "base64.btoa": return Base64(ctx, args, decode: false, ref exception);
            case "perf.mark": return PerformanceMark(ctx, args, ref exception);
            case "perf.measure": return PerformanceMeasure(ctx, args, ref exception);
            case "perf.clearMarks": PerformanceClear(args, "mark"); return JSValueMakeUndefined(ctx);
            case "perf.clearMeasures": PerformanceClear(args, "measure"); return JSValueMakeUndefined(ctx);
            case "perf.getEntries": return PerformanceEntries(ctx, null, null);
            case "perf.getEntriesByType": return PerformanceEntries(ctx, args.Length > 0 ? ToManagedString(ctx, args[0]) : null, null);
            case "perf.getEntriesByName": return PerformanceEntries(ctx, args.Length > 1 ? ToManagedString(ctx, args[1]) : null, args.Length > 0 ? ToManagedString(ctx, args[0]) : null);
            case "crypto.getRandomValues": return CryptoGetRandomValues(ctx, args, ref exception);
            case "crypto.randomUUID": return CryptoRandomUuid(ctx);
            case "crypto.digest": return CryptoDigest(ctx, args, ref exception);
            default: return JSValueMakeUndefined(ctx);
        }
    }

    // atob/btoa follow the HTML forgiving-base64 rules: whitespace is
    // stripped, missing padding is supplied, and anything outside the
    // alphabet (or a code point above 255 for btoa) is an
    // InvalidCharacterError. Strings are byte strings: code point =
    // byte value.
    private IntPtr Base64(IntPtr ctx, IntPtr[] args, bool decode, ref IntPtr exception)
    {
        if (args.Length < 1) { exception = MakeNamedError("TypeError", (decode ? "atob" : "btoa") + " requires an argument."); return JSValueMakeUndefined(ctx); }
        var input = ToManagedString(ctx, args[0]);
        if (!decode)
        {
            var bytes = new byte[input.Length];
            for (int i = 0; i < input.Length; i++)
            {
                if (input[i] > 255) { exception = MakeNamedError("InvalidCharacterError", "The string to be encoded contains characters outside of the Latin1 range."); return JSValueMakeUndefined(ctx); }
                bytes[i] = (byte)input[i];
            }
            return MakeString(ctx, Convert.ToBase64String(bytes));
        }
        var stripped = new string(input.Where(c => c is not (' ' or '\t' or '\n' or '\f' or '\r')).ToArray());
        if (stripped.Length % 4 == 1) { exception = MakeNamedError("InvalidCharacterError", "The string to be decoded is not correctly encoded."); return JSValueMakeUndefined(ctx); }
        var body = stripped.TrimEnd('=');
        if (stripped.Length - body.Length > 2 || body.Contains('='))
        { exception = MakeNamedError("InvalidCharacterError", "The string to be decoded is not correctly encoded."); return JSValueMakeUndefined(ctx); }
        var padded = body + new string('=', (4 - body.Length % 4) % 4);
        byte[] decoded;
        try { decoded = Convert.FromBase64String(padded); }
        catch (FormatException) { exception = MakeNamedError("InvalidCharacterError", "The string to be decoded is not correctly encoded."); return JSValueMakeUndefined(ctx); }
        var chars = new ushort[decoded.Length];
        for (int i = 0; i < decoded.Length; i++) chars[i] = decoded[i];
        var jsString = JSStringCreateWithCharacters(chars, (nuint)chars.Length);
        var result = JSValueMakeString(ctx, jsString);
        JSStringRelease(jsString);
        return result;
    }

    

    private void RunScript(string source)
    {
        var script = JSStringCreateWithUTF8CString(source);
        try { JSEvaluateScript(context, script, IntPtr.Zero, IntPtr.Zero, 1, out _); }
        finally { JSStringRelease(script); }
    }

    /// <summary>The class's own prototype object (the instance
    /// prototype a JSObjectMake call links to), read off a
    /// throwaway instance.</summary>
    private IntPtr ClassProtoOf(IntPtr cls)
    {
        var tmp = JSObjectMake(context, cls, IntPtr.Zero);
        return tmp == IntPtr.Zero ? IntPtr.Zero : JSObjectGetPrototype(context, tmp);
    }

    // Workstream C — intrinsic host promises. Web IDL requires a
    // browser-created promise to be the realm's intrinsic %Promise%,
    // so host code must never construct one through the current
    // global Promise (page-replaceable), its statics (page-patchable)
    // or the current prototype. The pinned JSC build exposes the
    // native capability directly in the plain-C API:
    // JSObjectMakeDeferredPromise (JSObjectRef.h:490, exported by
    // the production DLL) creates a genuine native JSPromise of the
    // realm and hands back its resolving functions — the
    // executor-captured settlement pattern fetch already used, with
    // no constructor capture to protect, leak or go stale, and no
    // shim addition. Every host promise in this file is created
    // here (fetch, Response.json/text, crypto.subtle.digest, Blob
    // via ResolvedPromise/RejectedPromise).
    private static IntPtr SettledNativePromise(IntPtr ctx, IntPtr value, bool reject)
    {
        var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var rejectFn, out var exception);
        if (exception != IntPtr.Zero || promise == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var settle = reject ? rejectFn : resolve;
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, value);
            JSObjectCallAsFunction(ctx, settle, JSValueMakeUndefined(ctx), 1, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
        return promise;
    }

    private IntPtr ResolvedPromise(IntPtr ctx, IntPtr value) => SettledNativePromise(ctx, value, reject: false);

    private IntPtr RejectedPromise(IntPtr ctx, IntPtr value) => SettledNativePromise(ctx, value, reject: true);
}
