using Karu.Extensions.Sdk;

namespace Karu.Data.Records;

/// <summary>A reference value as read (entity-references spec): the target's id and its display text. JSON:
/// <c>{ "id": n, "display": "..." }</c> for an integer key and <c>{ "id": "...", "display": "..." }</c> for a uuid or
/// string key (<see cref="RecordJson.Format"/>). The property keeps the name <c>Id</c>; an integer id converts
/// implicitly.</summary>
public sealed record RefValue(RecordKey Id, string Display);
