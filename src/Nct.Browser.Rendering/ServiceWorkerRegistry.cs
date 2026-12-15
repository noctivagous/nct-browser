using System.Collections.Concurrent;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;

namespace Nct.Browser.Rendering;

/// <summary>A service worker registration the host refused, in page-visible
/// terms (the DOMException name the bindings raise).</summary>
internal sealed class WorkerRegistrationException(string errorName, string message) : Exception(message)
{
    public string ErrorName { get; } = errorName;
}

/// <summary>
/// The view's service-worker set (service-workers pilot, lifecycle
/// remainders): registrations are in-memory — they die with the browser
/// process — and keyed by scope, not by page. Register fetches the script
/// through the checked transport, evaluates it in an own-thread
/// <see cref="WorkerScope"/> service realm, and runs the install then
/// activate lifecycle events (each gated by its waitUntil promise set)
/// before the registration becomes controlling. Update re-fetches and
/// byte-compares: identical bytes resolve unchanged; changed bytes
/// install a new version that WAITS while the active worker still
/// controls a client (spec waiting phase — it activates when the last
/// controlled client goes away, or at once on skipWaiting) and swaps
/// straight in when nothing is controlled. Fetch interception consults
/// the active registration covering a same-origin GET before the
/// network; anything the handler does not respond to falls through to
/// the checked transport unchanged. Disposal (with the view) tears every
/// scope down.
/// </summary>
internal sealed class ServiceWorkerRegistry : IDisposable
{
    /// <summary>One installed version: the realm, its script bytes, its
    /// lifecycle state, and its skip-waiting flag. A registration holds
    /// at most one active and one waiting version; both are live realms
    /// while they are slotted.</summary>
    internal sealed class VersionRecord
    {
        public required WorkerScope Realm;
        public required string Source;
        public required string ScriptUrl;
        public required string State;
        public required long Version;
        public bool SkipWaiting;
    }

    internal sealed class Registration
    {
        public required string Scope;
        public VersionRecord? Active;
        public VersionRecord? Waiting;
        /// <summary>A changed-bytes update is installing. Concurrent
        /// updates are refused while set (the host serializes updates).</summary>
        public bool InstallInFlight;
    }

    private readonly BrowserPageView view;
    private readonly object gate = new();
    private readonly Dictionary<string, Registration> registrations = new(StringComparer.Ordinal);
    private long versionSeq;
    private bool disposed;

    /// <summary>The view's Cache Storage map (Workers Remainder surface
    /// 1): origin-scoped, in-memory, view-lifetime — the same posture as
    /// the registration set above. Both the service-worker realms created
    /// here and the window bindings (threaded through the view) share it;
    /// it dies with the registry, reclaimed by the GC (no persistence,
    /// no quota, no explicit zeroing).</summary>
    internal CacheStore CacheStore { get; } = new();

    private static readonly TimeSpan LifecycleBudget = TimeSpan.FromSeconds(10);

    internal ServiceWorkerRegistry(BrowserPageView view)
    {
        this.view = view;
    }

    internal async Task<(WorkerRegistrationInfo Info, bool Changed)> RegisterAsync(PageContext context, string scriptUrl, string scope, CancellationToken cancellationToken)
    {
        var (scriptUri, scopeUri) = ValidateScopePair(scriptUrl, scope);
        var source = await view.FetchWorkerScriptAsync(context, scriptUri, cancellationToken).ConfigureAwait(false);
        var registration = new Registration { Scope = scopeUri.AbsoluteUri };
        var version = NewVersion(scriptUri, source);
        var hooks = BindHooks(registration, version);
        var created = await CreateRealmAsync(context, scriptUri, source, hooks, cancellationToken).ConfigureAwait(false);
        version.Realm = created;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (registrations.TryGetValue(scopeUri.AbsoluteUri, out var old))
            {
                DisposeVersion(old.Active);
                DisposeVersion(old.Waiting);
            }
            version.Version = ++versionSeq;
            version.State = "installing";
            registration.Active = version;
            registrations[scopeUri.AbsoluteUri] = registration;
        }
        try
        {
            await RunInstallAsync(version, cancellationToken).ConfigureAwait(false);
            await RunActivateAsync(version, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Fresh-register failure: the registration never existed for
            // the page (built §286 row — the entry is removed entirely).
            FailRegistration(registration, version);
            throw;
        }
        lock (gate)
        {
            return (new WorkerRegistrationInfo(registration.Scope, registration.Active?.ScriptUrl ?? version.ScriptUrl, "activated", false, version.Version), true);
        }
    }

