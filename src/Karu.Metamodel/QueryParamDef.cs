namespace Karu.Metamodel;

/// <summary>A typed parameter of a query (design D3). <paramref name="Field"/> is a synthetic field that carries the
/// parameter's type (and <see cref="FieldDef.Target"/> for a <c>ref</c> parameter), the column <c>Naming</c> of the
/// name, and the label <c>&lt;feature&gt;.queries.&lt;Query&gt;.params.&lt;name&gt;</c> with text such as "Max price".</summary>
/// <param name="Name">The parameter name (camelCase), as written in <c>{ param: name }</c> and as <c>@name</c> in sql files.</param>
/// <param name="Field">The synthetic field carrying type, reference target and label.</param>
/// <param name="Required">True when callers must give the parameter.</param>
public sealed record QueryParamDef(string Name, FieldDef Field, bool Required);
