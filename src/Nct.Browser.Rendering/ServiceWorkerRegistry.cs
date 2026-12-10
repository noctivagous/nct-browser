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
/// The view's service-worker set (service-workers pilot): registrations
/// are in-memory — they die with the browser process — and keyed by scope,
/// not by page. Register fetches the script through the checked transport,
/// evaluates it in an own-thread <see cref="WorkerScope"/> service realm,
/// and runs the install then activate lifecycle events (each gated by its
/// waitUntil promise) before the registration becomes controlling. Update
/// re-fetches and byte-compares: identical bytes resolve unchanged, changed
/// bytes dispose the old realm and install a new version. Fetch
/// interception consults the active registration covering a same-origin GET
/// before the network; anything the handler does not respond to falls
/// through to the checked transport unchanged. Disposal (with the view)
/// tears every scope down.
/// </summary>
internal sealed class ServiceWorkerRegistry : IDisposable
{
    internal sealed class Registration
    {
        public required string Scope;
        public required string ScriptUrl;
        public required WorkerScope Realm;
        public required string Source;
        public required string State;
        public required long Version;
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
        var created = await CreateRealmAsync(context, scriptUri, source, cancellationToken).ConfigureAwait(false);
        var registration = new Registration { Scope = scopeUri.AbsoluteUri, ScriptUrl = scriptUri.AbsoluteUri, Realm = created, Source = source, State = "installing", Version = 0 };
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (registrations.TryGetValue(scopeUri.AbsoluteUri, out var old)) old.Realm.Dispose();
            registration.Version = ++versionSeq;
            registrations[scopeUri.AbsoluteUri] = registration;
        }
        try
        {
            await RunInstallAsync(registration, cancellationToken).ConfigureAwait(false);
            await RunActivateAsync(registration, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            FailRegistration(registration);
            throw;
        }
        lock (gate)
        {
            return (new WorkerRegistrationInfo(registration.Scope, registration.ScriptUrl, "activated", false), true);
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
        if (!Uri.TryCreate(existing.ScriptUrl, UriKind.Absolute, out var scriptUri))
            throw new WorkerRegistrationException("TypeError", "The registered script URL is invalid.");
        var source = await view.FetchWorkerScriptAsync(context, scriptUri, cancellationToken).ConfigureAwait(false);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!registrations.TryGetValue(existing.Scope, out var current) || !ReferenceEquals(current, existing))
                throw new WorkerRegistrationException("InvalidStateError", "The registration covering '" + scope + "' changed during update.");
        }
        if (string.Equals(source, existing.Source, StringComparison.Ordinal))
        {
            lock (gate)
            {
                if (!registrations.TryGetValue(existing.Scope, out var same) || !ReferenceEquals(same, existing))
                    throw new WorkerRegistrationException("InvalidStateError", "The registration covering '" + scope + "' changed during update.");
                return (new WorkerRegistrationInfo(same.Scope, same.ScriptUrl, MapState(same.State), false), false);
            }
        }
        var created = await CreateRealmAsync(context, scriptUri, source, cancellationToken).ConfigureAwait(false);
        var registration = new Registration { Scope = existing.Scope, ScriptUrl = scriptUri.AbsoluteUri, Realm = created, Source = source, State = "installing", Version = 0 };
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!registrations.TryGetValue(existing.Scope, out var current) || !ReferenceEquals(current, existing))
            {
                try { created.Dispose(); } catch { /* best-effort */ }
                throw new WorkerRegistrationException("InvalidStateError", "The registration covering '" + scope + "' changed during update.");
            }
            existing.Realm.Dispose();
            registration.Version = ++versionSeq;
            registrations[existing.Scope] = registration;
        }
        try
        {
            await RunInstallAsync(registration, cancellationToken).ConfigureAwait(false);
            await RunActivateAsync(registration, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            FailRegistration(registration);
            throw;
        }
        return (new WorkerRegistrationInfo(registration.Scope, registration.ScriptUrl, "activated", false), true);
    }

    private async Task RunInstallAsync(Registration registration, CancellationToken cancellationToken)
    {
        SetState(registration, "installing");
        var settled = await registration.Realm.RunLifecycleEventAsync("install", LifecycleBudget, cancellationToken).ConfigureAwait(false);
        if (!settled) throw new WorkerRegistrationException("TypeError", "Service worker install did not settle.");
        SetState(registration, "installed");
    }

    private async Task RunActivateAsync(Registration registration, CancellationToken cancellationToken)
    {
        SetState(registration, "activating");
        var settled = await registration.Realm.RunLifecycleEventAsync("activate", LifecycleBudget, cancellationToken).ConfigureAwait(false);
        if (!settled) throw new WorkerRegistrationException("TypeError", "Service worker activate did not settle.");
        SetState(registration, "activated");
    }

    private void SetState(Registration registration, string state)
    {
        lock (gate)
        {
            if (registrations.TryGetValue(registration.Scope, out var current) && ReferenceEquals(current, registration))
                registration.State = state;
        }
    }

    private void FailRegistration(Registration registration)
    {
        lock (gate)
        {
            if (registrations.TryGetValue(registration.Scope, out var current) && ReferenceEquals(current, registration))
            {
                registration.State = "redundant";
                registrations.Remove(registration.Scope);
            }
        }
        try { registration.Realm.Dispose(); } catch { /* best-effort */ }
    }

    internal bool Unregister(string scope)
    {
        lock (gate)
        {
            if (!registrations.Remove(scope, out var existing)) return false;
            existing.Realm.Dispose();
            return true;
        }
    }

    internal WorkerRegistrationInfo? LookupRegistration(string scope)
    {
        lock (gate)
            return registrations.TryGetValue(scope, out var existing)
                ? new WorkerRegistrationInfo(existing.Scope, existing.ScriptUrl, MapState(existing.State), false)
                : null;
    }

    internal string? RegistrationState(string scope)
    {
        lock (gate)
            return registrations.TryGetValue(scope, out var existing) ? existing.State : null;
    }

    internal IReadOnlyList<WorkerRegistrationInfo> ListRegistrations()
    {
        lock (gate)
            return registrations.Values
                .OrderBy(r => r.Scope, StringComparer.Ordinal)
                .Select(r => new WorkerRegistrationInfo(r.Scope, r.ScriptUrl, MapState(r.State), false))
                .ToList();
    }

    /// <summary>Test seam (Checks): how many service realms the view
    /// currently tracks. Proves teardown deterministically.</summary>
    internal int Count
    {
        get { lock (gate) return registrations.Count; }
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
                if (!string.Equals(registration.State, "activated", StringComparison.Ordinal)) continue;
                if (!Uri.TryCreate(registration.Scope, UriKind.Absolute, out var scopeUri)) continue;
                if (!SameOrigin(page, scopeUri) || !UnderScope(page, scopeUri)) continue;
                if (best is null || registration.Scope.Length > best.Scope.Length) best = registration;
            }
            return best is null ? null : new WorkerRegistrationInfo(best.Scope, best.ScriptUrl, "activated", false);
        }
    }

    internal bool TryGetHandler(Uri pageUri, Uri target, out Registration registration)
    {
        registration = null!;
        if (!PageOrigin.SameOrigin(pageUri, target)) return false;
        lock (gate)
        {
            Registration? best = null;
            foreach (var candidate in registrations.Values)
            {
                if (!string.Equals(candidate.State, "activated", StringComparison.Ordinal)) continue;
                if (!candidate.Realm.HasListener("fetch")) continue;
                if (!Uri.TryCreate(candidate.Scope, UriKind.Absolute, out var scopeUri)) continue;
                if (!UnderScope(target, scopeUri)) continue;
                if (best is null || candidate.Scope.Length > best.Scope.Length) best = candidate;
            }
            if (best is null) return false;
            registration = best;
            return true;
        }
    }

    /// <summary>Runs the fetch event for an intercepted same-origin GET.
    /// Returns the synthetic page result (or its failure); both null means
    /// the handler did not respond and the host falls through to the
    /// checked transport.</summary>
    internal async Task<(PageFetchResult? Result, string? Failure)> InterceptAsync(PageContext context, Registration registration, Uri target, IReadOnlyList<KeyValuePair<string, string>> headers, CancellationToken cancellationToken)
    {
        WorkerScope.WorkerFetchInterception interception;
        try
        {
            interception = await registration.Realm.InterceptFetchAsync(target.AbsoluteUri, "GET", headers, cancellationToken).ConfigureAwait(false);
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
    private async Task<WorkerScope> CreateRealmAsync(PageContext context, Uri scriptUri, string source, CancellationToken cancellationToken)
    {
        WorkerScope scope;
        try
        {
            scope = WorkerScope.CreateServiceWorker(
                scriptUri.AbsoluteUri,
                PageOrigin.Serialize(scriptUri) ?? "null",
                view.WorkerNetworkBridge(context),
                CacheStore);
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
            scopes = registrations.Values.Select(r => r.Realm).ToList();
            registrations.Clear();
        }
        foreach (var scope in scopes)
            try { scope.Dispose(); }
            catch { /* teardown stays best-effort */ }
    }
}
