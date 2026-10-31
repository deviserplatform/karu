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

    private static readonly string[] Text = [Contains, StartsWith, Eq, Ne];
    private static readonly string[] Choice = [Eq, Ne];
    private static readonly string[] Ordered = [Eq, Ne, Lt, Le, Gt, Ge];
    private static readonly string[] Single = [Eq];

    /// <summary>
    /// The ordered op names for a filter on <paramref name="field"/>: string <c>contains, startsWith, eq, ne</c>;
    /// enum <c>eq, ne</c>; int, decimal, date, datetime <c>eq, ne, lt, le, gt, ge</c>; bool and ref <c>eq</c>; plus
    /// <c>isNull</c> last when the field is not required. The platform <c>id</c> offers none (it is never a user filter).
    /// </summary>
    public static IReadOnlyList<string> For(FieldDef field)
    {
        string[] ops = field.Type switch
        {
            FieldType.String => Text,
            FieldType.Enum => Choice,
            FieldType.Int or FieldType.Decimal or FieldType.Date or FieldType.DateTime => Ordered,
            FieldType.Bool or FieldType.Ref => Single,
            _ => [],
        };
        if (ops.Length == 0) return ops;
        return field.Required ? ops : [.. ops, IsNull];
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
