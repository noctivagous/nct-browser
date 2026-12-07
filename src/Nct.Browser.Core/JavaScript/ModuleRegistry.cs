namespace Nct.Browser.Core.JavaScript;

/// <summary>The realm-level availability of one module in the
/// persistent module registry (DS3): a module is first
/// NotRequested, then Fetching while the one fetch that will
/// register it is in flight, then Available once its source is
/// registered (or Failed, with the failure recorded). The states
/// are the registry's contract with graph preparation: an
/// in-flight key is NOT available, a failed key is not silently
/// retried, and an available key's source is never lost to an
/// incremental registration. Graph-local traversal state (a
/// walk's visited set, its cycle detection) is a separate thing
/// and lives with the walk, never in this registry.</summary>
public enum ModuleRegistryState { NotRequested, Fetching, Available, Failed }

/// <summary>One module's registry identity: its canonical URL
/// plus the module type identity. Only the JavaScript module
/// type exists today (the empty string); the key carries the
/// type so a future JSON/CSS module type or fetch-policy
/// distinction keys separately instead of colliding on the URL
/// alone, as the DS3 design requires.</summary>
public readonly record struct ModuleRegistryKey(string Url, string Type = "");

/// <summary>The host surface the dynamic-script coordinator
/// (DomBindings) consumes for module scripts (DS3): the
/// persistent realm-owned module registry and the native module
/// entry kick. Implemented by JavaScriptCoreEngine, which owns
/// the registry for its realm; the navigation pass registers
/// through the same tables with its bulk calls (SetModuleSources /
/// SetModuleAliases), and the two stay coherent because the
/// registry derives availability from the sources actually
/// registered, whichever path put them there.
///
/// The registry is an index and a fetch-sharing ledger over the
/// native loader's source store -- it is NOT a module system:
/// linking, cycles, live bindings and evaluation identity remain
/// the native loader's alone.
///
/// THE REGISTRY SEAM (DS4, recorded explicitly because the next
/// programme stage builds on it -- these rules must not drift
/// implicitly):
/// 1. BULK REGISTRATION IS ADDITIVE (amended by the DS item
///    (C) fix, section 194; the DS4 form of this rule -- bulk
///    replacement demoting dynamically registered modules to
///    NotRequested, refetched on re-request -- is superseded).
///    SetModuleSources / SetModuleAliases MERGE the pass's
///    accumulated set into the source and alias tables,
///    first-registration-wins, and never remove an entry: a
///    source or alias registered by ANY path stays registered
///    for the realm's life. Availability is still derived from
///    the sources actually present (GetModuleState checks the
///    tables first), so the registry can never read a stale
///    Available for a source that is not there. The realm is
///    per-navigation, so the stability this buys is exactly
///    page-scoped. What the amendment removes: the demotion's
///    refetch, which section 194's fixtures showed is a
///    correctness exposure, not only a cost -- a refetch that
///    fails makes a successfully evaluated module's later
///    insertions fail, and a refetch returning different
///    source leaves the registry holding text the native
///    loader never evaluated (its walks scan the wrong graph).
///    Module identity stays realm-owned; a parser pass's
///    registration set is an accumulation, never an epoch
///    that can invalidate established module identity.
/// 2. ADDITIVE REGISTRATION NEVER DISCARDS. Every path --
///    the incremental RegisterModuleSource / CompleteModuleFetch
///    and the bulk calls of rule 1 alike -- is
///    first-registration-wins and never removes or overwrites
///    a registered source, so no registration can lose module
///    state another path is using.
/// 3. IDENTITY IS DEFINED ONCE. A module's registry identity is
///    ModuleRegistryKey (canonical URL + type), defined here;
///    its source-table identity is the same canonical URL
///    string (ordinal) in the engine's source tables. There is
///    no second keying anywhere: aliases canonicalize a
///    requested URL to the one identity before any table is
///    consulted.
/// 4. ENTRY POINTS SHARE THE IDENTITY. Whichever entry point
///    reaches the native host callback -- the pass's bulk
///    registration, a dynamic graph walk, or a runtime import
///    served on demand -- the source it finds (or registers) is
///    keyed by the same canonical URL in the same tables, so a
///    module's identity is preserved across entry points: an
///    element's module and a later import() of it are one
///    module, with one evaluation.</summary>
public interface IModuleScriptHost
{
    /// <summary>Whether the native module system is available in
    /// this build at all (the custom JavaScriptCore build's
    /// module shim). When it is not, module preparation fails as
    /// a resource failure without any fetch.</summary>
    bool ModulesReady { get; }

