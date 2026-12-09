namespace Nct.Browser.Core.JavaScript;

/// <summary>A worker script load the host refused, in page-visible terms
/// (the DOMException name the bindings raise).</summary>
public sealed record WorkerBridgeFailure(string Name, string Message);

/// <summary>Page-side information about a service-worker registration,
/// as the view resolved it (scope identity, script URL, lifecycle state).
/// Changed marks an update that installed a new version (fires updatefound).</summary>
public sealed record WorkerRegistrationInfo(string Scope, string ScriptUrl, string State, bool Changed = false);

/// <summary>
/// The page's dedicated-worker surface, implemented by the host (the page
/// view) for one page context: the bindings' Worker constructor creates a
/// worker here so script fetching, origin checks, the separate script
/// context and the page lifetime stay with the context that owns them —
/// the bindings never fetch or own a worker runtime directly. Worker-to-page
/// messages are delivered back through
/// <see cref="JavaScriptCoreEngine.DispatchWorkerMessage"/>.
/// </summary>
public interface IWorkerBridge
{
    /// <summary>Starts a dedicated worker for the given absolute script URL.
    /// Returns the worker id. The script loads asynchronously; load or
    /// evaluation failures surface as an error event on the page's Worker
    /// object, never as an exception here.</summary>
    string CreateWorker(string scriptUrl);

    /// <summary>Queues a page-to-worker message (already serialized with the
    /// page realm's JSON serialization; null carries an undefined value).
    /// Dropped when the worker is gone.</summary>
    void PostToWorker(string workerId, string? dataJson);

    /// <summary>Terminates the worker: its thread stops, its context is
    /// disposed, pending work is dropped and no further message or error
    /// event fires.</summary>
    void TerminateWorker(string workerId);
}

/// <summary>
/// The page's service-worker surface, implemented by the host for the view:
/// registrations outlive any one page context (they are scoped, not
/// page-bound), so this bridge is view-wide while <see cref="IWorkerBridge"/>
/// is per-context. The bindings' navigator.serviceWorker object calls here;
/// lifecycle dispatch and fetch interception happen in the host.
/// </summary>
public interface IServiceWorkerBridge
{
    /// <summary>Registers a service worker: the completion carries the
    /// registration (already installed and activated) or the refusal
    /// (SecurityError for cross-origin or non-trustworthy scope, TypeError
    /// for fetch/evaluation failures). Invoked on the engine's task queue,
    /// never inline.</summary>
    void Register(string scriptUrl, string scope, Action<WorkerRegistrationInfo?, WorkerBridgeFailure?> completion);

    /// <summary>Re-fetches and re-installs the registration covering the
    /// scope; the completion carries the refreshed registration (Changed
    /// marks a newly installed version), or the failure. Unknown scopes
    /// fail with an InvalidStateError. A byte-identical script resolves the
    /// same registration without running the lifecycle.</summary>
    void Update(string scope, Action<WorkerRegistrationInfo?, WorkerBridgeFailure?, bool> completion);

    /// <summary>Removes the registration covering the scope; unknown scopes
    /// answer false without failing.</summary>
    void Unregister(string scope, Action<bool, WorkerBridgeFailure?> completion);

    /// <summary>The active registration controlling the given page URL,
    /// or null when the page is uncontrolled.</summary>
    WorkerRegistrationInfo? ControllerFor(string pageUrl);

    /// <summary>The lifecycle state of the registration covering the scope
    /// ("activated", "installing", "installed", "activating" or "redundant"),
    /// or null when no registration covers it.</summary>
    string? RegistrationState(string scope);

    /// <summary>The registration covering the exact scope, or null when
    /// none does. Synchronous: answers from the host's registration set.</summary>
    WorkerRegistrationInfo? LookupRegistration(string scope);

    /// <summary>Every current registration, in scope order. Synchronous:
    /// answers from the host's registration set.</summary>
    IReadOnlyList<WorkerRegistrationInfo> ListRegistrations();
}
