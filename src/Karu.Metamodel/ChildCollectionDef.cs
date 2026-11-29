namespace Karu.Metamodel;

/// <summary>A child collection of an aggregate root (ADR-0009): <c>children: { addresses: CustomerAddress }</c>.</summary>
/// <param name="Name">Collection name, e.g. addresses; the record JSON key.</param>
/// <param name="Entity">Qualified child entity, e.g. Customers.CustomerAddress.</param>
/// <param name="Label">Label key <c>&lt;feature&gt;.&lt;Root&gt;.&lt;collection&gt;</c>.</param>
/// <param name="ReadonlyWhen">While true for the stored root, the collection cannot be changed; null when absent.</param>
/// <param name="Key">The child field that identifies an item in the collection (add-collection-commands D2): two live
/// items of one root never share its value; null when the collection declares no key.</param>
public sealed record ChildCollectionDef(string Name, string Entity, Label Label, ConditionDef? ReadonlyWhen = null, string? Key = null);

/// <summary>The root and collection that own a child entity.</summary>
/// <param name="Root">Qualified root entity, e.g. Customers.Customer.</param>
/// <param name="Collection">The root's collection name, e.g. addresses.</param>
public sealed record OwnerDef(string Root, string Collection);