    /// <summary>The registry state of a module, resolving the
    /// URL through the redirect aliases first: a requested URL
    /// whose canonical form is available, fetching or failed
    /// reads as that state.</summary>
    ModuleRegistryState GetModuleState(ModuleRegistryKey key);

    /// <summary>The recorded failure for a Failed module, or
    /// null. The message is diagnostic text; it is never shown
    /// to the page.</summary>
    string? GetModuleError(ModuleRegistryKey key);

    /// <summary>The registered source for an Available module
    /// (the registered graph's store, or the on-demand cache a
    /// runtime import filled), with the canonical URL the key
    /// resolves to -- the URL a graph walk resolves the module's
    /// own specifiers against and records as the module's
    /// identity. False when no source is registered under the
    /// (canonicalized) key.</summary>
    bool TryGetModuleSource(ModuleRegistryKey key, out string source, out string canonicalUrl);

    /// <summary>Atomically claims the one fetch for a
    /// NotRequested module: true when the caller now owns the
    /// fetch and must settle it with CompleteModuleFetch or
    /// FailModuleFetch; false when the module is already
    /// fetching, available or failed (inspect GetModuleState).
    /// A claim must always be settled, even by a walk whose
    /// element has gone away -- other walks may be waiting on
    /// the key.</summary>
    bool TryBeginModuleFetch(ModuleRegistryKey key);

    /// <summary>Settles a claimed fetch with its source: the
    /// source registers under the FINAL URL (the response URL
    /// after redirects), the requested -> final alias is
    /// recorded when they differ, and both keys become
    /// Available. A source already registered under the final
    /// URL (another request reached it first) is kept -- the
    /// first registration wins, so module identity is stable.
    /// Waiters on either key are released.</summary>
    void CompleteModuleFetch(ModuleRegistryKey requestedKey, string source, string finalUrl);

    /// <summary>Settles a claimed fetch as failed: the key (and
    /// its canonical form) becomes Failed with the error
    /// recorded, and waiters are released so every walk waiting
    /// on the module completes its element with an error instead
    /// of waiting forever.</summary>
    void FailModuleFetch(ModuleRegistryKey key, string error);

    /// <summary>Registers a source that needed no fetch (an
    /// inline module's own text) under its key: additive, the
    /// first registration wins, the key becomes Available.</summary>
    void RegisterModuleSource(ModuleRegistryKey key, string source);

    /// <summary>Runs the continuation (posted onto the engine's
    /// task queue, never inline) once the module leaves the
    /// Fetching state -- or promptly, as a queued task, when it
    /// is not fetching now.</summary>
    void WhenModuleSettled(ModuleRegistryKey key, Action<ModuleRegistryState> continuation);

    /// <summary>Kicks a module entry through the native loader
    /// (a dynamic import of the entry key, the page URL as the
    /// referrer) and returns the evaluation's settlement: null
    /// when the module and its graph evaluated, the error text
    /// when the evaluation promise rejected. The kick itself
    /// runs synchronously on the caller's thread up to the
    /// evaluation's first await point -- initiation is complete
    /// when this method returns, which is the moment the Chrome
    /// measurement ties the element's load event to. The native
    /// loader remains authoritative for what evaluation means:
    /// an already-evaluated module is not evaluated again, so
    /// two elements (or an element and a runtime import) naming
    /// the same module share one evaluation identity while each
    /// keeps its own completion.</summary>
    Task<string?> StartModuleEntry(string key, string baseSourceUrl);
}
