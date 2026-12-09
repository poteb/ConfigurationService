using System;
using System.Threading;

namespace pote.Config.UnitTests.Changes;

/// <summary>
/// A test clock: the real time plus an offset that a test moves forward with <see cref="Advance"/>. Timers are the
/// system timers (<see cref="TimeProvider.CreateTimer"/> is not overridden). Thread-safe.
/// </summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private long _offsetTicks;

    public void Advance(TimeSpan by) => Interlocked.Add(ref _offsetTicks, by.Ticks);

    public void Reset() => Interlocked.Exchange(ref _offsetTicks, 0);

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow().AddTicks(Interlocked.Read(ref _offsetTicks));
}
