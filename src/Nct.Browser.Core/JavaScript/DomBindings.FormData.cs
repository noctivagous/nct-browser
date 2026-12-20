using System.Runtime.InteropServices;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    // ---- FormData construction (F3) --------------------------------
    //
    // new FormData(form?, submitter?) plus the entry iteration the
    // WPT formdata files need. Construction walks the form's
    // descendants in tree order (form-associated outsiders are
    // NOT included -- the submitter test pins this), skipping
    // buttons (except the submitter), datalist descendants,
    // disabled controls, and nameless controls. An outside
    // submitter is processed first; an inside one at its tree
    // position. Image submitters contribute name.x/name.y from
    // the last activation click (zeros when never activated).
    // Entry names and values are scalar-value strings (lone
    // surrogates become U+FFFD at construction, which the
    // constructor-formelement surrogate pin requires).

    /// <summary>Lone surrogates cannot survive byte encoding, so
    /// entry names and values normalize them to U+FFFD when the
    /// form data set is constructed (scalar value strings).</summary>
    private static string ToScalarValueString(string value)
    {
        if (value.AsSpan().IndexOfAnyInRange('\ud800', '\udfff') < 0) return value;
        var out_ = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) { out_.Append(c); out_.Append(value[++i]); }
                else out_.Append('\ufffd');
            }
            else if (char.IsLowSurrogate(c)) out_.Append('\ufffd');
            else out_.Append(c);
        }
        return out_.ToString();
    }

    /// <summary>Whether the node is a submit button for the
    /// FormData constructor: an input submitter, or a button
    /// whose type is submit (missing and invalid types submit).
    /// (The Element.cs IsSubmitButton covers button command
    /// modes; the constructor needs the plain type rule.)</summary>
    private static bool IsFormSubmitter(BrowserDocument.Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } name) return false;
        if (name.Equals("input", StringComparison.OrdinalIgnoreCase))
        {
            var type = node.GetAttribute("type") ?? "text";
            return type.Equals("submit", StringComparison.OrdinalIgnoreCase)
                || type.Equals("image", StringComparison.OrdinalIgnoreCase);
        }
        if (name.Equals("button", StringComparison.OrdinalIgnoreCase))
        {
            var type = node.GetAttribute("type") ?? "submit";
            return !type.Equals("button", StringComparison.OrdinalIgnoreCase)
                && !type.Equals("reset", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private static bool IsFormButton(BrowserDocument.Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } name) return false;
        if (name.Equals("button", StringComparison.OrdinalIgnoreCase)) return true;
        if (!name.Equals("input", StringComparison.OrdinalIgnoreCase)) return false;
        var type = node.GetAttribute("type") ?? "text";
        return type.Equals("submit", StringComparison.OrdinalIgnoreCase)
            || type.Equals("image", StringComparison.OrdinalIgnoreCase)
            || type.Equals("button", StringComparison.OrdinalIgnoreCase)
            || type.Equals("reset", StringComparison.OrdinalIgnoreCase);
    }

    private static bool InsideDatalist(BrowserDocument.Node node)
    {
        for (var p = node.Parent; p is not null; p = p.Parent)
            if (p.Kind == BrowserNodeKind.Element && p.Name is { } name
                && name.Equals("datalist", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool HasDisabled(BrowserDocument.Node node) =>
        node.GetAttribute("disabled") is not null || ControlDisablement.IsDisabled(node);

    /// <summary>The form owning a control: the nearest ancestor
    /// form, or the form whose id the form= attribute names.</summary>
    private BrowserDocument.Node? FormOwnerOf(BrowserDocument.Node node, BrowserDocument.Node form)
    {
        var ownerAttr = node.GetAttribute("form");
        if (!string.IsNullOrEmpty(ownerAttr))
        {
            var document = DocOfNode(node);
            foreach (var candidate in document.Descendants(document.DocumentNode))
                if (candidate.Kind == BrowserNodeKind.Element && candidate.Name is { } name
                    && name.Equals("form", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(candidate.GetAttribute("id"), ownerAttr, StringComparison.Ordinal))
                    return candidate;
            return null;
        }
        for (var p = node.Parent; p is not null; p = p.Parent)
            if (p.Kind == BrowserNodeKind.Element && p.Name is { } name
                && name.Equals("form", StringComparison.OrdinalIgnoreCase)) return p;
        return null;
    }

    private static bool IsDescendantOf(BrowserDocument.Node form, BrowserDocument.Node node)
    {
        for (var p = node.Parent; p is not null; p = p.Parent)
            if (ReferenceEquals(p, form)) return true;
        return false;
    }

    private void AppendTextEntry(FormDataState fd, string name, string value) =>
        fd.Entries.Add(new FormDataEntry { Name = ToScalarValueString(name), Text = ToScalarValueString(value) });

    private void AppendFileEntry(FormDataState fd, string name, BlobState blob, string fileName)
    {
        blob.Name = fileName;
        fd.Entries.Add(new FormDataEntry { Name = ToScalarValueString(name), Blob = blob, FileName = fileName });
    }

    private string TextAreaLiveValue(BrowserDocument.Node node)
    {
        var key = ControlKeyOfNode(node);
        if (controls?.GetControlValue(key) is { } facet) return facet;
        if (liveValues.TryGetValue(key, out var live)) return live;
        return TextContentOf(DocOfNode(node), node);
    }

    /// <summary>Appends one control's entries (the field half of
    /// constructing the form data set). Buttons never reach here
    /// -- the caller skips them unless they are the submitter.</summary>
    private void AppendFieldEntry(FormDataState fd, BrowserDocument.Node node, string name)
    {
        var tag = node.Name ?? "";
        if (tag.Equals("select", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var option in SelectedOptions(node))
                AppendTextEntry(fd, name, option.GetAttribute("value") ?? TextContentOf(DocOfNode(node), option));
            return;
        }
        if (tag.Equals("input", StringComparison.OrdinalIgnoreCase))
        {
            var type = (node.GetAttribute("type") ?? "text").ToLowerInvariant();
            if (type is "checkbox" or "radio")
            {
                if (GetChecked(node))
                    AppendTextEntry(fd, name, node.GetAttribute("value") ?? "on");
                return;
            }
            if (type == "file")
            {
                var key = ControlKeyOfNode(node);
                if (inputFiles.TryGetValue(key, out var chosen) && chosen.Count > 0)
                {
                    foreach (var file in chosen)
                        AppendFileEntry(fd, name, new BlobState { Data = file.Data, Type = file.Type }, file.Name ?? "blob");
                }
                else AppendFileEntry(fd, name, new BlobState { Data = [], Type = "application/octet-stream" }, "");
                return;
            }
            AppendTextEntry(fd, name, GetLiveValue(node));
            MaybeAppendDirname(fd, node);
            return;
        }
        if (tag.Equals("textarea", StringComparison.OrdinalIgnoreCase))
        {
            AppendTextEntry(fd, name, TextAreaLiveValue(node));
            MaybeAppendDirname(fd, node);
            return;
        }
    }

    /// <summary>The selected options: the bridge's live index when
    /// the view tracks one, else the selected attributes. Disabled
    /// options never submit; a single-select contributes at most
    /// the first eligible option.</summary>
    private List<BrowserDocument.Node> SelectedOptions(BrowserDocument.Node select)
    {
        var document = DocOfNode(select);
        var options = document.Descendants(select)
            .Where(n => n.Kind == BrowserNodeKind.Element && n.Name is { } name
                && name.Equals("option", StringComparison.OrdinalIgnoreCase)).ToList();
        List<BrowserDocument.Node> picked;
        if (controls?.GetControlSelectedIndex(ControlKeyOfNode(select)) is { } index
            && index >= 0 && index < options.Count) picked = [options[index]];
        else picked = options.Where(o => o.GetAttribute("selected") is not null).ToList();
        picked = picked.Where(o => !IsOptionDisabled(o)).ToList();
        if (select.GetAttribute("multiple") is null && picked.Count > 1) picked = picked.Take(1).ToList();
        return picked;
    }

    private static bool IsOptionDisabled(BrowserDocument.Node option)
    {
        if (option.GetAttribute("disabled") is not null) return true;
        for (var p = option.Parent; p is not null; p = p.Parent)
        {
            if (p.Kind != BrowserNodeKind.Element || p.Name is not { } name) continue;
            if (name.Equals("optgroup", StringComparison.OrdinalIgnoreCase)
                && p.GetAttribute("disabled") is not null) return true;
            if (name.Equals("select", StringComparison.OrdinalIgnoreCase)) break;
        }
        return false;
    }

    private void MaybeAppendDirname(FormDataState fd, BrowserDocument.Node node)
    {
        if (node.GetAttribute("dirname") is not { } dirname || dirname.Length == 0) return;
        AppendTextEntry(fd, dirname, node.GetAttribute("dir") ?? "ltr");
    }

    /// <summary>Appends the submitter's own entries: named submit
    /// buttons contribute name/value; named image buttons
    /// contribute name.x/name.y from the last activation (or
    /// zeros); unnamed submitters contribute nothing.</summary>
    private void AppendSubmitterEntry(FormDataState fd, BrowserDocument.Node submitter)
    {
        var name = submitter.GetAttribute("name");
        var tag = submitter.Name ?? "";
        var isImage = tag.Equals("input", StringComparison.OrdinalIgnoreCase)
            && (submitter.GetAttribute("type") ?? "text").Equals("image", StringComparison.OrdinalIgnoreCase);
        if (isImage)
        {
            var coords = submitterCoords.TryGetValue(ControlKeyOfNode(submitter), out var c) ? c : (X: 0, Y: 0);
            var prefix = string.IsNullOrEmpty(name) ? "" : name + ".";
            AppendTextEntry(fd, prefix + "x", coords.X.ToString(System.Globalization.CultureInfo.InvariantCulture));
            AppendTextEntry(fd, prefix + "y", coords.Y.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        if (!string.IsNullOrEmpty(name))
            AppendTextEntry(fd, name, submitter.GetAttribute("value") ?? "");
    }

    /// <summary>Constructs the form data set for a form with an
    /// optional submitter (the FormData(form, submitter)
    /// constructor). Throws TypeError for a non-submit-button
    /// submitter and NotFoundError for one the form does not own.</summary>
    /// <summary>Converts one entry value to JS: files become File
    /// objects (constructor and name preserved), plain blobs stay
    /// Blobs.</summary>
    private IntPtr EntryValueToJs(IntPtr ctx, FormDataEntry entry)
    {
        if (entry.Blob is { } blob)
        {
            // File entries keep one wrapper so repeated get/getAll
            // calls observe the same object (the file-entry pin
            // requires identity); plain blobs keep fresh wrappers.
            if (blob.Name is not null)
            {
                if (entry.JsFile == IntPtr.Zero)
                {
                    entry.JsFile = JSObjectMake(ctx, fileClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FileHolder(blob, this))));
                    JSValueProtect(ctx, entry.JsFile);
                }
                return entry.JsFile;
            }
            return MakeBlobJsObject(blob.Data, blob.Type);
        }
        return MakeString(ctx, entry.Text ?? "");
    }

    private static IntPtr CallFormDataEntries(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is not { } holder) return JSValueMakeUndefined(ctx);
        var pairs = holder.State.Entries.Select(e => holder.Bindings.MakeArray(
            [MakeString(ctx, e.Name), holder.Bindings.EntryValueToJs(ctx, e)])).ToArray();
        return holder.Bindings.MakeArray(pairs);
    }

    private static IntPtr CallFormDataKeys(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is not { } holder) return JSValueMakeUndefined(ctx);
        return holder.Bindings.MakeArray(holder.State.Entries.Select(e => MakeString(ctx, e.Name)).ToArray());
    }

    private static IntPtr CallFormDataValues(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is not { } holder) return JSValueMakeUndefined(ctx);
        return holder.Bindings.MakeArray(holder.State.Entries.Select(e => holder.Bindings.EntryValueToJs(ctx, e)).ToArray());
    }

    /// <summary>The host half of new FormData(form?, submitter?):
    /// a missing or null form builds empty; a non-form element
    /// throws TypeError; submitter validation lives in
    /// ConstructFormDataSet.</summary>
    private IntPtr MakeFormDataObject(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        BrowserDocument.Node? form = null;
        BrowserDocument.Node? submitter = null;
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) && !JSValueIsNull(ctx, args[0]))
        {
            var node = SafeTargetOf(args[0])?.Node;
            if (node is null || node.Kind != BrowserNodeKind.Element || node.Name is not { } tag
                || !tag.Equals("form", StringComparison.OrdinalIgnoreCase))
            {
                exception = MakeNamedError("TypeError", "The form argument is not a form element.");
                return JSValueMakeUndefined(ctx);
            }
            form = node;
        }
        if (args.Length >= 2 && !JSValueIsUndefined(ctx, args[1]) && !JSValueIsNull(ctx, args[1]))
        {
            submitter = SafeTargetOf(args[1])?.Node;
            if (submitter is null)
            {
                exception = MakeNamedError("TypeError", "The submitter argument is not an element.");
                return JSValueMakeUndefined(ctx);
            }
        }
        var state = form is null ? new FormDataState() : ConstructFormDataSet(form, submitter, out exception);
        if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
        // G6: constructing from a form fires formdata at the
        // form (the event's formData shares the entry list for
        // the dispatch, then diverges onto its own snapshot).
        if (form is not null && !FireFormDataEvent(ctx, form, state, out exception))
            return JSValueMakeUndefined(ctx);
        return MakeFormDataObject(state);
    }

    // Reentrant-construction guard, keyed by form node id: the
    // entry-list algorithm throws InvalidStateError when a
    // formdata handler constructs from the same form again.
    private readonly HashSet<string> formDataConstructing = new(StringComparer.Ordinal);

    /// <summary>Fires formdata at the form with a wrapper over
    /// the entry list; reentrant construction on the same form
    /// throws InvalidStateError. Post-dispatch the event's
    /// wrapper diverges onto a snapshot, so later appends to it
    /// never leak into the constructed set.</summary>
    private bool FireFormDataEvent(IntPtr ctx, BrowserDocument.Node form, FormDataState state, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var key = form.Id;
        if (!formDataConstructing.Add(key))
        {
            exception = MakeNamedError("InvalidStateError", "FormData construction is already in progress for this form.");
            return false;
        }
        try
        {
            var eventFormData = MakeFormDataObject(state);
            var evState = new EventState { Type = "formdata", TargetNode = form, Bindings = this, Bubbles = false, Cancelable = false, Kind = "Event" };
            var evObj = NewEventObject(ctx, "Event", evState);
            JSValueProtect(ctx, evObj);
            try
            {
                var jsName = JSStringCreateWithUTF8CString("formData");
                JSObjectSetProperty(ctx, evObj, jsName, eventFormData, 0, out _);
                JSStringRelease(jsName);
                DispatchEventObject(evState, evObj, honorBubbles: true);
            }
            finally { JSValueUnprotect(ctx, evObj); }
            if (FormDataHolderOf(eventFormData) is { } holder)
                holder.State = new FormDataState { Entries = [.. state.Entries] };
            return true;
        }
        finally { formDataConstructing.Remove(key); }
    }

    /// <summary>The formdata half of form.submit(): submission
    /// constructs the entry list (firing the event) before the
    /// bridge sends it.</summary>
    internal bool FireFormDataSubmit(IntPtr ctx, BrowserDocument.Node form, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = ConstructFormDataSet(form, null, out exception);
        if (exception != IntPtr.Zero) return false;
        return FireFormDataEvent(ctx, form, state, out exception);
    }

    private FormDataState ConstructFormDataSet(BrowserDocument.Node form, BrowserDocument.Node? submitter, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var fd = new FormDataState();
        if (submitter is not null)
        {
            if (!IsFormSubmitter(submitter))
            {
                exception = MakeNamedError("TypeError", "The submitter is not a submit button.");
                return fd;
            }
            if (!ReferenceEquals(FormOwnerOf(submitter, form), form))
            {
                exception = MakeNamedError("NotFoundError", "The submitter is not owned by the form.");
                return fd;
            }
            if (!IsDescendantOf(form, submitter)) AppendSubmitterEntry(fd, submitter);
        }
        var document = DocOfNode(form);
        foreach (var node in document.Descendants(form))
        {
            if (ReferenceEquals(node, submitter)) { AppendSubmitterEntry(fd, node); continue; }
            if (node.Kind != BrowserNodeKind.Element || node.Name is not { } tag) continue;
            if (IsFormButton(node)) continue;
            if (!tag.Equals("input", StringComparison.OrdinalIgnoreCase)
                && !tag.Equals("select", StringComparison.OrdinalIgnoreCase)
                && !tag.Equals("textarea", StringComparison.OrdinalIgnoreCase)) continue;
            if (HasDisabled(node) || InsideDatalist(node)) continue;
            if (node.GetAttribute("name") is not { } name || name.Length == 0) continue;
            AppendFieldEntry(fd, node, name);
        }
        return fd;
    }
}
