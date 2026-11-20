namespace Karu.Scenarios;

/// <summary>The case's immutable business clock. No scheduler, timer advancement or ambient local timezone.</summary>
public sealed class FixedScenarioTimeProvider : TimeProvider
{
    public static DateTimeOffset DefaultNow { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    readonly DateTimeOffset _now;

    public FixedScenarioTimeProvider(DateTimeOffset? now = null) => _now = (now ?? DefaultNow).ToUniversalTime();
    public override DateTimeOffset GetUtcNow() => _now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
