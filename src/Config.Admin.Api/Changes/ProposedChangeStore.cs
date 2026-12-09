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
/// recycle loses every change (the agent previews again).
/// </summary>
public sealed class ProposedChangeStore : IDisposable
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, ProposedChange> _changes = new(StringComparer.Ordinal);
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

    /// <summary>Stores the change with a new id, <see cref="ProposedChange.CreatedUtc"/> = now and the expiry; returns the stored value.</summary>
    public ProposedChange Add(ProposedChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var now = _time.GetUtcNow().UtcDateTime;
        while (true)
        {
            var stored = change with { ChangeId = NewId(), CreatedUtc = now, ExpiresUtc = now + Ttl };
            if (_changes.TryAdd(stored.ChangeId, stored))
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
        if (string.IsNullOrEmpty(changeId) || !_changes.TryRemove(changeId, out var change))
            return null;
        if (change.Owner != owner || nowUtc >= change.ExpiresUtc)
            return null;
        return change;
    }

    /// <summary>Drops every change of the owner, whatever its generation.</summary>
    public void DropForOwner(OwnerKind kind, string id)
    {
        foreach (var (key, change) in _changes)
            if (change.Owner.Kind == kind && string.Equals(change.Owner.Id, id, StringComparison.OrdinalIgnoreCase))
                _changes.TryRemove(new KeyValuePair<string, ProposedChange>(key, change));
    }

    /// <summary>Removes every expired change (the timer calls it every <see cref="SweepInterval"/>).</summary>
    public void Sweep()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        foreach (var (key, change) in _changes)
            if (now >= change.ExpiresUtc)
                _changes.TryRemove(new KeyValuePair<string, ProposedChange>(key, change));
    }

    public void Dispose()
    {
        if (_tokenEvents != null)
            _tokenEvents.TokenInvalidated -= OnTokenInvalidated;
        _sweepTimer.Dispose();
    }

    private void OnTokenInvalidated(Guid tokenId) => DropForOwner(OwnerKind.Token, tokenId.ToString());

    private static string NewId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
}
