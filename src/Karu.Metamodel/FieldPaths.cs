namespace Karu.Metamodel;

/// <summary>Walks a field path (<c>brand.name</c>, <c>customer.billing.city</c>) from an entity through its references,
/// shared by the row filter check, the metamodel builder (snapshots) and the runtime.</summary>
public static class FieldPaths
{
    /// <summary>The field of every segment of <paramref name="path"/> from <paramref name="entity"/>, or null when the path
    /// does not resolve: each segment before the last is a reference (followed to its target, found with
    /// <paramref name="find"/>), except that a value field is followed by exactly one part, which ends the path.
    /// <c>deletedAt</c> resolves (as the platform field) only as the last segment.</summary>
    public static IReadOnlyList<FieldDef>? Steps(Func<string, EntityDef?> find, EntityDef entity, string path)
    {
        var segments = path.Split('.');
        var steps = new List<FieldDef>(segments.Length);
        var current = entity;
        for (var i = 0; i < segments.Length; i++)
        {
            var last = i == segments.Length - 1;
            if (segments[i] == current.DeletedAt.Name)
            {
                if (!last) return null;
                steps.Add(current.DeletedAt);
                return steps;
            }
            var field = current.Field(segments[i]);
            if (field is null) return null;
            steps.Add(field);
            if (field.Type == FieldType.Value)
            {
                if (last) return steps;
                if (i != segments.Length - 2 || field.Part(segments[i + 1]) is not { } part) return null;
                steps.Add(part);
                return steps;
            }
            if (last) return steps;
            if (field.Type != FieldType.Ref || field.Target is null) return null;
            current = find(field.Target.QualifiedName);
            if (current is null) return null;
        }
        return null;
    }

    /// <summary>The terminal field a path reaches from <paramref name="entity"/>, or null: <c>brand.name</c> walks the
    /// reference <c>brand</c> and ends at Brand's <c>name</c>; <c>billing.city</c> ends at the part; a whole value field
    /// (<c>billing</c>) and <c>deletedAt</c> are returned as they are, so that callers refuse them by name.</summary>
    public static FieldDef? FieldOf(Func<string, EntityDef?> find, EntityDef entity, string path) =>
        Steps(find, entity, path) is { Count: > 0 } steps ? steps[^1] : null;
}
