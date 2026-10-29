using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// One row of a named query: typed values keyed by path (<c>id</c>, <c>name</c>, <c>brand.name</c>), in select
/// order. <see cref="Fields"/> holds each path's terminal field, which sets its JSON format; a selected reference
/// field holds a <see cref="RefValue"/>. A path through an unset reference is null.
/// </summary>
public sealed class QueryRow : Dictionary<string, object?>
{
    private readonly Dictionary<string, FieldDef> _fields = new(StringComparer.Ordinal);

    public QueryRow() : base(StringComparer.Ordinal) { }

    public IReadOnlyDictionary<string, FieldDef> Fields => _fields;

    public void Set(string path, FieldDef field, object? value)
    {
        _fields[path] = field;
        this[path] = value;
    }
}
