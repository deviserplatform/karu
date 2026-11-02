using Karu.Extensions.Sdk;
using Karu.Metamodel;
using SdkKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Extensions;

/// <summary>Maps the metamodel to the descriptors extensions see (design D7).</summary>
public static class SchemaMap
{
    /// <summary>The SDK kind of a model field type (one to one: id, string, int, decimal, bool, date, datetime, enum,
    /// ref).</summary>
    public static FieldKind Kind(FieldType type) => type switch
    {
        FieldType.Id => FieldKind.Id,
        FieldType.String => FieldKind.String,
        FieldType.Int => FieldKind.Int,
        FieldType.Decimal => FieldKind.Decimal,
        FieldType.Bool => FieldKind.Bool,
        FieldType.Date => FieldKind.Date,
        FieldType.DateTime => FieldKind.DateTime,
        FieldType.Enum => FieldKind.Enum,
        FieldType.Ref => FieldKind.Ref,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>Every field of the entity in <see cref="EntityDef.Fields"/> order (the platform id first, computed
    /// fields flagged), without the platform <c>deletedAt</c>.</summary>
    public static EntitySchema Entity(EntityDef entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return new EntitySchema(entity.QualifiedName, entity.Fields
            .Where(f => !ReferenceEquals(f, entity.DeletedAt))
            .Select(f => new FieldSchema(f.Name, Kind(f.Type), f.IsComputed)));
    }

    /// <summary>The contract with its input entity (looked up in <paramref name="model"/>) and output kind.</summary>
    public static ContractSchema Contract(ContractDef contract, AppModel model)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(model);
        var input = model.FindEntity(contract.Input)
            ?? throw new ArgumentException($"Contract '{contract.QualifiedName}' has input '{contract.Input}', which the model does not declare.", nameof(contract));
        return new ContractSchema(contract.QualifiedName, Kind(contract.Kind), Entity(input),
            contract.Output is { } output ? Kind(output) : null);
    }

    /// <summary>The SDK's contract kind for the metamodel's.</summary>
    public static SdkKind Kind(Karu.Metamodel.ContractKind kind) =>
        kind == Karu.Metamodel.ContractKind.Calculation ? SdkKind.Calculation : SdkKind.Rule;
}
