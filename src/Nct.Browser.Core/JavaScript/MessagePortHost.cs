// Structured clone as a MESSAGING transport (Workers Remainder surface 3).
//
// WHATWG HTML §2.7 (structured-data) + §9.4 (web-messaging), Living Standard
// as fetched 2026-12-10. Two halves:
//
//  1. CodecSource: realm-agnostic script implementing __nctEncode (value +
//     transfer options -> envelope JSON string) and __nctDecode (envelope ->
//     {v, p}). The walker mirrors the page structuredClone() acceptance set
//     (Date, RegExp, ArrayBuffer/views, Map/Set, Error+cause, Blob/File via
//     the host hook, cycles/shared refs) plus the §2.7.8 transfer rules.
//     Realm-specific leaves (Blob/File bytes, port adoption) go through
//     __nctHostEncode / __nctHostDecode / __nctPortAdopt, which each realm
//     installs for itself.
//  2. MessagePortHost: the host-side entangled-endpoint registry. Ports are
//     too cross-realm for script-held entanglement, so every MessagePort
//     wrapper is backed by an endpoint here; delivery routes through the
//     owning realm's task poster (page scheduler / worker inbox), never
//     inline across threads.
//
// A transferred port follows the spec's transfer shape: at post the source
// endpoint is detached and unregistered (a ledger maps the source id to the
// partner for receipt); at delivery the receiving realm adopts it, minting
// a fresh endpoint entangled with the partner. Posting on a transferred
// (detached) port is a silent no-op (spec §9.4.4 post steps: target null).
using System.Collections.Concurrent;

namespace Nct.Browser.Core.JavaScript;

internal static class MessagePortHost
{
    internal sealed class RealmHooks
    {
        public required Action<Action> Poster { get; init; }
        public required Action<string, string> Deliver { get; init; }
    }

    private sealed class Endpoint
    {
        public required string Id { get; init; }
        public required object Owner { get; set; }
        public string? PartnerId { get; set; }
        public bool Started { get; set; }
        public bool Closed { get; set; }
        public bool Detached { get; set; }
        public readonly Queue<string> Queue = new();
    }

    private sealed record TransferLedgerEntry(string PartnerId, object TargetOwner);

    private static readonly ConcurrentDictionary<object, RealmHooks> Realms = new();
    private static readonly ConcurrentDictionary<string, Endpoint> Endpoints = new();
    private static readonly ConcurrentDictionary<string, TransferLedgerEntry> Ledger = new();
    private static readonly object Gate = new();

    internal static void RegisterRealm(object owner, Action<Action> poster, Action<string, string> deliver)
    {
        Realms[owner] = new RealmHooks { Poster = poster, Deliver = deliver };
    }

    internal static void UnregisterRealm(object owner)
    {
        Realms.TryRemove(owner, out _);
        CloseOwnerEndpoints(owner);
    }

    internal static (string A, string B) CreatePair(object owner)
    {
        var a = NewEndpoint(owner);
        var b = NewEndpoint(owner);
        lock (Gate)
        {
            a.PartnerId = b.Id;
            b.PartnerId = a.Id;
        }
        return (a.Id, b.Id);
    }

    internal static string? TargetOf(string id)
    {
        lock (Gate)
        {
            if (!Endpoints.TryGetValue(id, out var ep) || ep.Closed || ep.Detached)
                return null;
            return ep.PartnerId;
        }
    }

    internal static bool Contains(string id)
    {
        lock (Gate) { return Endpoints.ContainsKey(id); }
    }

    internal static void Post(string id, string envelope)
    {
        Action<Action>? poster = null;
        Action<string, string>? deliver = null;
        string? partnerId = null;
        lock (Gate)
        {
            if (!Endpoints.TryGetValue(id, out var ep) || ep.Closed || ep.Detached)
                return;
            if (ep.PartnerId is not { } pid || !Endpoints.TryGetValue(pid, out var partner) || partner.Closed)
                return;
            partner.Queue.Enqueue(envelope);
            partnerId = pid;
            if (partner.Started && Realms.TryGetValue(partner.Owner, out var hooks))
            {
                poster = hooks.Poster;
                deliver = hooks.Deliver;
            }
        }
        if (poster is not null && deliver is not null && partnerId is not null)
        {
            var capturedId = partnerId;
            var capturedEnvelope = envelope;
            try { poster(() => deliver(capturedId, capturedEnvelope)); }
            catch { /* a dead realm never receives the message */ }
        }
    }

