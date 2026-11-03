using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing;

/// <summary>The outcome of <see cref="ExtensionTestHost.Dispatch"/> (add-handlers-and-events design D9): valid exactly
/// when the subscriber did not refuse. <see cref="Writes"/> holds its writes in order as <see cref="CreateWrite"/> and
/// <see cref="RunWrite"/> with qualified names and typed values (references as <see cref="long"/> ids), read back from the
/// invocation's JSON; empty on a refusal. <see cref="Refusal"/> is the refusal message, null when valid.</summary>
public sealed record SubscriberOutcome(bool Valid, IReadOnlyList<SubscriberWrite> Writes, string? Refusal);
