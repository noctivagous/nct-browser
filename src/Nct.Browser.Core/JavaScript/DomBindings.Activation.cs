using System.Runtime.InteropServices;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

internal partial class DomBindings
{
    // ---- click activation behavior (F2) --------------------------------
    // WHATWG DOM dispatch (steps 5-12) + HTML activation: an
    // is-activation event (click whose event interface is
    // MouseEvent or a subclass) selects an activation target --
    // the dispatch target itself when it has activation behavior,
    // else the nearest ancestor with one when the event bubbles --
    // runs its legacy-pre-activation behavior before listeners,
    // then its activation (or legacy-canceled) behavior after,
    // per the event-dispatch fixtures (single-activation-behavior,
    // click, detached-input-and-change).
    //
    // Selection is target-first, nearest-wins: only the target's
    // subtree can activate, so a nested form/input never fires its
    // ancestors' handlers. The label forwards as its activation
    // behavior (skipped for interactive targets and when the
    // event was canceled); checkbox/radio pre-toggle runs for
    // every click dispatch (connected or not, disabled or not),
    // while the input/change pair, submit, reset and toggle
    // require a connected target. Submit/reset dispatches do not
    // bubble (the activation default action, matching the
    // form.reset() precedent); navigation beyond fragments is
    // still the unbuilt pilot, so only same-document fragments
    // navigate (via hashchange).

    /// <summary>True when this dispatch can activate: a click whose
    /// event interface is MouseEvent or a subclass. Plain
    /// Event("click") never activates (event-dispatch-click:
    /// "basic with wrong event class").</summary>
    private static bool IsActivationEvent(EventState state) =>
        state.Type == "click" && state.Kind is "MouseEvent" or "PointerEvent" or "WheelEvent";

    /// <summary>Host-driven dispatches (bridge taps, keyboard
    /// control events) own activation in the view, so the
    /// engine-side behavior stays out of their dynamic extent.</summary>
    internal int HostDispatchDepth;

    /// <summary>Selects the activation target for a click dispatch:
    /// the target when it has activation behavior, else the
    /// nearest ancestor with one when the event bubbles (the
    /// bubbles gate is what "look at parents only when event
    /// bubbles" pins).</summary>
    private static BrowserDocument.Node? SelectActivationTarget(DomBindings bindings, EventState state, List<BrowserDocument.Node> path)
    {
        if (bindings.HostDispatchDepth > 0 || !IsActivationEvent(state) || path.Count == 0) return null;
        if (HasActivationBehavior(path[0])) return path[0];
        if (!state.Bubbles) return null;
        for (var i = 1; i < path.Count; i++)
            if (HasActivationBehavior(path[i])) return path[i];
        return null;
    }

