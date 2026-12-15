namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    // ---- enumerated ARIA reflection (T4) ---------------------------------------
    // WPT html/dom/aria-attribute-reflection-enumerated.tentative.html, driven
    // by html/dom/elements-aria-enumerated.js: 20 enumerated IDL attributes on
    // the div column (the only column mergeElements defines). Every entry is a
    // nullable enumerated reflection with an explicit keyword list, missing
    // default, invalid default and (vestigial, transcribed anyway) nonCanon
    // map. The getter/setter pair below is the harness's enumExpected plus
    // its set-direction rules, transcribed exactly:
    //   get: absent -> missing default (null reads back null); present ->
    //     ASCII-case-insensitive keyword match -> canonical keyword, else the
    //     invalid default; either result passes through the nonCanon remap.
    //     ASCII-only folding matters: the harness lowercases [A-Z] alone, so
    //     the Kelvin (U+212A) and long-s (U+017F) idl/dom variants must NOT
    //     match their keywords and fall to the invalid default.
    //   set: null/undefined removes the content attribute; any other value
    //     writes its JS-string form verbatim (even "" and even a keyword in
    //     non-canonical case -- canonicalization happens only on read).
    // The members register on Element.prototype with the Element brand, the
    // same home the generic id/className members use, so every element kind
    // (div included) inherits them.
    private sealed record AriaEnumEntry(
        string DomAttr,
        string[] Keywords,
        string? MissingDefault,
        string? InvalidDefault,
        Dictionary<string, string>? NonCanon);

    private static readonly Dictionary<string, AriaEnumEntry> AriaEnums = new()
    {
        ["ariaAtomic"] = new("aria-atomic", ["true", "false"], null, "false", new() { [""] = "false" }),
        ["ariaAutoComplete"] = new("aria-autocomplete", ["inline", "list", "both", "none"], "none", "none", null),
        ["ariaBusy"] = new("aria-busy", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaChecked"] = new("aria-checked", ["true", "false", "mixed"], null, null, null),
        ["ariaCurrent"] = new("aria-current", ["page", "step", "location", "date", "time", "true", "false"], "false", "true", new() { [""] = "false" }),
        ["ariaDisabled"] = new("aria-disabled", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaExpanded"] = new("aria-expanded", ["true", "false"], null, null, null),
        ["ariaHasPopup"] = new("aria-haspopup", ["true", "false", "menu", "dialog", "listbox", "tree", "grid"], null, "false", null),
        ["ariaHidden"] = new("aria-hidden", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaInvalid"] = new("aria-invalid", ["true", "false", "spelling", "grammar"], "false", "true", new() { [""] = "false" }),
        ["ariaLive"] = new("aria-live", ["polite", "assertive", "off"], "off", "off", null),
        ["ariaModal"] = new("aria-modal", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaMultiLine"] = new("aria-multiline", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaMultiSelectable"] = new("aria-multiselectable", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaOrientation"] = new("aria-orientation", ["horizontal", "vertical"], null, null, null),
        ["ariaPressed"] = new("aria-pressed", ["true", "false", "mixed"], null, null, null),
        ["ariaReadOnly"] = new("aria-readonly", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaRequired"] = new("aria-required", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaSelected"] = new("aria-selected", ["true", "false"], null, null, null),
        ["ariaSort"] = new("aria-sort", ["ascending", "descending", "other", "none"], "none", "none", null),
    };

    private static bool AsciiEqualsFold(string a, string b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
        {
            var x = a[i];
            var y = b[i];
            if (x == y) continue;
            if (x is >= 'A' and <= 'Z') x = (char)(x + 32);
            if (y is >= 'A' and <= 'Z') y = (char)(y + 32);
            if (x != y) return false;
        }
        return true;
    }

    private static IntPtr GetAriaEnum(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (!AriaEnums.TryGetValue(Utf8FromJsString(propertyName), out var entry)) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute(entry.DomAttr);
        if (raw is null)
            return entry.MissingDefault is null ? JSValueMakeNull(ctx) : MakeString(ctx, entry.MissingDefault);
        foreach (var keyword in entry.Keywords)
        {
            if (!AsciiEqualsFold(raw, keyword)) continue;
            if (entry.NonCanon is not null && entry.NonCanon.TryGetValue(keyword, out var canon))
                return MakeString(ctx, canon);
            return MakeString(ctx, keyword);
        }
        if (entry.InvalidDefault is null) return JSValueMakeNull(ctx);
        if (entry.NonCanon is not null && entry.NonCanon.TryGetValue(entry.InvalidDefault, out var canonInvalid))
            return MakeString(ctx, canonInvalid);
        return MakeString(ctx, entry.InvalidDefault);
    }

    // ---- plain string ARIA reflection (T5) ------------------------------------
    // WPT html/dom/aria-attribute-reflection.html: the members of
    // that file the enumerated table does not cover (role plus
    // the non-enumerated aria* names). Each test reads the
    // content attribute verbatim, writes it verbatim, and drops
    // it on null/undefined (reading null absent). No folding,
    // no defaults -- the enumerated members already installed
    // satisfy that file's remaining tests through the T4 path.
    private static readonly Dictionary<string, string> AriaStrings = new()
    {
        ["role"] = "role",
        ["ariaBrailleLabel"] = "aria-braillelabel",
        ["ariaBrailleRoleDescription"] = "aria-brailleroledescription",
        ["ariaColCount"] = "aria-colcount",
        ["ariaColIndex"] = "aria-colindex",
        ["ariaColSpan"] = "aria-colspan",
        ["ariaKeyShortcuts"] = "aria-keyshortcuts",
        ["ariaLabel"] = "aria-label",
        ["ariaLevel"] = "aria-level",
        ["ariaPlaceholder"] = "aria-placeholder",
        ["ariaPosInSet"] = "aria-posinset",
        ["ariaRelevant"] = "aria-relevant",
        ["ariaRoleDescription"] = "aria-roledescription",
        ["ariaRowCount"] = "aria-rowcount",
        ["ariaRowIndex"] = "aria-rowindex",
        ["ariaRowSpan"] = "aria-rowspan",
        ["ariaSetSize"] = "aria-setsize",
        ["ariaValueMax"] = "aria-valuemax",
        ["ariaValueMin"] = "aria-valuemin",
        ["ariaValueNow"] = "aria-valuenow",
        ["ariaValueText"] = "aria-valuetext",
    };

    private static IntPtr GetAriaString(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (!AriaStrings.TryGetValue(Utf8FromJsString(propertyName), out var attribute)) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute(attribute);
        return raw is null ? JSValueMakeNull(ctx) : MakeString(ctx, raw);
    }

    private static bool SetAriaEnum(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (!AriaEnums.TryGetValue(Utf8FromJsString(propertyName), out var entry)) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
                target.Bindings.DocOf(target).RemoveAttribute(target.Node, entry.DomAttr);
            else
                target.Bindings.DocOf(target).SetAttribute(target.Node, entry.DomAttr, ToManagedString(ctx, value));
        });
    }

    private static bool SetAriaString(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (!AriaStrings.TryGetValue(Utf8FromJsString(propertyName), out var attribute)) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
                target.Bindings.DocOf(target).RemoveAttribute(target.Node, attribute);
            else
                target.Bindings.DocOf(target).SetAttribute(target.Node, attribute, ToManagedString(ctx, value));
        });
    }
}
