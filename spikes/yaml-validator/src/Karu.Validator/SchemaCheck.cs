using Newtonsoft.Json.Linq;
using NJsonSchema;
using NJsonSchema.Validation;

namespace Karu.Validator;

/// <summary>Runs NJsonSchema over the JSON view of a YAML file and maps every error back to YAML line/column.</summary>
public sealed class SchemaCheck
{
    readonly Dictionary<string, JsonSchema> _schemas = new();

    public SchemaCheck(string schemaDir)
    {
        foreach (var name in new[] { "manifest", "app", "ui" })
            _schemas[name] = JsonSchema.FromFileAsync(Path.Combine(schemaDir, name + ".schema.json")).GetAwaiter().GetResult();
    }

    public static string DefaultSchemaDir()
    {
        // Schemas are copied next to the binary; fall back to walking up to the spike's schemas/ folder.
        var dir = Path.Combine(AppContext.BaseDirectory, "schemas");
        return Directory.Exists(dir) ? dir : throw new DirectoryNotFoundException(dir);
    }

    public IEnumerable<Diagnostic> Validate(YamlFile file, string schemaName)
    {
        if (file.Json == null) yield break;
        var validator = new JsonSchemaValidator();
        var errors = validator.Validate(file.Json, _schemas[schemaName]);
        var seen = new HashSet<string>();
        foreach (var e in Flatten(errors))
        {
            var d = ToDiagnostic(e, file);
            if (d.Code != "SKIP" && seen.Add(d.ToString())) yield return d;
        }
    }

    // ---- oneOf / anyOf reduction: report only the branch that came closest to matching ----

    static IEnumerable<ValidationError> Flatten(IEnumerable<ValidationError> errors)
    {
        foreach (var e in errors)
        {
            if (e is ChildSchemaValidationError c && e.Kind is ValidationErrorKind.NotOneOf or ValidationErrorKind.NotAnyOf)
            {
                var branches = c.Errors.Values.Select(v => Flatten(v).ToList()).ToList();
                if (branches.Count == 0 || branches.Any(b => b.Count == 0))
                {
                    // Either no branch information, or several branches matched (oneOf ambiguity).
                    yield return e;
                    continue;
                }
                // "A field needs either type or ref": every branch only misses one required key on the same object.
                if (branches.All(b => b.Count == 1 && b[0].Kind == ValidationErrorKind.PropertyRequired))
                {
                    yield return new ValidationError(ValidationErrorKind.PropertyRequired,
                        string.Join("|", branches.Select(b => b[0].Property)), e.Path, e.Token, e.Schema);
                    continue;
                }
                var best = branches.OrderBy(br => Score(br, e.Token)).First();
                foreach (var b in best) yield return b;
            }
            else if (e is ChildSchemaValidationError c2 && c2.Errors.Count > 0)
            {
                foreach (var b in Flatten(c2.Errors.Values.SelectMany(v => v))) yield return b;
            }
            else yield return e;
        }
    }

    // Lower is closer. Only errors on the instance itself or its direct keys say "wrong form"; an error deeper down means
    // the form matched and something inside it is wrong, so it costs little. Without this, a typo inside 'all: [...]'
    // would make the shorthand form look closest ("'all' is not a valid field name").
    static int Score(List<ValidationError> branch, JToken? instance) =>
        branch.Sum(err => Depth(err.Token, instance) > 1 ? 1 : err.Kind switch
        {
            // 'op' acts as the discriminator of the condition forms: a branch whose op does not fit is the wrong form.
            ValidationErrorKind.NotInEnumeration when Key(err.Token) == "op" => 50,
            ValidationErrorKind.NoAdditionalPropertiesAllowed => 20,
            ValidationErrorKind.ObjectExpected or ValidationErrorKind.ArrayExpected => 10,
            ValidationErrorKind.PropertyRequired => 3,
            ValidationErrorKind.StringExpected or ValidationErrorKind.NumberExpected or ValidationErrorKind.BooleanExpected
                or ValidationErrorKind.IntegerExpected or ValidationErrorKind.NoTypeValidates => 2,
            _ => 1,
        });

    static int Depth(JToken? t, JToken? instance)
    {
        var d = 0;
        for (var x = t; x != null && !ReferenceEquals(x, instance); x = x.Parent)
            if (x is not JProperty) d++;
        return d;
    }

    // ---- message formatting ----

