namespace Karu.Data.Records;

/// <summary>A record as typed values keyed by field name (long, int, decimal, bool, string, DateOnly, DateTime,
/// <see cref="RefValue"/> or null).</summary>
public sealed class Record : Dictionary<string, object?>
{
    public Record() { }
    public Record(IDictionary<string, object?> values) : base(values) { }
}

/// <summary>Outcome of a list call: either a page of records or one error per invalid parameter.</summary>
public sealed record ListResult(IReadOnlyList<Record> Items, int Total, int Page, int Size, IReadOnlyList<FieldError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Outcome of a named query: either a page of rows or one error per invalid parameter.</summary>
public sealed record QueryResult(IReadOnlyList<QueryRow> Items, int Total, int Page, int Size, IReadOnlyList<FieldError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Outcome of a lookup: live records as <see cref="RefValue"/>s and their total, or the parameter errors.</summary>
public sealed record LookupResult(IReadOnlyList<RefValue> Items, int Total, IReadOnlyList<FieldError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Outcome of a create call: the stored record, or the field errors (nothing inserted).</summary>
public sealed record CreateResult(Record? Record, IReadOnlyList<FieldError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}