    /// <summary>Whether a node carries click activation behavior.
    /// Disabled elements still select (they block ancestors --
    // "disabled checkbox still has activation behavior"); the
    /// behaviors themselves apply the disabled/type checks.</summary>
    private static bool HasActivationBehavior(BrowserDocument.Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } name) return false;
        if (name.Equals("input", StringComparison.OrdinalIgnoreCase))
        {
            var type = node.GetAttribute("type") ?? "text";
            return type.Equals("checkbox", StringComparison.OrdinalIgnoreCase)
                || type.Equals("radio", StringComparison.OrdinalIgnoreCase)
                || type.Equals("submit", StringComparison.OrdinalIgnoreCase)
                || type.Equals("image", StringComparison.OrdinalIgnoreCase)
                || type.Equals("reset", StringComparison.OrdinalIgnoreCase);
        }
        if (name.Equals("button", StringComparison.OrdinalIgnoreCase))
        {
            var type = node.GetAttribute("type") ?? "submit";
            return type.Equals("submit", StringComparison.OrdinalIgnoreCase)
                || type.Equals("reset", StringComparison.OrdinalIgnoreCase);
        }
        if (name.Equals("summary", StringComparison.OrdinalIgnoreCase))
            return node.Parent is { } parent && parent.Name is { } pname && pname.Equals("details", StringComparison.OrdinalIgnoreCase);
        if (name.Equals("label", StringComparison.OrdinalIgnoreCase)) return true;
        if (name is "a" or "area")
            return node.GetAttribute("href") is not null;
        return false;
    }

    /// <summary>Legacy-pre-activation: checkbox/radio toggle before
    /// any listener runs, so onclick observes the new checkedness.
    /// Unconditional (connected or not, disabled or not).</summary>
    private void RunLegacyPreActivation(BrowserDocument.Node node)
    {
        if (!IsCheckable(node)) return;
        ToggleChecked(node);
    }

    /// <summary>Legacy-canceled-activation: a canceled click reverts
    /// the pre-toggle (checkbox/radio, group mates included).</summary>
    private void RunLegacyCanceledActivation(BrowserDocument.Node node, bool wasChecked, List<(BrowserDocument.Node Mate, bool Was)> groupBefore)
    {
        if (!IsCheckable(node)) return;
        SetChecked(node, wasChecked);
        foreach (var (mate, was) in groupBefore) SetChecked(mate, was);
    }

    private static bool IsCheckable(BrowserDocument.Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } name
            || !name.Equals("input", StringComparison.OrdinalIgnoreCase)) return false;
        var type = node.GetAttribute("type") ?? "text";
        return type.Equals("checkbox", StringComparison.OrdinalIgnoreCase)
            || type.Equals("radio", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCheckbox(BrowserDocument.Node node) =>
        node.GetAttribute("type") is { } t && t.Equals("checkbox", StringComparison.OrdinalIgnoreCase);

    /// <summary>Engine-side live checkedness for controls with no
    /// materialized bridge state yet (a boundary script runs before
    /// any layout, so StateForWriting finds nothing): without it
    /// the checked attribute would have to double as live state
    /// and reset could no longer restore the default. Each entry
    /// carries a sequence so the view can supersede older
    /// same-group radio pendings at materialization. The view pulls
    /// entries through TakePendingChecked when the state is created
    /// (and peeks for the :checked snapshot); bridgeless runs read
    /// them here directly.</summary>
    private readonly Dictionary<string, (bool On, long Seq)> liveChecked = new(StringComparer.Ordinal);
    private long checkedSeq;

    /// <summary>Reads live checkedness: bridge facet, then the
    /// engine-side live map, then the checked attribute.</summary>
    private bool GetChecked(BrowserDocument.Node node)
    {
        var key = ControlKeyOfNode(node);
        if (controls?.GetControlChecked(key) is { } facet) return facet;
        if (liveChecked.TryGetValue(key, out var live)) return live.On;
        return node.GetAttribute("checked") is not null;
    }

    /// <summary>Reads an aside entry without consuming it, for the
    /// view's :checked snapshot.</summary>
    internal (bool On, long Seq)? PeekPendingChecked(string key) =>
        liveChecked.TryGetValue(key, out var live) ? live : null;

    /// <summary>Removes and returns an aside entry: the view calls
    /// this once when a control state materializes, so script-set
    /// liveness predating layout survives creation from the
    /// (default) attributes.</summary>
    internal (bool On, long Seq)? TakePendingChecked(string key)
    {
        if (!liveChecked.TryGetValue(key, out var live)) return null;
        liveChecked.Remove(key);
        return live;
    }

    /// <summary>Drops an aside entry only when it is older than the
    /// given sequence: a materializing radio supersedes older
    /// same-group pendings, while a newer one still wins later.</summary>
    internal void ClearPendingCheckedOlderThan(string key, long seq)
    {
        if (liveChecked.TryGetValue(key, out var live) && live.Seq < seq) liveChecked.Remove(key);
    }

    /// <summary>Engine-side live values for controls with no
    /// materialized bridge state yet (F3: detached inputs -- the
    /// view's StateForWriting only finds in-document nodes, so a
    /// script-set value on a detached input would silently drop).
    /// Mirrors liveChecked: the bridge facet wins, then the aside
    /// value, then the value attribute (the default).</summary>
    private readonly Dictionary<string, string> liveValues = new(StringComparer.Ordinal);

    private string GetLiveValue(BrowserDocument.Node node)
    {
        var key = ControlKeyOfNode(node);
        if (IsFileInput(node))
        {
            // The view derives the file display from its own
            // picked filename (script values never land there),
            // so a non-empty bridge facet -- a real pick -- wins;
            // otherwise the engine-side selection or set value.
            if (controls?.GetControlValue(key) is { } picked && picked.Length > 0) return picked;
            if (inputFiles.TryGetValue(key, out var chosen) && chosen.Count > 0
                && !string.IsNullOrEmpty(chosen[0].Name)) return FakePathOf(chosen[0].Name);
            if (liveValues.TryGetValue(key, out var set)) return set;
            return node.GetAttribute("value") ?? "";
        }
        if (controls?.GetControlValue(key) is { } facet) return facet;
        if (liveValues.TryGetValue(key, out var live)) return live;
        return node.GetAttribute("value") ?? "";
    }

    private void SetLiveValue(BrowserDocument.Node node, string text)
    {
        var key = ControlKeyOfNode(node);
        if (IsFileInput(node)) { liveValues[key] = text; return; }
        if (controls is null) { liveValues[key] = text; return; }
        controls.SetControlValue(key, text);
        if (controls.GetControlValue(key) is null) liveValues[key] = text;
        else liveValues.Remove(key);
    }

    /// <summary>Removes and returns an aside value: the view calls
    /// this once when a text-entry control state materializes, so
    /// script-set values predating layout survive creation from
    /// the (default) attribute.</summary>
    internal string? TakePendingValue(string key)
    {
        if (!liveValues.TryGetValue(key, out var live)) return null;
        liveValues.Remove(key);
        return live;
    }

    /// <summary>Whether the input strips newlines from its value
    /// (F3: the value sanitization algorithm for hidden, text,
    /// search, telephone, URL, and password -- missing type is
    /// text).</summary>
    private static bool IsNewlineStrippingInput(BrowserDocument.Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } tag
            || !tag.Equals("input", StringComparison.OrdinalIgnoreCase)) return false;
        return (node.GetAttribute("type") ?? "text").ToLowerInvariant() switch
        {
            "hidden" or "text" or "search" or "tel" or "url" or "password" => true,
            _ => false,
        };
    }

    /// <summary>Last click coordinates per image-button submitter
    /// (F3: FormData(form, imageButton) appends name.x/name.y --
    /// zeros for .click() or an unactivated submitter, the
    /// dispatched clientX/clientY otherwise). Persistent per node
    /// (overwritten per activation), like the spec's selected
    /// coordinates.</summary>
    private readonly Dictionary<string, (int X, int Y)> submitterCoords = new(StringComparer.Ordinal);

    /// <summary>Records the click point when an image button
    /// activates, for a later FormData construction.</summary>
    internal void NoteImageClickCoords(BrowserDocument.Node node, double clientX, double clientY)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } name
            || !name.Equals("input", StringComparison.OrdinalIgnoreCase)) return;
        if (node.GetAttribute("type") is not { } type
            || !type.Equals("image", StringComparison.OrdinalIgnoreCase)) return;
        submitterCoords[ControlKeyOfNode(node)] = ((int)clientX, (int)clientY);
    }

    /// <summary>Whether the node is a checkbox/radio input: the
    /// view materializes control state for such nodes on script
    /// write (StateForWriting) and layout reuses the state, so a
    /// bridged set must ride the bridge even before first layout
    /// -- otherwise layout would create the state from the
    /// (default) attribute and strand the script-set value aside.</summary>
    private static bool IsCheckableControl(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } tag
        && tag.Equals("input", StringComparison.OrdinalIgnoreCase)
        && (node.GetAttribute("type") ?? "text") is { } type
        && (type.Equals("checkbox", StringComparison.OrdinalIgnoreCase)
            || type.Equals("radio", StringComparison.OrdinalIgnoreCase));

    private void SetChecked(BrowserDocument.Node node, bool on)
    {
        // F2: mirror the checked IDL setter -- the attribute (the
        // default) is never the live store. A bridged set rides
        // the bridge, which materializes on demand; the aside map
        // covers only bridgeless runs and writes the bridge drops
        // (scoped keys it does not track), verified by re-read.
        var key = ControlKeyOfNode(node);
        if (controls is null) { liveChecked[key] = (on, ++checkedSeq); return; }
        if (controls.GetControlChecked(key) is not null || IsCheckableControl(node))
        {
            controls.SetControlChecked(key, on);
            if (controls.GetControlChecked(key) is null) liveChecked[key] = (on, ++checkedSeq);
            else liveChecked.Remove(key);
            return;
        }
        liveChecked[key] = (on, ++checkedSeq);
    }

    private void ToggleChecked(BrowserDocument.Node node)
    {
        if (IsCheckbox(node)) SetChecked(node, !GetChecked(node));
        else if (!GetChecked(node))
        {
            // Radio: checking unchecks the same-name group mates.
            foreach (var mate in RadioGroup(node)) SetChecked(mate, false);
            SetChecked(node, true);
        }
    }

    /// <summary>Same-name, same-tree, same-form-owner radios.</summary>
    private List<BrowserDocument.Node> RadioGroup(BrowserDocument.Node node)
    {
        var result = new List<BrowserDocument.Node>();
        var name = node.GetAttribute("name");
        var doc = DocOfNode(node);
        var scope = node;
        while (scope.Parent is not null) scope = scope.Parent;
        var owner = FormOwner(node);
        foreach (var candidate in doc.Descendants(scope))
        {
            if (ReferenceEquals(candidate, node) || !IsCheckable(candidate) || IsCheckbox(candidate)) continue;
            if (!string.Equals(candidate.GetAttribute("name"), name, StringComparison.Ordinal)) continue;
            if (!ReferenceEquals(FormOwner(candidate), owner)) continue;
            result.Add(candidate);
        }
        return result;
    }

    private static BrowserDocument.Node? FormOwner(BrowserDocument.Node node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
            if (current.Kind == BrowserNodeKind.Element && current.Name is { } name
                && name.Equals("form", StringComparison.OrdinalIgnoreCase))
                return current;
        return null;
    }

    // control.form: the form= attribute's form when it resolves
    // in the node's own document, else the nearest ancestor
    // form, else null (G6: a fragment parse leaves the control
    // outside the form, and the IDL reads null, not undefined).
    // The submission/radio paths keep their ancestry-only
    // FormOwner; this is the IDL's attribute-aware rule.
    private BrowserDocument.Node? ControlFormOwner(BrowserDocument.Node node)
    {
        var ownerAttr = node.GetAttribute("form");
        if (!string.IsNullOrEmpty(ownerAttr))
        {
            var document = DocOfNode(node);
            foreach (var candidate in document.Descendants(document.DocumentNode))
                if (candidate.Kind == BrowserNodeKind.Element && candidate.Name is { } tag
                    && tag.Equals("form", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(candidate.GetAttribute("id"), ownerAttr, StringComparison.Ordinal))
                    return candidate;
            return null;
        }
        return FormOwner(node);
    }

    private static IntPtr GetControlForm(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var owner = target.Bindings.ControlFormOwner(target.Node);
        return owner is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(owner);
    }

    private static bool IsDisabled(BrowserDocument.Node node) =>
        node.GetAttribute("disabled") is not null;

    private static bool IsConnectedInclusive(DomBindings bindings, BrowserDocument.Node node)
    {
        var doc = bindings.DocOfNode(node);
        var current = node;
        while (true)
        {
            while (current.Parent is not null) current = current.Parent;
            if (ReferenceEquals(current, doc.DocumentNode)) return true;
            if (doc.HostOf(current) is not { } host) return false;
            current = host;
        }
    }

    /// <summary>The activation behavior (post-dispatch, uncanceled):
    /// checkbox/radio input+change, submit/reset, summary toggle,
    /// label forwarding, anchor fragment following.</summary>
    private void RunActivationBehavior(BrowserDocument.Node node, BrowserDocument.Node eventTarget)
    {
        var name = node.Name ?? "";
        if (IsCheckable(node))
        {
            if (!IsConnectedInclusive(this, node)) return;
            FireSimpleEvent(node, "input", bubbles: true, cancelable: false);
            FireSimpleEvent(node, "change", bubbles: true, cancelable: false);
            return;
        }
        if (name.Equals("input", StringComparison.OrdinalIgnoreCase) || name.Equals("button", StringComparison.OrdinalIgnoreCase))
        {
            var type = node.GetAttribute("type") ?? (name.Equals("button", StringComparison.OrdinalIgnoreCase) ? "submit" : "text");
            if (type.Equals("reset", StringComparison.OrdinalIgnoreCase)) { ActivateReset(node); return; }
            if (type.Equals("submit", StringComparison.OrdinalIgnoreCase) || type.Equals("image", StringComparison.OrdinalIgnoreCase)) { ActivateSubmit(node); return; }
            return;
        }
        if (name.Equals("summary", StringComparison.OrdinalIgnoreCase)) { ActivateSummary(node); return; }
        if (name.Equals("label", StringComparison.OrdinalIgnoreCase)) { ActivateLabel(node, eventTarget); return; }
        if (name is "a" or "area") { ActivateAnchor(node); return; }
    }

    private void ActivateSubmit(BrowserDocument.Node node)
    {
        if (IsDisabled(node)) return;
        var type = node.GetAttribute("type") ?? "submit";
        if (!type.Equals("submit", StringComparison.OrdinalIgnoreCase) && !type.Equals("image", StringComparison.OrdinalIgnoreCase)) return;
        if (FormOwner(node) is not { } form || !IsConnectedInclusive(this, form)) return;
        var state = new EventState { Type = "submit", TargetNode = form, Bindings = this, Bubbles = false, Cancelable = true };
        if (DispatchEventObject(state, WrapEventState(state), honorBubbles: true))
            return;
        // No navigation pilot: a non-canceled submit has nowhere to go.
    }

    private void ActivateReset(BrowserDocument.Node node)
    {
        if (IsDisabled(node)) return;
        var type = node.GetAttribute("type") ?? "submit";
        if (!type.Equals("reset", StringComparison.OrdinalIgnoreCase)) return;
        if (FormOwner(node) is not { } form || !IsConnectedInclusive(this, form)) return;
        var state = new EventState { Type = "reset", TargetNode = form, Bindings = this, Bubbles = false, Cancelable = true };
        if (DispatchEventObject(state, WrapEventState(state), honorBubbles: true)) return;
        foreach (var control in FormControlsOf(this, form)) ResetControl(this, control);
        FireFormReset(form);
    }

    private void ActivateSummary(BrowserDocument.Node node)
    {
        if (node.Parent is not { } details || !IsConnectedInclusive(this, node)) return;
        var doc = DocOfNode(node);
        if (details.GetAttribute("open") is not null) doc.RemoveAttribute(details, "open");
        else doc.SetAttribute(details, "open", "");
        FireSimpleEvent(details, "toggle", bubbles: false, cancelable: false);
    }

    private void ActivateLabel(BrowserDocument.Node node, BrowserDocument.Node eventTarget)
    {
        if (IsInteractive(eventTarget)) return;
        if (LabeledControl(node) is not { } control) return;
        DispatchEvent(control, "click", composed: true);
    }

    /// <summary>Interactive content: activation events targeted here
    /// never forward through an ancestor label.</summary>
    private static bool IsInteractive(BrowserDocument.Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } name) return false;
        if (name.Equals("button", StringComparison.OrdinalIgnoreCase)
            || name.Equals("select", StringComparison.OrdinalIgnoreCase)
            || name.Equals("textarea", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("input", StringComparison.OrdinalIgnoreCase))
            return !(node.GetAttribute("type") is { } t && t.Equals("hidden", StringComparison.OrdinalIgnoreCase));
        if (name is "a" or "area") return node.GetAttribute("href") is not null;
        return false;
    }

    private BrowserDocument.Node? LabeledControl(BrowserDocument.Node label)
    {
        var doc = DocOfNode(label);
        var root = label;
        while (root.Parent is not null) root = root.Parent;
        if (label.GetAttribute("for") is { Length: > 0 } id)
        {
            var named = doc.Descendants(root).FirstOrDefault(n => IsLabelable(n) && string.Equals(n.GetAttribute("id"), id, StringComparison.Ordinal));
            if (named is not null) return named;
        }
        return doc.Descendants(label).FirstOrDefault(IsLabelable);
    }

    private static bool IsLabelable(BrowserDocument.Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } name) return false;
        if (name.Equals("button", StringComparison.OrdinalIgnoreCase)
            || name.Equals("select", StringComparison.OrdinalIgnoreCase)
            || name.Equals("textarea", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("input", StringComparison.OrdinalIgnoreCase))
            return !(node.GetAttribute("type") is { } t && t.Equals("hidden", StringComparison.OrdinalIgnoreCase));
        return false;
    }

    private void ActivateAnchor(BrowserDocument.Node node)
    {
        // F2: without a document URL (a LoadBytes/blob context)
        // relative resolution retries against about:blank -- the
        // same fallback document.URL itself uses -- instead of
        // dropping the fragment. A base element still governs
        // through AnchorUrl whenever it resolves.
        var url = AnchorUrl(new Target(this, node));
        if (url is null)
        {
            if (node.GetAttribute("href") is not { } raw) return;
            url = UrlState.TryParse(raw, "about:blank");
            if (url is null) return;
        }
        if (url.Scheme is "javascript") return;
        var documentUrl = BaseUrlString(new Target(this, node)) ?? "about:blank";
        // Same-document fragment: the only navigation the pilot
        // performs (hashchange with old/new URLs).
        var basePart = StripFragment(documentUrl);
        var newPart = StripFragment(url.Href);
        if (!string.Equals(basePart, newPart, StringComparison.Ordinal)) return;
        if (string.Equals(documentUrl, url.Href, StringComparison.Ordinal)) return;
        DispatchHashChangeEvent(documentUrl, url.Href);
    }

    private static string StripFragment(string href)
    {
        var hash = href.IndexOf('#');
        return hash < 0 ? href : href[..hash];
    }

    private IntPtr WrapEventState(EventState state)
    {
        var handle = GCHandle.Alloc(state);
        return JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
    }

    /// <summary>Fires a simple internal event honoring its flags.</summary>
    private bool FireSimpleEvent(BrowserDocument.Node target, string type, bool bubbles, bool cancelable)
    {
        var state = new EventState { Type = type, TargetNode = target, Bindings = this, Bubbles = bubbles, Cancelable = cancelable };
        return DispatchEventObject(state, WrapEventState(state), honorBubbles: true);
    }
}