    static Diagnostic ToDiagnostic(ValidationError e, YamlFile file)
    {
        var token = e.Token;
        var where = Describe(token);
        switch (e.Kind)
        {
            case ValidationErrorKind.NoAdditionalPropertiesAllowed:
            {
                var (keyNode, keyName) = FindProperty(token, e.Property, file);
                var owner = Describe(PropOwner(token, e.Property));
                var schema = e.Schema;
                if (schema != null && schema.ActualProperties.Count == 0 && schema.PatternProperties.Count > 0)
                    return Diag(keyNode, file, token, "KARU205",
                        $"'{keyName}' is not a valid name{owner}: {NameHint(schema.PatternProperties.Keys.First())}");
                var allowed = schema?.ActualProperties.Keys.ToList() ?? new();
                var suggestion = Suggest(keyName, allowed);
                return Diag(keyNode, file, token, "KARU201",
                    $"unknown key '{keyName}'{owner}." + (suggestion != null ? $" Did you mean '{suggestion}'?" : "") +
                    (allowed.Count > 0 ? $" Allowed keys: {string.Join(", ", allowed)}" : ""));
            }
            case ValidationErrorKind.PropertyRequired:
            {
                if (token != null && token.Type != JTokenType.Object) return Skip;   // the type error says it better

                var names = (e.Property ?? "").Split('|');
                var msg = names.Length > 1
                    ? $"{Cap(where.TrimStart())} needs one of: {string.Join(", ", names.Select(n => $"'{n}'"))}"
                    : $"missing required key '{names[0]}'{where}";
                return Diag(null, file, token, "KARU202", msg, preferOwnerKey: true);
            }
            case ValidationErrorKind.StringExpected: return TypeError(e, file, "text");
            case ValidationErrorKind.IntegerExpected: return TypeError(e, file, "a whole number");
            case ValidationErrorKind.NumberExpected: return TypeError(e, file, "a number");
            case ValidationErrorKind.BooleanExpected: return TypeError(e, file, "true or false");
            case ValidationErrorKind.ArrayExpected: return TypeError(e, file, "a list, e.g. [A, B]");
            case ValidationErrorKind.ObjectExpected: return TypeError(e, file, "a block of keys");
            case ValidationErrorKind.NoTypeValidates: return TypeError(e, file, "text, a number or true/false (not empty; use op: isNull for 'no value')");
            case ValidationErrorKind.NotInEnumeration:
            {
                var allowed = e.Schema?.Enumeration.Select(x => x?.ToString() ?? "null").ToList() ?? new();
                // oneOf branch selection may leave only one branch's enum (e.g. [in]); for operators always list the full set.
                if (Key(token) == "op") allowed = Operators.ToList();
                var suggestion = Suggest(token?.ToString() ?? "", allowed);
                return Diag(null, file, token, "KARU204",
                    $"{Show(token)} is not allowed as {Subject(token)}." + (suggestion != null ? $" Did you mean '{suggestion}'?" : "") +
                    $" Use one of: {string.Join(", ", allowed)}");
            }
            case ValidationErrorKind.PatternMismatch:
                return Diag(null, file, token, "KARU205", $"{Show(token)} is not a valid name{where}: {NameHint(e.Schema?.Pattern ?? "")}");
            case ValidationErrorKind.TooFewItems:
                return Diag(null, file, token, "KARU206", $"the list{where} must not be empty");
            case ValidationErrorKind.TooFewProperties:
                return Diag(null, file, token, "KARU206", $"the block{where} must not be empty");
            case ValidationErrorKind.NotOneOf:
                return Diag(null, file, token, "KARU207", $"the value{where} does not match exactly one allowed form");
            default:
                return Diag(null, file, token, "KARU299", $"{e.Kind}{where}");
        }
    }

    static Diagnostic TypeError(ValidationError e, YamlFile file, string expected) =>
        Diag(null, file, e.Token, "KARU203", $"{Subject(e.Token)} must be {expected}, but is {Show(e.Token)}");

    public static readonly string[] Operators = ["eq", "ne", "lt", "le", "gt", "ge", "in", "contains", "startsWith", "isNull"];
    public static readonly Diagnostic Skip = new("", 0, 0, Severity.Error, "SKIP", "");

    static string? Key(JToken? t) => (t?.Parent as JProperty)?.Name;

    /// <summary>"'required' in field 'quantity' of entity 'OrderLine'", or "contract 'X'" when the token is a named element.</summary>
    static string Subject(JToken? t)
    {
        var d = Describe(t).TrimStart();
        if (d.StartsWith("in ", StringComparison.Ordinal)) d = d[3..];
        var key = Key(t);
        if (key == null || d.EndsWith($"'{key}'", StringComparison.Ordinal) && !d.EndsWith($"> '{key}'", StringComparison.Ordinal)) return d;
        var tail = $" > '{key}'";
        if (d.EndsWith(tail, StringComparison.Ordinal)) d = d[..^tail.Length];
        return $"'{key}' in {d}";
    }

    static Diagnostic Diag(YNode? node, YamlFile file, JToken? token, string code, string msg, bool preferOwnerKey = false)
    {
        node ??= Locate(token, file, preferOwnerKey);
        return node != null
            ? Diagnostic.Error(node, code, msg)
            : Diagnostic.FileError(file.Path, code, msg);
    }

