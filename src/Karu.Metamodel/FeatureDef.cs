namespace Karu.Metamodel;

public sealed record FeatureDef(string Name, string Qualifier, IReadOnlyList<EntityDef> Entities);
