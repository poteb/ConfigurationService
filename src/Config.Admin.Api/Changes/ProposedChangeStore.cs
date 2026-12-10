using System.Collections.Concurrent;
using System.Security.Cryptography;
using pote.Config.Admin.Api.Auth;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// The in-memory store of Proposed Changes (spec: Proposed Change → Store), a singleton. Key = a random 128-bit
/// change id. A change is consumed once: <see cref="TryConsume"/> removes it first and checks the owner and the
/// expiry on the removed value, so a change is gone whatever the result, and of two parallel calls exactly one gets
/// it. Absolute TTL <see cref="Ttl"/>; a timer sweeps expired entries every <see cref="SweepInterval"/>. Invalidating a
/// token (<see cref="ITokenEvents.TokenInvalidated"/>: regenerate, revoke) drops its changes; a change stored later by
/// a preview that was in flight still carries the old generation, so the new value cannot consume it. An app-pool
/// recycle loses every change (the agent previews again). An owner (kind and id, any generation) holds at most
/// <see cref="MaxPendingPerOwner"/> changes: <see cref="Add"/> drops that owner's oldest beyond it.
/// </summary>
public sealed class ProposedChangeStore : IDisposable
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);
    public const int MaxPendingPerOwner = 20;

    private readonly ConcurrentDictionary<string, Entry> _changes = new(StringComparer.Ordinal);
    private readonly object _addLock = new();
    private long _sequence;
    private readonly TimeProvider _time;
    private readonly ITokenEvents? _tokenEvents;
    private readonly ITimer _sweepTimer;

    public ProposedChangeStore(TimeProvider time, ITokenEvents? tokenEvents = null)
    {
        _time = time;
        _tokenEvents = tokenEvents;
        if (_tokenEvents != null)
            _tokenEvents.TokenInvalidated += OnTokenInvalidated;
        _sweepTimer = time.CreateTimer(_ => Sweep(), null, SweepInterval, SweepInterval);
    }

    /// <summary>The number of stored changes (expired ones included until the next sweep).</summary>
    public int Count => _changes.Count;

    /// <summary>
    /// Stores the change with a new id, <see cref="ProposedChange.CreatedUtc"/> = now and the expiry; returns the stored
    /// value. Then drops the owner's oldest changes beyond <see cref="MaxPendingPerOwner"/>.
    /// </summary>
    public ProposedChange Add(ProposedChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var now = _time.GetUtcNow().UtcDateTime;
        lock (_addLock)
        {
            ProposedChange stored;
            while (true)
            {
                stored = change with { ChangeId = NewId(), CreatedUtc = now, ExpiresUtc = now + Ttl };
                if (_changes.TryAdd(stored.ChangeId, new Entry(stored, ++_sequence)))
                    break;
            }

            var ofOwner = _changes.Where(e => SameOwner(e.Value.Change.Owner, stored.Owner.Kind, stored.Owner.Id))
                .OrderByDescending(e => e.Value.Sequence)
                .Skip(MaxPendingPerOwner)
                .ToList();
            foreach (var oldest in ofOwner)
                _changes.TryRemove(oldest);

            return stored;
        }
    }

    /// <summary>
    /// Removes the change and returns it when <paramref name="owner"/> (kind, id and generation) owns it and it has
    /// not expired at <paramref name="nowUtc"/>; otherwise <c>null</c>, the same as for an unknown id.
    /// </summary>
    public ProposedChange? TryConsume(string changeId, ChangeOwner owner, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (string.IsNullOrEmpty(changeId) || !_changes.TryRemove(changeId, out var entry))
            return null;
        var change = entry.Change;
        if (change.Owner != owner || nowUtc >= change.ExpiresUtc)
            return null;
        return change;
    }

    /// <summary>Drops every change of the owner, whatever its generation.</summary>
    public void DropForOwner(OwnerKind kind, string id)
    {
        foreach (var pair in _changes)
            if (SameOwner(pair.Value.Change.Owner, kind, id))
                _changes.TryRemove(pair);
    }

    /// <summary>Removes every expired change (the timer calls it every <see cref="SweepInterval"/>).</summary>
    public void Sweep()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        foreach (var pair in _changes)
            if (now >= pair.Value.Change.ExpiresUtc)
                _changes.TryRemove(pair);
    }

    public void Dispose()
    {
        if (_tokenEvents != null)
            _tokenEvents.TokenInvalidated -= OnTokenInvalidated;
        _sweepTimer.Dispose();
    }

    private void OnTokenInvalidated(Guid tokenId) => DropForOwner(OwnerKind.Token, tokenId.ToString());

    private static bool SameOwner(ChangeOwner owner, OwnerKind kind, string id) =>
        owner.Kind == kind && string.Equals(owner.Id, id, StringComparison.OrdinalIgnoreCase);

    /// <summary>A stored change and its insertion order (the oldest has the lowest <see cref="Sequence"/>).</summary>
    private sealed record Entry(ProposedChange Change, long Sequence);

    private static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
}
