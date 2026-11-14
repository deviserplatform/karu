namespace Karu.Tests;

/// <summary>A <see cref="TimeProvider"/> for tests: <see cref="GetUtcNow"/> returns the value last given to <see cref="Set(DateTimeOffset)"/>
/// moved by <see cref="Advance"/>; timers are real (delegated to <see cref="TimeProvider.System"/>), so they fire in real time.</summary>
public sealed class TestClock : TimeProvider
{
    private readonly object _gate = new();
    private DateTimeOffset _now;

    public TestClock() : this(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)) { }
    public TestClock(DateTimeOffset utcNow) => _now = utcNow.ToUniversalTime();
    public TestClock(DateTime utcNow) => _now = ToUtc(utcNow);

    /// <summary>The current test time as a UTC <see cref="DateTime"/> (Kind Utc).</summary>
    public DateTime UtcNow => GetUtcNow().UtcDateTime;

    public void Set(DateTimeOffset utcNow) { lock (_gate) _now = utcNow.ToUniversalTime(); }
    /// <summary>A Local or Unspecified value is refused so a test never silently shifts the time.</summary>
    public void Set(DateTime utcNow) { var value = ToUtc(utcNow); lock (_gate) _now = value; }
    public void Advance(TimeSpan by) { lock (_gate) _now += by; }

    public override DateTimeOffset GetUtcNow() { lock (_gate) return _now; }
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        System.CreateTimer(callback, state, dueTime, period);

    private static DateTimeOffset ToUtc(DateTime value) => value.Kind == DateTimeKind.Utc
        ? new DateTimeOffset(value)
        : throw new ArgumentException("The test clock takes UTC times.", nameof(value));
}
