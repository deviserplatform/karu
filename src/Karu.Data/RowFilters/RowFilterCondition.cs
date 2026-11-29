using System.Text.Json;
using Karu.Metamodel;

namespace Karu.Data.RowFilters;

/// <summary>
/// Parses and validates the condition a row filter returned (add-conditions-audit-row-filter D8): the explicit JSON form
/// is read with <see cref="ConditionJson"/> against the filtered entity, so every path resolves to a stored terminal
/// field (reference chains and value parts allowed), <c>deletedAt</c>, computed-not-stored fields and whole value fields
/// are refused, and operators and values fit the field's type.
/// </summary>
internal static class RowFilterCondition
{
    /// <summary>Parses <paramref name="condition"/> against <paramref name="entity"/>; problems come back in the result.</summary>
    public static ConditionParseResult Parse(AppModel model, EntityDef entity, JsonElement condition) =>
        ConditionJson.Parse(condition, path => FieldOf(model, entity, path));

    /// <summary>The terminal field a path reaches from <paramref name="entity"/>, or null: <c>brand.name</c> walks the
    /// reference <c>brand</c> and ends at Brand's <c>name</c>; <c>billing.city</c> ends at the part. <c>deletedAt</c> is
    /// returned (as the platform field) so that <see cref="ConditionJson"/> refuses it by name.</summary>
    internal static FieldDef? FieldOf(AppModel model, EntityDef entity, string path) =>
        FieldPaths.FieldOf(model.FindEntity, entity, path);
}
