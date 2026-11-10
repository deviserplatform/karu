namespace Karu.Metamodel;

/// <summary>
/// The user-filter operators offered per field type (ui-metadata spec, "User filters in list metadata"; design D5).
/// The effective UI publishes them as a filter's <c>ops</c>, and the query engine enforces them, so the two cannot
/// drift. Op names are the ADR-0002 names and are case-sensitive.
/// </summary>
public static class FilterOps
{
    public const string Contains = "contains";
    public const string StartsWith = "startsWith";
    public const string Eq = "eq";
    public const string Ne = "ne";
    public const string Lt = "lt";
    public const string Le = "le";
    public const string Gt = "gt";
    public const string Ge = "ge";
    public const string IsNull = "isNull";
    /// <summary>The ADR-0002 list operator; offered to views only (<see cref="ForView"/>), never to user filters.</summary>
    public const string In = "in";

    private static readonly string[] Text = [Contains, StartsWith, Eq, Ne];
    private static readonly string[] Choice = [Eq, Ne];
    private static readonly string[] Ordered = [Eq, Ne, Lt, Le, Gt, Ge];
    private static readonly string[] Single = [Eq];

    /// <summary>
    /// The ordered op names for a filter on <paramref name="field"/>: <see cref="For(FieldType, bool)"/> with the
    /// field's type and <c>required</c>.
    /// </summary>
    public static IReadOnlyList<string> For(FieldDef field) => For(field.Type, field.Required);

    /// <summary>
    /// The ordered op names for a filter on a field of <paramref name="type"/>: string <c>contains, startsWith, eq,
    /// ne</c>; enum <c>eq, ne</c>; int, decimal, date, datetime <c>eq, ne, lt, le, gt, ge</c>; bool and ref <c>eq</c>;
    /// plus <c>isNull</c> last when the field is not <paramref name="required"/>. The platform <c>id</c> offers none
    /// (it is never a user filter).
    /// </summary>
    public static IReadOnlyList<string> For(FieldType type, bool required)
    {
        string[] ops = type switch
        {
            FieldType.String => Text,
            FieldType.Enum => Choice,
            FieldType.Int or FieldType.Decimal or FieldType.Date or FieldType.DateTime => Ordered,
            FieldType.Bool or FieldType.Ref => Single,
            // A value field is filtered by its parts (For(part)), never as a whole.
            FieldType.Value => [],
            _ => [],
        };
        if (ops.Length == 0) return ops;
        return required ? ops : [.. ops, IsNull];
    }

    /// <summary>
    /// The ordered op names a view condition may use on a user filter of <paramref name="type"/> (add-views design
    /// D4), derived from <see cref="For(FieldType, bool)"/> so the two tables cannot drift: the same ops plus
    /// <c>in</c> right after <c>ne</c> wherever <c>eq</c> is offered, except for bool; a reference offers only
    /// <c>isNull</c>, and only when optional, because a view cannot write a record id.
    /// </summary>
    public static IReadOnlyList<string> ForView(FieldType type, bool required)
    {
        if (type == FieldType.Ref) return required ? [] : [IsNull];
        var ops = For(type, required);
        if (type == FieldType.Bool || !ops.Contains(Eq)) return ops;
        var list = ops.ToList();
        list.Insert(list.IndexOf(Ne) + 1, In);
        return list;
    }

    /// <summary>The ADR-0002 operator of an op name from <see cref="For"/>; false for any other text.</summary>
    public static bool TryParse(string name, out CondOp op)
    {
        (var ok, op) = name switch
        {
            Contains => (true, CondOp.Contains),
            StartsWith => (true, CondOp.StartsWith),
            Eq => (true, CondOp.Eq),
            Ne => (true, CondOp.Ne),
            Lt => (true, CondOp.Lt),
            Le => (true, CondOp.Le),
            Gt => (true, CondOp.Gt),
            Ge => (true, CondOp.Ge),
            IsNull => (true, CondOp.IsNull),
            _ => (false, default),
        };
        return ok;
    }
}
