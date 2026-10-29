namespace Karu.Data.Records;

/// <summary>A reference value as read (entity-references spec): the target's id and its display text. JSON:
/// <c>{ "id": n, "display": "..." }</c> (<see cref="RecordJson.Format"/>).</summary>
public sealed record RefValue(long Id, string Display);
