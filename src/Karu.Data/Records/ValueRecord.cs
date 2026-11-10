using System.Collections.ObjectModel;

namespace Karu.Data.Records;

/// <summary>Ordered, read-only typed parts of a value-object field. A null field value represents all-null storage.</summary>
public sealed class ValueRecord : ReadOnlyDictionary<string, object?>
{
    public ValueRecord(IEnumerable<KeyValuePair<string, object?>> parts)
        : base(new Dictionary<string, object?>(parts.ToDictionary(p => p.Key, p => p.Value), StringComparer.Ordinal)) { }
}
