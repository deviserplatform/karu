using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;
using Karu.Shared;

namespace Karu.Model.Scenarios;

/// <summary>Parses only trustworthy, schema-valid YAML. Semantic name validation is a separate model rule.</summary>
public static class ScenarioParser
{
    static readonly Lazy<SchemaCheck> Schemas = new(() => new SchemaCheck());

    public static ScenarioSuite? Parse(YamlFile file, List<Diagnostic> diagnostics)
    {
        if (diagnostics.Any(d => d.File == file.Path && d.Severity == Severity.Error)) return null;
        diagnostics.AddRange(Schemas.Value.Validate(file, SchemaCheck.Scenarios));
        if (file.Root is not YMap root || diagnostics.Any(d => d.File == file.Path && d.Severity == Severity.Error)) return null;
        var cases = ((YSeq)root["scenarios"]!).Items.Cast<YMap>().Select(ParseCase).ToArray();
        return new ScenarioSuite(file.Path, Array.AsReadOnly(cases));
    }

    static ScenarioCase ParseCase(YMap source)
    {
        var steps = source["when"] is YSeq list ? list.Items : [source["when"]!];
        return new ScenarioCase(((YScalar)source["name"]!).Value, source,
            source["now"] is YScalar now ? Scalar(now) : null, Map((YMap)source["given"]!),
            Array.AsReadOnly(steps.Cast<YMap>().Select(ParseStep).ToArray()), Map((YMap)source["expect"]!));
    }

    static ScenarioStep ParseStep(YMap source)
    {
        var actor = (YMap)source["as"]!;
        var identity = new ScenarioIdentity(actor, actor["user"] is YScalar user ? Scalar(user) : null,
            actor["role"] is YScalar role ? Scalar(role) : null);
        var action = source.Entries.First(e => e.Key.Value is "command" or "create" or "update" or "delete" or "approve" or "reject").Key.Value;
        var kind = action switch
        {
            "command" => ScenarioAction.Command,
            "create" => ScenarioAction.Create,
            "update" => ScenarioAction.Update,
            "delete" => ScenarioAction.Delete,
            "approve" => ScenarioAction.Approve,
            _ => ScenarioAction.Reject
        };
        var body = kind is ScenarioAction.Create or ScenarioAction.Approve or ScenarioAction.Reject ? (YMap)source[action]! : source;
        ScenarioScalar? Get(string key) => body[key] is YScalar scalar ? Scalar(scalar) : null;
        var selector = kind switch
        {
            ScenarioAction.Command => Get("on"),
            ScenarioAction.Update or ScenarioAction.Delete => Get(action),
            ScenarioAction.Approve or ScenarioAction.Reject => Get("record"),
            _ => null
        };
        var values = body[kind == ScenarioAction.Command ? "input" : "set"] as YMap;
        // An omitted command input has the action location, but contains no fabricated user data.
        values ??= new YMap { File = source.File, Line = source.Line, Col = source.Col };
        return new ScenarioStep(kind, source, identity, Get("entity"), Get("command"), selector, Get("step"),
            Map(values), Get("comment")?.Text ?? "");
    }

    static ScenarioValue Value(YNode node) => node switch
    {
        YMap map => Map(map),
        YSeq list => new ScenarioList(list, Array.AsReadOnly(list.Items.Select(Value).ToArray())),
        YScalar scalar => Scalar(scalar),
        _ => throw new ArgumentException("Unknown YAML node.", nameof(node))
    };

    static ScenarioMap Map(YMap map) => new(map,
        Array.AsReadOnly(map.Entries.Select(e => new ScenarioEntry(e.Key, Value(e.Value))).ToArray()));

    static ScenarioScalar Scalar(YScalar scalar) => new(scalar, ModelYamlReader.ClassifyScalar(scalar.Value, scalar.Style, scalar.Tag) switch
    {
        ModelYamlScalarKind.Null => ScenarioScalarKind.Null,
        ModelYamlScalarKind.Boolean => ScenarioScalarKind.Boolean,
        ModelYamlScalarKind.Integer => ScenarioScalarKind.Integer,
        ModelYamlScalarKind.Float => ScenarioScalarKind.Number,
        _ => ScenarioScalarKind.String
    });
}