    /// <summary>Validates and effects a port transfer at post time: every
    /// source must be a live, non-detached endpoint (a closed port is
    /// detached, so it fails too). Sources are detached and unregistered;
    /// the ledger carries each source to its partner for receipt-time
    /// adoption. Returns null when any entry is not transferable this way.
    /// </summary>
    internal static List<string>? PrepareTransfer(IReadOnlyList<string> srcIds)
    {
        lock (Gate)
        {
            foreach (var src in srcIds)
            {
                if (!Endpoints.TryGetValue(src, out var ep) || ep.Closed || ep.Detached)
                    return null;
            }
            foreach (var src in srcIds)
            {
                var ep = Endpoints[src];
                var partner = ep.PartnerId;
                object targetOwner = ep.Owner;
                if (partner is not null && Endpoints.TryGetValue(partner, out var partnerEp))
                    targetOwner = partnerEp.Owner;
                Ledger[src] = new TransferLedgerEntry(partner ?? "", targetOwner);
                ep.Detached = true;
                ep.PartnerId = null;
                Endpoints.TryRemove(src, out _);
            }
            return new List<string>(srcIds);
        }
    }

    /// <summary>Receipt-time adoption in the decoding realm: consumes the
    /// ledger entry for the source id, mints a fresh endpoint owned by the
    /// adopting realm, and entangles it with the recorded partner.
    /// Returns null when the source was never transferred (stale/unknown).
    /// </summary>
    internal static string? Adopt(string srcId, object adoptingOwner)
    {
        lock (Gate)
        {
            if (!Ledger.TryRemove(srcId, out var entry))
                return null;
            var fresh = NewEndpoint(adoptingOwner);
            if (!string.IsNullOrEmpty(entry.PartnerId) && Endpoints.TryGetValue(entry.PartnerId, out var partner) && !partner.Closed)
            {
                fresh.PartnerId = partner.Id;
                partner.PartnerId = fresh.Id;
            }
            return fresh.Id;
        }
    }

    internal static void Start(string id)
    {
        List<string>? drained = null;
        Action<Action>? poster = null;
        Action<string, string>? deliver = null;
        lock (Gate)
        {
            if (!Endpoints.TryGetValue(id, out var ep) || ep.Closed)
                return;
            ep.Started = true;
            if (ep.Queue.Count > 0 && Realms.TryGetValue(ep.Owner, out var hooks))
            {
                drained = new List<string>(ep.Queue);
                ep.Queue.Clear();
                poster = hooks.Poster;
                deliver = hooks.Deliver;
            }
            else ep.Queue.Clear();
        }
        if (poster is not null && deliver is not null && drained is { Count: > 0 })
        {
            var capturedId = id;
            var captured = drained;
            try { poster(() => { foreach (var env in captured) deliver(capturedId, env); }); }
            catch { /* a dead realm never receives the message */ }
        }
    }

    internal static void Close(string id)
    {
        lock (Gate)
        {
            if (!Endpoints.TryGetValue(id, out var ep))
                return;
            ep.Closed = true;
            ep.Detached = true;
            ep.Queue.Clear();
            if (ep.PartnerId is { } pid && Endpoints.TryGetValue(pid, out var partner))
                partner.PartnerId = null;
            ep.PartnerId = null;
            Endpoints.TryRemove(id, out _);
        }
    }

    internal static void CloseOwnerEndpoints(object owner)
    {
        List<string>? owned = null;
        List<string>? ledgerSrcs = null;
        lock (Gate)
        {
            foreach (var pair in Endpoints)
            {
                if (ReferenceEquals(pair.Value.Owner, owner))
                    (owned ??= []).Add(pair.Key);
            }
            foreach (var pair in Ledger)
            {
                if (ReferenceEquals(pair.Value.TargetOwner, owner))
                    (ledgerSrcs ??= []).Add(pair.Key);
            }
            if (ledgerSrcs is not null)
            {
                foreach (var src in ledgerSrcs)
                    Ledger.TryRemove(src, out _);
            }
        }
        if (owned is not null)
        {
            foreach (var id in owned)
                Close(id);
        }
    }

    private static Endpoint NewEndpoint(object owner)
    {
        var ep = new Endpoint { Id = "port:" + Guid.NewGuid().ToString("N"), Owner = owner };
        Endpoints[ep.Id] = ep;
        return ep;
    }
}
