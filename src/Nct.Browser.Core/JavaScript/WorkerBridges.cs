namespace Nct.Browser.Core.JavaScript;

/// <summary>A worker script load the host refused, in page-visible terms
/// (the DOMException name the bindings raise).</summary>
public sealed record WorkerBridgeFailure(string Name, string Message);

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
