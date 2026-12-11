using System.Globalization;
using System.Text.RegularExpressions;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Scenarios;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Validates scenario names using declarations, never a recursive metamodel build or database.</summary>
internal static class ScenarioRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diagnostics)
    {
        // A broken declaration cannot supply a trustworthy operation context; avoid cascading scenario errors.
        if (diagnostics.Any(d => d.Severity == Severity.Error && !d.File.EndsWith(".scenarios.yaml", StringComparison.Ordinal))) return;
        var symbols = CommandRules.Symbols(model);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var scenario in model.Features[i].ScenarioSuite?.Cases ?? [])
            {
                if (!names.Add(scenario.Name)) diagnostics.Add(Diagnostic.Error(scenario.Source["name"]!, Codes.ScenarioReference,
                    $"scenario '{scenario.Name}': duplicate scenario name '{scenario.Name}'"));
                new CheckCase(model, symbols, symbols.Features[i], scenario, diagnostics).Check();
            }
        }
    }

    sealed class CheckCase(LoadedModel model, SymbolTable symbols, FeatureSymbols feature, ScenarioCase scenario, List<Diagnostic> diagnostics)
    {
        static readonly string[] ApprovalStates = ["Waiting", "Requested", "Approved", "Rejected", "Cancelled", "Skipped"];
        static readonly Regex Instant = new(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]{1,7})?)?(Z|[+-][0-9]{2}:[0-9]{2})$", RegexOptions.CultureInvariant);
        static readonly Regex PathPart = new(@"^([a-z][A-Za-z0-9]*)(\[[0-9]+\])?$", RegexOptions.CultureInvariant);
        sealed record Operation(EntitySymbol Entity, YMap? Inputs, FeatureSymbols? InputsFeature = null, bool Decision = false);
        readonly List<Operation> _last = [];
        void Error(YNode node, string message) => diagnostics.Add(Diagnostic.Error(node, Codes.ScenarioReference, $"scenario '{scenario.Name}': {message}"));
        static string? Text(YNode? node) => (node as YScalar)?.Value;
        static IEnumerable<string> Names(YMap? map) => map?.Entries.Select(e => e.Key.Value) ?? [];
        IEnumerable<string> Roles => ((model.Manifest?.Root as YMap)?["roles"] as YSeq)?.Items.OfType<YScalar>().Select(s => s.Value) ?? [];
        IEnumerable<string> Users => (((model.Identity?.Root as YMap)?["devIdentity"] as YMap)?["users"] as YSeq)?.Items
            .OfType<YMap>().Select(m => Text(m["name"])).OfType<string>() ?? [];

        public void Check()
        {
            if (string.IsNullOrWhiteSpace(scenario.Name)) Error(scenario.Source["name"]!, "scenario name must be nonempty");
            if (scenario.Now is { } now && (!Instant.IsMatch(now.Text) || !DateTimeOffset.TryParse(now.Text,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
                Error(now.Node, "now must be an ISO-8601 instant with Z or an explicit offset");
            Rows(scenario.Given, fixture: true);
            foreach (var step in scenario.Steps)
            {
                _last.Clear();
                Step(step);
            }
            Rows(scenario.Expect, fixture: false);
            Refusal();
        }

        EntitySymbol? Entity(YScalar at, FeatureSymbols? from = null, bool allowChild = false)
        {
            var resolved = ScenarioNames.Resolve(symbols, from ?? feature, at, "entity", f => f.Entities.Keys, Error);
            if (resolved is not { } found) return null;
            var entity = found.Feature.Entities[found.Name];
            if (!allowChild && entity.Feature.Children.TryGetValue(entity.Name, out var child))
            {
                Error(at, $"'{at.Value}' is a child of {child.Root}; child entities are reached through their root '{child.Root}'");
                return null;
            }
            return entity;
        }

        void Identity(ScenarioIdentity identity)
        {
            if (identity.User is { } user && !Users.Contains(user.Text, StringComparer.Ordinal))
                Error(user.Node, $"user '{user.Text}' is not a devIdentity user");
            if (identity.Role is { } role && (role.Text == "System" || !Roles.Contains(role.Text, StringComparer.Ordinal)))
                Error(role.Node, $"role '{role.Text}' is not a declared ordinary role");
        }

        void Step(ScenarioStep step)
        {
            Identity(step.Identity);
            if (step.Command is { } command)
            {
                var resolved = ScenarioNames.Resolve(symbols, feature, command.Node, "command",
                    f => Names(f.App?["commands"] as YMap), Error);
                if (resolved is not { } found) return;
                var body = (YMap)((YMap)found.Feature.App!["commands"]!)[found.Name]!;
                if (Text(body["kind"]) is { } kind)
                {
                    Error(command.Node, $"command '{command.Text}' has kind: {kind}; use the {kind} action shape");
                    return;
                }
                if (body["on"] is YScalar target && Entity(target, found.Feature) is { } entity)
                {
                    _last.Add(new Operation(entity, body["input"] as YMap, found.Feature));
                    Fields(step.Values, body["input"] as YMap, entity, found.Feature, false, $"command '{found.Name}' input", children: false);
                }
            }
            else if (step.Entity is { } target && Entity(target.Node) is { } entity)
            {
                _last.Add(new Operation(entity, null));
                Fields(step.Values, entity.Fields, entity, entity.Feature, false, $"entity '{entity.Name}'");
            }
            else if (step.ApprovalStep is { } approvalStep)
                _last.AddRange(DecisionContexts(approvalStep, step.Action));
        }

        void Rows(ScenarioMap map, bool fixture)
        {
            foreach (var entry in map.Entries)
            {
                if (entry.Key.Value is "Approval" or "Notification")
                {
                    if (fixture) Error(entry.Key, $"'{entry.Key.Value}' is a platform projection and cannot be seeded; use when steps");
                    else if (entry.Key.Value == "Approval")
                        foreach (var row in ((ScenarioList)entry.Value).Items.Cast<ScenarioMap>())
                        {
                            ApprovalTargets((ScenarioScalar)row["step"]!);
                            var state = (ScenarioScalar)row["state"]!;
                            if (!ApprovalStates.Contains(state.Text, StringComparer.Ordinal))
                                Error(state.Node, $"approval state '{state.Text}' is not supported; states: {string.Join(", ", ApprovalStates)}");
                        }
                    else foreach (var row in ((ScenarioList)entry.Value).Items.Cast<ScenarioMap>()) Recipient(row["to"]!);
                    continue;
                }
                if (!fixture && entry.Key.Value is "rejected" or "forbidden" or "errors") continue;
                if (!fixture && entry.Key.Value == "count")
                {
                    // add-idempotent-commands D7: entity names resolve as in other expectations; the schema checks the numbers.
                    foreach (var counted in (entry.Value as ScenarioMap)?.Entries ?? []) Entity(counted.Key);
                    continue;
                }
                if (Entity(entry.Key) is not { } entity) continue;
                foreach (var value in ((ScenarioList)entry.Value).Items)
                    Fields((ScenarioMap)value, entity.Fields, entity, entity.Feature, fixture, $"entity '{entity.Name}'", expectation: !fixture);
            }
        }

        void Fields(ScenarioMap map, YMap? fields, EntitySymbol entity, FeatureSymbols declarationFeature, bool fixture, string context, bool children = true, bool expectation = false, bool nullableParts = false)
        {
            var collections = children ? ((entity.Feature.App!["entities"] as YMap)?[entity.Name] as YMap)?["children"] as YMap : null;
            foreach (var entry in map.Entries)
            {
                var name = entry.Key.Value;
                // An assigned key is chosen by the scenario (add-record-keys): fixtures, create steps and expectations may state it.
                if (name == "id" && ReferenceEquals(fields, entity.Fields) && KeyDeclaration.Read(entity.Body) is { Assigned: true })
                {
                    if (entry.Value is not ScenarioScalar { Kind: not ScenarioScalarKind.Null })
                        Error(entry.Value.Source, $"{context} id needs the key as a scalar");
                    continue;
                }
                if (fields?[name] is YMap field)
                {
                    if (ValueObjectRules.OfField(symbols, declarationFeature, field) is { } valueObject)
                    {
                        if (entry.Value is ScenarioMap parts)
                            Fields(parts, valueObject.Fields, entity, valueObject.Feature, fixture, $"value object '{valueObject.Name}'", children: false, expectation: expectation, nullableParts: Text(field["required"]) != "true");
                        else if (fixture && entry.Value is not ScenarioScalar { Kind: ScenarioScalarKind.Null })
                            Error(entry.Value.Source, $"field '{name}' needs a nested value-object map");
                    }
                    else if (fixture) Storage(entry, field, nullableParts: nullableParts);
                    else if (expectation && Text(field["type"]) == "enum") Storage(entry, field, "expect", nullableParts);
                    continue;
                }
                if (collections?[name] is { } collection)
                {
                    var childName = collection as YScalar ?? ((YMap)collection)["entity"] as YScalar;
                    var child = childName == null ? null : Entity(childName, entity.Feature, allowChild: true);
                    if (child != null)
                    {
                        if (entry.Value is ScenarioList rows)
                            foreach (var value in rows.Items)
                            {
                                if (value is ScenarioMap row && (row.Entries.Count > 0 || !fixture && !expectation))
                                    Fields(row, child.Fields, child, child.Feature, fixture, $"entity '{child.Name}'", expectation: expectation);
                                else Error(value.Source, $"collection '{name}' needs nonempty row maps");
                            }
                        else Error(entry.Value.Source, $"collection '{name}' needs a row list");
                    }
                    continue;
                }
                Error(entry.Key, $"{context} has no field '{name}'; fields: {string.Join(", ", Names(fields).Concat(Names(collections)))}");
            }
        }

        IReadOnlyList<EntitySymbol> ApprovalTargets(ScenarioScalar step) => ApprovalDefinitions(step)
            .Select(d => ReferenceRules.Resolve(symbols, feature, (YScalar)d["on"]!, "scenario approval", null))
            .OfType<EntitySymbol>().Distinct().ToArray();

        IEnumerable<Operation> DecisionContexts(ScenarioScalar step, ScenarioAction action)
        {
            foreach (var definition in ApprovalDefinitions(step))
            {
                var entity = ReferenceRules.Resolve(symbols, feature, (YScalar)definition["on"]!, "scenario approval", null);
                if (entity == null) continue;
                var completion = definition[action == ScenarioAction.Approve ? "onApproved" : "onRejected"];
                var reference = completion as YScalar ?? (completion as YMap)?["command"] as YScalar;
                if (reference == null)
                {
                    yield return new Operation(entity, null, Decision: true);
                    continue;
                }
                // Production approval validation already checked this command. Keep its declaration feature:
                // its input references need not be local to the target entity or the approval's feature.
                var dot = reference.Value.IndexOf('.');
                var declaration = dot < 0 ? feature : symbols.Find(reference.Value[..dot])!;
                var name = dot < 0 ? reference.Value : reference.Value[(dot + 1)..];
                var command = (YMap)((YMap)declaration.App!["commands"]!)[name]!;
                yield return new Operation(entity, command["input"] as YMap, declaration, Decision: true);
            }
        }

        IReadOnlyList<YMap> ApprovalDefinitions(ScenarioScalar step)
        {
            var definitions = (feature.App?["approvals"] as YMap)?.Entries.Select(e => (YMap)e.Value).ToArray() ?? [];
            var names = definitions.SelectMany(d => ((YSeq)d["steps"]!).Items.Cast<YMap>().Select(s => Text(s["name"])!))
                .Distinct(StringComparer.Ordinal).ToArray();
            if (!names.Contains(step.Text, StringComparer.Ordinal))
            {
                var suggestion = ReferenceRules.Suggest(step.Text, names);
                Error(step.Node, $"approval step '{step.Text}' was not found in {feature.Qualifier}" +
                    (suggestion == null ? $"; steps: {string.Join(", ", names)}" : $"; did you mean '{suggestion}'?"));
                return [];
            }
            return definitions.Where(d => ((YSeq)d["steps"]!).Items.Cast<YMap>().Any(s => Text(s["name"]) == step.Text)).ToArray();
        }

        void Recipient(ScenarioValue value)
        {
            if (value is ScenarioScalar user)
            {
                if (!Users.Contains(user.Text, StringComparer.Ordinal)) Error(user.Node, $"user '{user.Text}' is not a devIdentity user");
                return;
            }
            var role = (ScenarioScalar)((ScenarioMap)value)["role"]!;
            if (role.Text == "System" || !Roles.Contains(role.Text, StringComparer.Ordinal))
                Error(role.Node, $"role '{role.Text}' is not a declared ordinary role");
            else if (!scenario.Steps.Any(s => s.Identity.Role?.Text == role.Text))
                Error(role.Node, $"notification recipient role '{role.Text}' is not used as a step role in this case");
        }

        void Refusal()
        {
            var expect = scenario.Expect;
            if (expect["rejected"] != null && expect["forbidden"] is { } forbidden)
                Error(forbidden.Source, "rejected and forbidden are mutually exclusive");
            if (expect["rejected"] is { } rejected && expect["errors"] == null)
                Error(rejected.Source, "rejected: true requires errors");
            if (expect["errors"] is not ScenarioList errors) return;
            if (expect["rejected"] == null)
            {
                Error(errors.Source, "errors requires rejected: true");
                return;
            }
            if (_last.Count == 0) return; // The action context was already reported; do not guess its fields/rules.
            foreach (var selector in errors.Items.Cast<ScenarioMap>())
            {
                if (selector["rule"] is ScenarioScalar rule) Rule(rule);
                if (selector["field"] is ScenarioScalar field)
                {
                    var failures = _last.Select(o => ErrorPath(o, field.Text)).ToArray();
                    if (failures.All(f => f != null)) Error(field.Node, failures[0]!);
                }
            }
        }

        void Rule(ScenarioScalar rule)
        {
            if (rule.Text is "notAvailable" or "referenced") return;
            var resolved = ScenarioNames.Resolve(symbols, feature, rule.Node, "rule",
                f => Names(f.App?["contracts"] as YMap), Error);
            if (resolved is not { } found) return;
            var body = (YMap)((YMap)found.Feature.App!["contracts"]!)[found.Name]!;
            var input = body["input"] is YScalar at ? ReferenceRules.Resolve(symbols, found.Feature, at, "scenario rule", null) : null;
            var entities = _last.SelectMany(o => new[] { o.Entity.QualifiedName }.Concat(o.Entity.Feature.Children
                .Where(e => e.Value.Root == o.Entity.Name).Select(e => o.Entity.Feature.Entities[e.Key].QualifiedName))).ToHashSet(StringComparer.Ordinal);
            if (Text(body["kind"]) != "rule" || input == null || !entities.Contains(input.QualifiedName))
                Error(rule.Node, $"'{rule.Text}' is not an applicable rule for the final action's entity or descendants");
        }

        string? ErrorPath(Operation operation, string path)
        {
            if (operation.Decision && path is "comment" or "decision") return null;
            var entity = operation.Entity;
            var fields = entity.Fields;
            var declarationFeature = entity.Feature;
            var allowCollections = true;
            var context = $"entity '{entity.Name}'";
            var parts = path.Split('.');
            for (var i = 0; i < parts.Length; i++)
            {
                var match = PathPart.Match(parts[i]);
                if (!match.Success) return $"field path '{path}' is not a field/part/collection path";
                var name = match.Groups[1].Value;
                var indexed = match.Groups[2].Success;
                if (i == 0 && operation.Inputs?[name] is YMap)
                {
                    fields = operation.Inputs;
                    declarationFeature = operation.InputsFeature ?? entity.Feature;
                    allowCollections = false;
                    context = "command input";
                }
                var collections = allowCollections ? ((entity.Feature.App!["entities"] as YMap)?[entity.Name] as YMap)?["children"] as YMap : null;
                // The key of an entity with a declared id may be named by an error (add-record-keys), e.g. a duplicate assigned key.
                if (name == "id" && i == parts.Length - 1 && !indexed && ReferenceEquals(fields, entity.Fields)
                    && KeyDeclaration.Read(entity.Body) is { IsDefault: false })
                    return null;
                if (fields?[name] is YMap field && !indexed)
                {
                    if (i == parts.Length - 1) return null;
                    if (ValueObjectRules.OfField(symbols, declarationFeature, field) is { } valueObject)
                    {
                        fields = valueObject.Fields;
                        declarationFeature = valueObject.Feature;
                        allowCollections = false;
                        context = $"value object '{valueObject.Name}'";
                        continue;
                    }
                    if (field["ref"] is YScalar reference && ReferenceRules.Resolve(symbols, declarationFeature, reference, "scenario field", null) is { } target)
                    {
                        entity = target;
                        fields = target.Fields;
                        declarationFeature = target.Feature;
                        allowCollections = true;
                        context = $"entity '{entity.Name}'";
                        continue;
                    }
                    return $"field path '{path}' continues after scalar field '{name}'";
                }
                if (collections?[name] is { } collection)
                {
                    if (i == parts.Length - 1) return null;
                    var childName = collection as YScalar ?? (YScalar)((YMap)collection)["entity"]!;
                    var child = ReferenceRules.Resolve(symbols, entity.Feature, childName, "scenario child", null)!;
                    entity = child;
                    fields = child.Fields;
                    declarationFeature = child.Feature;
                    allowCollections = true;
                    context = $"entity '{child.Name}'";
                    continue;
                }
                return $"{context} has no field '{name}'; fields: {string.Join(", ", Names(fields).Concat(Names(collections)))}";
            }
            return null;
        }

        void Storage(ScenarioEntry entry, YMap field, string phase = "given", bool nullableParts = false)
        {
            var type = Text(field["type"]);
            var value = entry.Value as ScenarioScalar;
            var valid = false;
            if (value is { Kind: ScenarioScalarKind.Null }) valid = nullableParts || Text(field["required"]) != "true";
            else if (value != null)
            {
                var text = value.Text;
                valid = field["ref"] != null ? value.Kind is ScenarioScalarKind.String or ScenarioScalarKind.Integer or ScenarioScalarKind.Number or ScenarioScalarKind.Boolean
                    : type switch
                    {
                        "string" => value.Kind == ScenarioScalarKind.String,
                        "enum" => value.Kind == ScenarioScalarKind.String && ((YSeq)field["values"]!).Items.OfType<YScalar>().Any(s => s.Value == text),
                        "int" => value.Kind == ScenarioScalarKind.Integer && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
                        "bool" => value.Kind == ScenarioScalarKind.Boolean,
                        "decimal" => value.Kind is ScenarioScalarKind.String or ScenarioScalarKind.Integer or ScenarioScalarKind.Number && DecimalFits(text, field),
                        "date" => value.Kind == ScenarioScalarKind.String && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                        "datetime" => value.Kind == ScenarioScalarKind.String && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _),
                        _ => false
                    };
            }
            if (!valid) Error(entry.Value.Source, $"{phase} field '{entry.Key.Value}' does not fit its {(field["ref"] == null ? type : "scalar unique-value reference")} storage type" +
                (type == "enum" ? $"; values: {string.Join(", ", ((YSeq)field["values"]!).Items.OfType<YScalar>().Select(s => s.Value))}" : ""));
        }

        static bool DecimalFits(string text, YMap field)
        {
            if (!decimal.TryParse(text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                    CultureInfo.InvariantCulture, out var number)) return false;
            var precision = int.TryParse(Text(field["precision"]), out var p) ? p : FieldDef.DefaultPrecision;
            var scale = int.TryParse(Text(field["scale"]), out var s) ? s : FieldDef.DefaultScale;
            var neededScale = (decimal.GetBits(number / 1.0000000000000000000000000000m)[3] >> 16) & 0xFF;
            var integer = decimal.Truncate(decimal.Abs(number));
            var integerDigits = integer == 0 ? 0 : integer.ToString("0", CultureInfo.InvariantCulture).Length;
            return neededScale <= scale && integerDigits <= precision - scale;
        }
    }
}