    internal async Task<(WorkerRegistrationInfo Info, bool Changed)> UpdateAsync(PageContext context, string scope, CancellationToken cancellationToken)
    {
        Registration? existing;
        lock (gate)
        {
            if (!registrations.TryGetValue(scope, out existing) || existing is null)
                throw new WorkerRegistrationException("InvalidStateError", "No service worker registration covers '" + scope + "'.");
        }
        if (!Uri.TryCreate(existing.Active?.ScriptUrl ?? existing.Waiting?.ScriptUrl, UriKind.Absolute, out var scriptUri))
            throw new WorkerRegistrationException("TypeError", "The registered script URL is invalid.");
        var source = await view.FetchWorkerScriptAsync(context, scriptUri, cancellationToken).ConfigureAwait(false);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!registrations.TryGetValue(existing.Scope, out var current) || !ReferenceEquals(current, existing))
                throw new WorkerRegistrationException("InvalidStateError", "The registration covering '" + scope + "' changed during update.");
            if (existing.InstallInFlight)
                throw new WorkerRegistrationException("InvalidStateError", "The registration covering '" + scope + "' changed during update.");
        }
        if (existing.Active is not null && string.Equals(source, existing.Active.Source, StringComparison.Ordinal))
        {
            lock (gate)
            {
                if (!registrations.TryGetValue(existing.Scope, out var same) || !ReferenceEquals(same, existing))
                    throw new WorkerRegistrationException("InvalidStateError", "The registration covering '" + scope + "' changed during update.");
                var active = same.Active;
                return (new WorkerRegistrationInfo(same.Scope, active?.ScriptUrl ?? string.Empty, MapState(active?.State ?? "redundant"), false, active?.Version ?? 0), false);
            }
        }
        var version = NewVersion(scriptUri, source);
        var hooks = BindHooks(existing, version);
        WorkerScope created;
        try
        {
            created = await CreateRealmAsync(context, scriptUri, source, hooks, cancellationToken).ConfigureAwait(false);
        }
        catch (WorkerRegistrationException)
        {
            throw;
        }
        version.Realm = created;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!registrations.TryGetValue(existing.Scope, out var current) || !ReferenceEquals(current, existing))
            {
                try { created.Dispose(); } catch { /* best-effort */ }
                throw new WorkerRegistrationException("InvalidStateError", "The registration covering '" + scope + "' changed during update.");
            }
            existing.InstallInFlight = true;
        }
        try
        {
            await RunInstallAsync(version, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Spec Install step 11 with a live predecessor: the failed
            // version goes redundant and is disposed; the registration
            // (and its active worker) survives.
            version.State = "redundant";
            try { version.Realm.Dispose(); } catch { /* best-effort */ }
            lock (gate) { existing.InstallInFlight = false; }
            throw;
        }
        lock (gate)
        {
            if (!registrations.TryGetValue(existing.Scope, out var current) || !ReferenceEquals(current, existing))
            {
                try { version.Realm.Dispose(); } catch { /* best-effort */ }
                existing.InstallInFlight = false;
                throw new WorkerRegistrationException("InvalidStateError", "The registration covering '" + scope + "' changed during update.");
            }
            // Spec Install steps 15-16: a live waiting worker is
            // terminated (redundant) and the new worker takes its place.
            DisposeVersion(existing.Waiting);
            version.Version = ++versionSeq;
            version.State = "installed";
            existing.Waiting = version;
            existing.InstallInFlight = false;
        }
        // Spec Install step 21: Try Activate (activates at once when no
        // client is using the registration, else waits). Activation
        // failure is carried inside (the registration may be left
        // without an active worker, spec-literal); only an unexpected
        // throw propagates, with the version already slotted.
        await TryActivateAsync(existing, cancellationToken).ConfigureAwait(false);
        lock (gate)
        {
            var active = existing.Active;
            return (new WorkerRegistrationInfo(existing.Scope, active?.ScriptUrl ?? version.ScriptUrl, "activated", true, active?.Version ?? version.Version), true);
        }
    }

    /// <summary>Spec Try Activate: no waiting worker (or an
    /// activating active worker) → nothing to do. Otherwise activates
    /// when the active slot is empty, no client is using the
    /// registration, or the waiting worker's skip-waiting flag is set.
    /// Returns whether activation ran.</summary>
    internal async Task<bool> TryActivateAsync(Registration registration, CancellationToken cancellationToken)
    {
        VersionRecord waiting;
        VersionRecord? old;
        lock (gate)
        {
            if (disposed) return false;
            if (!registrations.TryGetValue(registration.Scope, out var current) || !ReferenceEquals(current, registration))
                return false;
            if (registration.Waiting is null) return false;
            if (string.Equals(registration.Active?.State, "activating", StringComparison.Ordinal)) return false;
            if (registration.Active is not null && !registration.Waiting.SkipWaiting && IsUsedLocked(registration))
                return false;
            waiting = registration.Waiting;
            old = registration.Active;
            registration.Waiting = null;
            registration.Active = waiting;
            waiting.State = "activating";
            if (old is not null) old.State = "redundant";
        }
        // Spec Activate steps 1-2: the old worker is terminated (its
        // realm disposed) before the activate event runs.
        if (old is not null)
            try { old.Realm.Dispose(); } catch { /* best-effort */ }
        bool settled;
        try
        {
            await RunActivateAsync(waiting, cancellationToken).ConfigureAwait(false);
            settled = true;
        }
        catch
        {
            settled = false;
        }
        bool orphaned = false;
        lock (gate)
        {
            if (registrations.TryGetValue(registration.Scope, out var current) && ReferenceEquals(current, registration) && ReferenceEquals(registration.Active, waiting))
            {
                if (settled)
                {
                    waiting.State = "activated";
                }
                else
                {
                    // Spec-literal: the old worker is already gone, so a
                    // failed activation leaves the registration without an
                    // active worker (a later update can reinstall).
                    waiting.State = "redundant";
                    registration.Active = null;
                }
            }
            else
            {
                // A concurrent register replaced the entry mid-flight:
                // this version belongs to nobody — drop its realm.
                orphaned = true;
            }
        }
        if (!settled || orphaned)
            try { waiting.Realm.Dispose(); } catch { /* best-effort */ }
        if (orphaned) waiting.State = "redundant";
        try { view.NoteServiceWorkerActivation(registration.Scope); } catch { /* the poke is best-effort */ }
        return true;
    }

    /// <summary>The last-client-unload analogue: called when the view
    /// publishes a new page (the only point at which the client set can
    /// have shrunk in this single-page host). Every waiting worker whose
    /// registration lost its last user is tried for activation.</summary>
    internal void OnClientSetChanged()
    {
        List<Registration> snapshot;
        lock (gate)
        {
            if (disposed) return;
            snapshot = registrations.Values.Where(r => r.Waiting is not null).ToList();
        }
        foreach (var registration in snapshot)
            _ = ActivateQuiescently(registration);
    }

    private async Task ActivateQuiescently(Registration registration)
    {
        try { await TryActivateAsync(registration, CancellationToken.None).ConfigureAwait(false); }
        catch { /* activation is best-effort from quiescent points */ }
    }

    /// <summary>Whether any client is using the registration: the view's
    /// current page is controlled by its active worker. Call with the
    /// gate held.</summary>
    private bool IsUsedLocked(Registration registration)
    {
        if (registration.Active is null) return false;
        var url = view.CurrentPageUrl;
        if (url is null) return false;
        var controller = ControllerFor(url);
        return controller is not null && string.Equals(controller.Scope, registration.Scope, StringComparison.Ordinal);
    }

    /// <summary>Binds a version's realm hooks: skipWaiting sets the
    /// version's flag and tries to activate; the Clients queries answer
    /// from the view's client snapshot against this version.</summary>
    private ServiceWorkerRealmHooks BindHooks(Registration registration, VersionRecord version) => new()
    {
        SkipWaiting = () =>
        {
            lock (gate) { version.SkipWaiting = true; }
            _ = ActivateQuiescently(registration);
        },
        IsActiveVersion = () =>
        {
            lock (gate) { return ReferenceEquals(registration.Active, version) && string.Equals(version.State, "activated", StringComparison.Ordinal); }
        },
        MatchAll = (includeUncontrolled, type) => MatchClients(registration, version, includeUncontrolled, type),
        GetClient = id => GetClientById(registration, id),
    };

    private IReadOnlyList<ServiceWorkerClientInfo> MatchClients(Registration registration, VersionRecord version, bool includeUncontrolled, string type)
    {
        // Only window clients are modeled (dedicated workers are never
        // service-worker clients here); 'all' therefore matches windows.
        if (type is "worker" or "sharedworker") return [];
        lock (gate)
        {
            if (disposed) return [];
            var page = view.GetServiceWorkerClient();
            if (page is null) return [];
            // Storage-key equality: the client must share the scope's origin.
            if (!Uri.TryCreate(page.Value.Url, UriKind.Absolute, out var pageUri)
                || !Uri.TryCreate(registration.Scope, UriKind.Absolute, out var scopeUri)
                || !SameOrigin(pageUri, scopeUri))
                return [];
            if (!includeUncontrolled)
            {
                // Spec matchAll: without the flag, only clients whose
                // active worker IS the associated (calling) version.
                if (!ReferenceEquals(registration.Active, version)) return [];
                var controller = ControllerFor(page.Value.Url);
                if (controller is null || !string.Equals(controller.Scope, registration.Scope, StringComparison.Ordinal))
                    return [];
            }
            return [new ServiceWorkerClientInfo(page.Value.Id, page.Value.Url, "window", "top-level", "visible", false)];
        }
    }

    private ServiceWorkerClientInfo? GetClientById(Registration registration, string id)
    {
        lock (gate)
        {
            if (disposed) return null;
            var page = view.GetServiceWorkerClient();
            if (page is null || !string.Equals(page.Value.Id, id, StringComparison.Ordinal)) return null;
            if (!Uri.TryCreate(page.Value.Url, UriKind.Absolute, out var pageUri)
                || !Uri.TryCreate(registration.Scope, UriKind.Absolute, out var scopeUri)
                || !SameOrigin(pageUri, scopeUri))
                return null;
            return new ServiceWorkerClientInfo(page.Value.Id, page.Value.Url, "window", "top-level", "visible", false);
        }
    }

    private static VersionRecord NewVersion(Uri scriptUri, string source) =>
        new() { Realm = null!, Source = source, ScriptUrl = scriptUri.AbsoluteUri, State = "installing", Version = 0 };

    private static void DisposeVersion(VersionRecord? version)
    {
        if (version is null) return;
        version.State = "redundant";
        try { version.Realm.Dispose(); } catch { /* best-effort */ }
    }

    private async Task RunInstallAsync(VersionRecord version, CancellationToken cancellationToken)
    {
        version.State = "installing";
        var settled = await version.Realm.RunLifecycleEventAsync("install", LifecycleBudget, cancellationToken).ConfigureAwait(false);
        if (!settled) throw new WorkerRegistrationException("TypeError", "Service worker install did not settle.");
        version.State = "installed";
    }

    private async Task RunActivateAsync(VersionRecord version, CancellationToken cancellationToken)
    {
        version.State = "activating";
        var settled = await version.Realm.RunLifecycleEventAsync("activate", LifecycleBudget, cancellationToken).ConfigureAwait(false);
        if (!settled) throw new WorkerRegistrationException("TypeError", "Service worker activate did not settle.");
        version.State = "activated";
    }

    private void FailRegistration(Registration registration, VersionRecord version)
    {
        lock (gate)
        {
            if (registrations.TryGetValue(registration.Scope, out var current) && ReferenceEquals(current, registration))
            {
                version.State = "redundant";
                registrations.Remove(registration.Scope);
            }
        }
        try { version.Realm.Dispose(); } catch { /* best-effort */ }
    }

    internal bool Unregister(string scope)
    {
        List<VersionRecord> doomed = [];
        lock (gate)
        {
            if (!registrations.Remove(scope, out var existing)) return false;
            if (existing.Active is not null) doomed.Add(existing.Active);
            if (existing.Waiting is not null) doomed.Add(existing.Waiting);
        }
        foreach (var version in doomed)
            try { version.Realm.Dispose(); } catch { /* teardown stays best-effort */ }
        return true;
    }

    internal WorkerRegistrationInfo? LookupRegistration(string scope)
    {
        lock (gate)
            return registrations.TryGetValue(scope, out var existing)
                ? new WorkerRegistrationInfo(existing.Scope, existing.Active?.ScriptUrl ?? existing.Waiting?.ScriptUrl ?? string.Empty, MapState(existing.Active?.State ?? "redundant"), false, existing.Active?.Version ?? 0)
                : null;
    }

    internal WorkerRegistrationInfo? WaitingFor(string scope)
    {
        lock (gate)
        {
            if (!registrations.TryGetValue(scope, out var existing) || existing.Waiting is null)
                return null;
            var waiting = existing.Waiting;
            return new WorkerRegistrationInfo(existing.Scope, waiting.ScriptUrl, "installed", false, waiting.Version);
        }
    }

    internal string? RegistrationState(string scope)
    {
        lock (gate)
            return registrations.TryGetValue(scope, out var existing) ? existing.Active?.State ?? "redundant" : null;
    }

    internal IReadOnlyList<WorkerRegistrationInfo> ListRegistrations()
    {
        lock (gate)
            return registrations.Values
                .OrderBy(r => r.Scope, StringComparer.Ordinal)
                .Select(r => new WorkerRegistrationInfo(r.Scope, r.Active?.ScriptUrl ?? r.Waiting?.ScriptUrl ?? string.Empty, MapState(r.Active?.State ?? "redundant"), false, r.Active?.Version ?? 0))
                .ToList();
    }

    /// <summary>Test seam (Checks): how many service realms the view
    /// currently tracks — every slotted active and waiting version.
    /// Proves teardown deterministically.</summary>
    internal int Count
    {
        get
        {
            lock (gate)
                return registrations.Values.Sum(r => (r.Active is null ? 0 : 1) + (r.Waiting is null ? 0 : 1));
        }
    }

    private static string MapState(string state) => state switch
    {
        "activated" => "activated",
        "installing" => "installing",
        "installed" => "installing",
        "activating" => "installing",
        _ => "redundant",
    };

    /// <summary>The active registration controlling the page URL (longest
    /// covering scope wins), or null when the page is uncontrolled.</summary>
    internal WorkerRegistrationInfo? ControllerFor(string pageUrl)
    {
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var page)) return null;
        lock (gate)
        {
            Registration? best = null;
            foreach (var registration in registrations.Values)
            {
                if (registration.Active is null || !string.Equals(registration.Active.State, "activated", StringComparison.Ordinal)) continue;
                if (!Uri.TryCreate(registration.Scope, UriKind.Absolute, out var scopeUri)) continue;
                if (!SameOrigin(page, scopeUri) || !UnderScope(page, scopeUri)) continue;
                if (best is null || registration.Scope.Length > best.Scope.Length) best = registration;
            }
            return best?.Active is { } active ? new WorkerRegistrationInfo(best.Scope, active.ScriptUrl, "activated", false, active.Version) : null;
        }
    }

    internal bool TryGetHandler(Uri pageUri, Uri target, out Registration registration)
    {
        registration = null!;
        if (!PageOrigin.SameOrigin(pageUri, target)) return false;
        while (true)
        {
            List<(Registration Registration, VersionRecord Active)> candidates;
            lock (gate)
            {
                candidates = registrations.Values
                    .Where(candidate => candidate.Active is not null
                        && string.Equals(candidate.Active.State, "activated", StringComparison.Ordinal)
                        && Uri.TryCreate(candidate.Scope, UriKind.Absolute, out var scopeUri)
                        && UnderScope(target, scopeUri))
                    .OrderByDescending(candidate => candidate.Scope.Length)
                    .Select(candidate => (candidate, candidate.Active!)).ToList();
            }
            var retry = false;
            foreach (var (candidate, active) in candidates)
            {
                // Worker callbacks acquire the registry gate. Never acquire
                // a realm lock while holding it, or fetch and skipWaiting can
                // deadlock one another. Revalidate the version afterwards.
                var hasListener = active.Realm.HasListener("fetch");
                lock (gate)
                {
                    if (!registrations.TryGetValue(candidate.Scope, out var current)
                        || !ReferenceEquals(current, candidate)
                        || !ReferenceEquals(candidate.Active, active)
                        || !string.Equals(active.State, "activated", StringComparison.Ordinal))
                    {
                        retry = true;
                        break;
                    }
                    if (hasListener) { registration = candidate; return true; }
                }
            }
            if (!retry) return false;
        }
    }

    /// <summary>Runs the fetch event for an intercepted same-origin GET.
    /// Returns the synthetic page result (or its failure); both null means
    /// the handler did not respond and the host falls through to the
    /// checked transport.</summary>
    internal async Task<(PageFetchResult? Result, string? Failure)> InterceptAsync(PageContext context, Registration registration, Uri target, IReadOnlyList<KeyValuePair<string, string>> headers, CancellationToken cancellationToken)
    {
        WorkerScope.WorkerFetchInterception interception;
        VersionRecord? active;
        lock (gate)
        {
            if (!registrations.TryGetValue(registration.Scope, out var current) || !ReferenceEquals(current, registration) || current.Active is null)
                return (null, null);
            active = current.Active;
        }
        try
        {
            interception = await active.Realm.InterceptFetchAsync(target.AbsoluteUri, "GET", headers, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return (null, null);
        }
        catch (Exception ex)
        {
            return (null, "The service worker fetch dispatch failed: " + ex.Message);
        }
        if (!interception.Responded) return (null, null);
        if (interception.Response is null)
            return (null, interception.Failure ?? "The service worker response promise rejected.");
        var snapshot = interception.Response;
        string? contentType = null;
        foreach (var header in snapshot.Headers)
            if (string.Equals(header.Key, "content-type", StringComparison.OrdinalIgnoreCase)) { contentType = header.Value; break; }
        var result = new PageFetchResult(
            snapshot.Status,
            target.AbsoluteUri,
            contentType,
            ParseCharset(contentType),
            snapshot.Body,
            snapshot.Headers,
            snapshot.StatusText,
            "basic",
            false);
        return (result, null);
    }

    /// <summary>Creates and evaluates the service realm. Lifecycle
    /// (install/activate with waitUntil gating) runs separately per
    /// version so transitional states are observable mid-flight.</summary>
    private async Task<WorkerScope> CreateRealmAsync(PageContext context, Uri scriptUri, string source, ServiceWorkerRealmHooks hooks, CancellationToken cancellationToken)
    {
        WorkerScope scope;
        try
        {
            // Surface 6: the same synchronous importScripts fetch as the
            // dedicated realm (one host function serves both globals).
            scope = WorkerScope.CreateServiceWorker(
                scriptUri.AbsoluteUri,
                PageOrigin.Serialize(scriptUri) ?? "null",
                view.WorkerRealmNetworkBridge(context),
                CacheStore,
                hooks,
                view.ImportScriptFetcher(context));
        }
        catch (Exception ex)
        {
            throw new WorkerRegistrationException("TypeError", "The service worker context could not be created: " + ex.Message);
        }
        string? evalError;
        try
        {
            evalError = await scope.EvaluateScriptAsync(source, LifecycleBudget, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { scope.Dispose(); } catch { /* best-effort */ }
            throw;
        }
        catch (Exception ex)
        {
            try { scope.Dispose(); } catch { /* best-effort */ }
            throw new WorkerRegistrationException("TypeError", "Service worker evaluation failed: " + ex.Message);
        }
        if (evalError is not null)
        {
            try { scope.Dispose(); } catch { /* best-effort */ }
            throw new WorkerRegistrationException("TypeError", "Service worker evaluation failed: " + evalError);
        }
        return scope;
    }

    private static (Uri Script, Uri Scope) ValidateScopePair(string scriptUrl, string scope)
    {
        if (!Uri.TryCreate(scriptUrl, UriKind.Absolute, out var scriptUri) || scriptUri.Scheme is not ("http" or "https"))
            throw new WorkerRegistrationException("TypeError", "Service worker script URL does not resolve to an http(s) URL.");
        if (!Uri.TryCreate(scope, UriKind.Absolute, out var scopeUri) || scopeUri.Scheme is not ("http" or "https"))
            throw new WorkerRegistrationException("TypeError", "Service worker scope does not resolve to an http(s) URL.");
        if (!SameOrigin(scriptUri, scopeUri))
            throw new WorkerRegistrationException("SecurityError", "Service worker scope '" + scope + "' is cross-origin with its script.");
        if (scopeUri.Scheme != Uri.UriSchemeHttps && !scopeUri.IsLoopback)
            throw new WorkerRegistrationException("SecurityError", "Service workers require a trustworthy origin (https or loopback).");
        // Without a Service-Worker-Allowed header (not implemented), the
        // scope may only narrow the script's directory, never widen it.
        var scriptDir = scriptUri.AbsoluteUri[..(scriptUri.AbsoluteUri.LastIndexOf('/') + 1)];
        if (scopeUri.AbsoluteUri != scriptDir && !scopeUri.AbsoluteUri.StartsWith(scriptDir, StringComparison.Ordinal))
            throw new WorkerRegistrationException("SecurityError", "Service worker scope '" + scope + "' is wider than its script's directory.");
        return (scriptUri, scopeUri);
    }

    private static bool SameOrigin(Uri a, Uri b) =>
        string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
        && a.Port == b.Port;

    /// <summary>Whether the URL falls under the scope: the scope itself or a
    /// path beneath its directory. A scope that does not end in a slash
    /// matches its exact URL and its slash-extended subtree only, so a
    /// "/app" scope never controls "/application".</summary>
    private static bool UnderScope(Uri url, Uri scope)
    {
        if (!SameOrigin(url, scope)) return false;
        var scopePath = scope.AbsolutePath;
        var urlPath = url.AbsolutePath;
        if (url.AbsoluteUri == scope.AbsoluteUri) return true;
        var dir = scopePath.EndsWith('/') ? scopePath : scopePath + "/";
        return urlPath.StartsWith(dir, StringComparison.Ordinal);
    }

    private static string? ParseCharset(string? contentType)
    {
        if (contentType is null) return "utf-8";
        foreach (var part in contentType.Split(';'))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("charset=", StringComparison.OrdinalIgnoreCase))
            {
                var value = trimmed["charset=".Length..].Trim().Trim('"');
                return value.Length > 0 ? value : "utf-8";
            }
        }
        return "utf-8";
    }

    public void Dispose()
    {
        List<WorkerScope> scopes;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            scopes = registrations.Values.SelectMany(r => new[] { r.Active, r.Waiting }).Where(v => v is not null).Select(v => v!.Realm).ToList();
            registrations.Clear();
        }
        foreach (var scope in scopes)
            try { scope.Dispose(); }
            catch { /* teardown stays best-effort */ }
    }
}