    static YNode? Locate(JToken? token, YamlFile file, bool preferOwnerKey)
    {
        if (token == null) return file.Root;
        if ((preferOwnerKey || token.Type == JTokenType.Null) && token.Parent is JProperty owner && file.TokenToNode.TryGetValue(owner, out var k)) return k;
        if (file.TokenToNode.TryGetValue(token, out var n)) return n;
        return token.Parent != null ? Locate(token.Parent, file, false) : file.Root;
    }

    static JToken? PropOwner(JToken? token, string? prop) =>
        token is JObject o && o.Property(prop ?? "") != null ? o : token is JProperty p ? p.Parent : token?.Parent is JProperty jp && jp.Name == prop ? jp.Parent : token;

    static (YNode? node, string name) FindProperty(JToken? token, string? prop, YamlFile file)
    {
        JProperty? p = token switch
        {
            JProperty jp => jp,
            JObject o => o.Property(prop ?? ""),
            _ => token?.Parent as JProperty,
        };
        if (p != null && file.TokenToNode.TryGetValue(p, out var n)) return (n, p.Name);
        return (null, prop ?? "?");
    }

    static string Show(JToken? t) => t switch
    {
        null => "nothing",
        { Type: JTokenType.Null } => "empty",
        { Type: JTokenType.String } => $"'{t}'",
        { Type: JTokenType.Boolean } => t.ToString().ToLowerInvariant(),
        { Type: JTokenType.Integer or JTokenType.Float } => t.ToString(),
        { Type: JTokenType.Array } => "a list",
        { Type: JTokenType.Object } => "a block of keys",
        _ => t.ToString(),
    };

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    static readonly Dictionary<string, string> Containers = new()
    {
        ["entities"] = "entity", ["fields"] = "field", ["queries"] = "query", ["commands"] = "command",
        ["events"] = "event", ["contracts"] = "contract", ["pages"] = "page", ["stateMachines"] = "state machine",
        ["permissions"] = "permissions of", ["children"] = "child collection", ["sections"] = "section",
        ["navigation"] = "navigation entry",
    };

    /// <summary>Human breadcrumb for a token, e.g. " in field 'number' of entity 'Order'" or " in query 'OpenOrders' > where".</summary>
    public static string Describe(JToken? token)
    {
        var segs = new List<object>();
        for (var t = token; t != null; t = t.Parent)
        {
            if (t is JProperty p) segs.Add(p.Name);
            else if (t.Parent is JArray a) segs.Add(a.IndexOf(t));
        }
        segs.Reverse();
        if (segs.Count == 0) return " at the top level of the file";
        var named = new List<string>();
        var trail = new List<string>();
        for (var i = 0; i < segs.Count; i++)
        {
            if (segs[i] is string s && Containers.TryGetValue(s, out var label) && i + 1 < segs.Count)
            {
                var next = segs[i + 1];
                named.Insert(0, next is int idx ? $"{label} {idx + 1}" : $"{label} '{next}'");
                trail.Clear();
                i++;
            }
            else trail.Add(segs[i] is int n ? $"item {n + 1}" : $"'{segs[i]}'");
        }
        var head = named.Count > 0 ? string.Join(" of ", named) : "";
        if (trail.Count == 0) return $" in {head}";
        var tail = string.Join(" > ", trail);
        return head.Length > 0 ? $" in {head} > {tail}" : $" in {tail}";
    }

    static string NameHint(string pattern) => pattern switch
    {
        "^[A-Z][A-Za-z0-9]*$" => "element names start with a capital letter and use only letters and digits, e.g. OrderLine",
        "^[a-z][A-Za-z0-9]*$" => "field names start with a lowercase letter and use only letters and digits, e.g. orderDate",
        "^([A-Z][A-Za-z0-9]*\\.)?[A-Z][A-Za-z0-9]*$" => "write a name such as Customer, or Feature.Name for another feature, e.g. Catalogue.Customer",
        "^[a-z][A-Za-z0-9]*(\\.[a-z][A-Za-z0-9]*)*$" => "write a field name such as status, or a path such as customer.name",
        "^[A-Z][A-Za-z0-9]*\\.[a-z][A-Za-z0-9]*$" => "state machines are named Entity.field, e.g. Order.status",
        "^[a-z][a-z0-9]*$" => "feature names are lowercase folder names, e.g. orders",
        _ => $"it must match {pattern}",
    };

    public static string? Suggest(string input, IEnumerable<string> candidates)
    {
        string? best = null;
        var bestD = int.MaxValue;
        foreach (var c in candidates)
        {
            var d = Levenshtein(input.ToLowerInvariant(), c.ToLowerInvariant());
            if (d < bestD) { bestD = d; best = c; }
        }
        return bestD <= Math.Max(1, input.Length / 3) && best != input ? best : null;
    }

    static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
            d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
