using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using Newtonsoft.Json.Linq;
using NJsonSchema;
using NJsonSchema.Validation;

namespace Karu.Model.Schema;

/// <summary>Runs NJsonSchema over the JSON view of a YAML file and maps every error back to YAML line/column.</summary>
public sealed class SchemaCheck
{
    public const string Manifest = "manifest";
    public const string App = "app";
    public const string Datasources = "datasources";
    public const string Ui = "ui";
    public const string Identity = "identity";
    public const string Notifications = "notifications";
    public const string Connectors = "connectors";
    public const string Jobs = "jobs";
    public const string Scenarios = "scenarios";
    public const string Storage = "storage";

    readonly Dictionary<string, JsonSchema> _schemas = new();

    /// <summary>Loads the schemas embedded in this assembly (the files under schemas/ that editors use).</summary>
    public SchemaCheck()
    {
        foreach (var name in new[] { Manifest, App, Datasources, Ui, Identity, Notifications, Connectors, Jobs, Scenarios, Storage })
            _schemas[name] = JsonSchema.FromJsonAsync(ReadEmbedded(name + ".schema.json")).GetAwaiter().GetResult();
    }

    public static string ReadEmbedded(string fileName)
    {
        var asm = typeof(SchemaCheck).Assembly;
        using var stream = asm.GetManifestResourceStream("schemas/" + fileName)
            ?? throw new FileNotFoundException("embedded schema not found: " + fileName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public IEnumerable<Diagnostic> Validate(YamlFile file, string schemaName)
    {
        if (file.Json == null) yield break;
        var validator = new JsonSchemaValidator();
        var errors = validator.Validate(file.Json, _schemas[schemaName]);
        var seen = new HashSet<string>();
        foreach (var e in Flatten(errors, schemaName == Scenarios))
        {
            var d = ToDiagnostic(e, file);
            if (d.Code != "SKIP" && seen.Add(d.ToString())) yield return d;
        }
    }

    // ---- oneOf / anyOf reduction: report only the branch that came closest to matching ----

    static IEnumerable<ValidationError> Flatten(IEnumerable<ValidationError> errors, bool scenario = false)
    {
        foreach (var e in errors)
        {
            if (e is ChildSchemaValidationError c && e.Kind is ValidationErrorKind.NotOneOf or ValidationErrorKind.NotAnyOf)
            {
                var branches = c.Errors.Values.Select(v => Flatten(v, scenario).ToList()).ToList();
                if (branches.Count == 0 || branches.Any(b => b.Count == 0))
                {
                    // Either no branch information, or several branches matched (oneOf ambiguity).
                    yield return e;
                    continue;
                }
                var best = branches.OrderBy(br => Score(br, e.Token, scenario)).First();
                foreach (var b in best) yield return b;
            }
            else if (e is ChildSchemaValidationError c2 && c2.Errors.Count > 0)
            {
                foreach (var b in Flatten(c2.Errors.Values.SelectMany(v => v), scenario)) yield return b;
            }
            else yield return e;
        }
    }

    // Lower is closer. Only errors on the instance itself or its direct keys say "wrong form"; an error deeper down means
    // the form matched and something inside it is wrong, so it costs little. Without this, a typo inside 'all: [...]'
    // would make the shorthand form look closest.
    static int Score(List<ValidationError> branch, JToken? instance, bool scenario) =>
        branch.Sum(err => Depth(err.Token, instance) > 1 ? 1 : err.Kind switch
        {
            // 'op' acts as the discriminator of the condition forms: a branch whose op does not fit is the wrong form.
            ValidationErrorKind.NotInEnumeration when Key(err.Token) == "op" => 50,
            ValidationErrorKind.NoAdditionalPropertiesAllowed => 20,
            // Scenario 'when' accepts an object or a list. Prefer a positioned error inside the matching
            // shape to suggesting that a malformed single step should be a list (or vice versa).
            ValidationErrorKind.ObjectExpected or ValidationErrorKind.ArrayExpected => scenario && ReferenceEquals(err.Token, instance) ? 1000 : 10,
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

    /// <summary>The ADR-0002 condition operators, listed in full when an 'op' value is not allowed.</summary>
    public static readonly string[] Operators = ["eq", "ne", "lt", "le", "gt", "ge", "in", "contains", "startsWith", "isNull"];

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
                var allowed = schema?.ActualProperties.Keys.ToList() ?? new();
                var suggestion = Suggest(keyName, allowed);
                return Diag(keyNode, file, token, Codes.UnknownKey,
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
                return Diag(null, file, token, Codes.MissingRequired, msg, preferOwnerKey: true);
            }
            case ValidationErrorKind.StringExpected: return TypeError(e, file, "text");
            case ValidationErrorKind.IntegerExpected: return TypeError(e, file, "a whole number");
            case ValidationErrorKind.NumberExpected: return TypeError(e, file, "a number");
            case ValidationErrorKind.BooleanExpected: return TypeError(e, file, "true or false");
            case ValidationErrorKind.ArrayExpected: return TypeError(e, file, "a list, e.g. [A, B]");
            case ValidationErrorKind.ObjectExpected:
            {
                // A schema that describes its object form in words (settingValue) says it when a scalar stands in its place.
                // A lookup (settingValue, secretValue) never echoes the value it was given: it may be a pasted secret.
                var form = e.Schema?.ActualSchema.Description;
                if (form != null && form.StartsWith("exactly one of ", StringComparison.Ordinal))
                    return TypeError(e, file, "a block of keys (it takes " + form + ")", echo: false);
                if (form != null && form.StartsWith(SecretForm, StringComparison.Ordinal))
                    return TypeError(e, file, "a block of keys (" + form + ")", echo: false);
                return TypeError(e, file, "a block of keys");
            }
            case ValidationErrorKind.NoTypeValidates:
                // A UI navigation item and a child collection are the nodes typed [string, object]; the scalar message
                // below does not fit them.
                if ((e.Schema?.ActualSchema.Type ?? JsonObjectType.None) != (JsonObjectType.String | JsonObjectType.Object))
                    return TypeError(e, file, "text, a number or true/false (not empty; use op: isNull for 'no value')");
                if (Key(e.Token?.Parent?.Parent) == "children")
                {
                    // Describe already names the collection ("collection 'addresses' of entity 'Customer'").
                    var collection = Describe(e.Token).TrimStart();
                    if (collection.StartsWith("in ", StringComparison.Ordinal)) collection = collection[3..];
                    return Diag(null, file, e.Token, Codes.WrongType,
                        $"{collection} must be a child entity name, or {{ entity: <Entity>, readonlyWhen: <condition> }}, but is {Show(e.Token)}");
                }
                if (Key(e.Token?.Parent?.Parent) is "fields" or "input")
                {
                    var field = Describe(e.Token).TrimStart();
                    if (field.StartsWith("in ", StringComparison.Ordinal)) field = field[3..];
                    return Diag(null, file, e.Token, Codes.WrongType,
                        $"{field} must be a type name (string, Money, Customers.Customer, or Order? for optional) or a block of keys, but is {Show(e.Token)}");
                }
                if (IdTypeError(e, file) is { } idError) return idError;
                // A text that fails the pattern of a [string, object] schema (a storage column name with a dot) is a pattern error.
                if (e.Token is { Type: JTokenType.String } && e.Schema?.ActualSchema.Pattern is { } pattern)
                    return Diag(null, file, token, Codes.BadPattern, $"{Show(token)} does not match the required pattern {pattern}{where}");
                return TypeError(e, file, "a page or entity name, or { page: <Page>, view: <View> }");
            case ValidationErrorKind.NotInEnumeration:
            {
                var allowed = e.Schema?.Enumeration.Select(x => x?.ToString() ?? "null").ToList() ?? new();
                // oneOf branch selection may leave only one branch's enum (e.g. [in]); for operators list the full set.
                if (Key(token) == "op") allowed = Operators.ToList();
                var suggestion = Suggest(token?.ToString() ?? "", allowed);
                return Diag(null, file, token, Codes.NotAllowedValue,
                    $"{Show(token)} is not allowed as {Subject(token)}." + (suggestion != null ? $" Did you mean '{suggestion}'?" : "") +
                    $" Use one of: {string.Join(", ", allowed)}");
            }
            case ValidationErrorKind.PatternMismatch:
                if (IdTypeError(e, file) is { } idTypeError) return idTypeError;
                return Diag(null, file, token, Codes.BadPattern, $"{Show(token)} does not match the required pattern {e.Schema?.Pattern}{where}");
            case ValidationErrorKind.TooFewItems:
                return Diag(null, file, token, Codes.OutOfRange, $"the list{where} must not be empty");
            case ValidationErrorKind.ItemsNotUnique:
                return Diag(null, file, token, Codes.SchemaOther, $"the list{where} names an item more than once; list each item once");
            case ValidationErrorKind.TooFewProperties:
                return Diag(null, file, token, Codes.OutOfRange, $"the block{where} must not be empty");
            case ValidationErrorKind.TooManyProperties:
            {
                var description = e.Schema?.Description;
                return Diag(null, file, token, Codes.OutOfRange,
                    description == null ? $"the block{where} has too many keys" : $"the block{where} takes {description}");
            }
            case ValidationErrorKind.NumberTooSmall:
            case ValidationErrorKind.NumberTooBig:
            {
                var s = e.Schema;
                var range = s == null ? "" : $" (allowed: {(s.Minimum?.ToString() ?? "no minimum")} to {(s.Maximum?.ToString() ?? "no maximum")})";
                return Diag(null, file, token, Codes.OutOfRange, $"{Show(token)} is out of range for {Subject(token)}{range}");
            }
            case ValidationErrorKind.NotOneOf:
                return Diag(null, file, token, Codes.SchemaOther, $"the value{where} does not match exactly one allowed form");
            default:
                return Diag(null, file, token, Codes.SchemaOther, $"{e.Kind}{where}");
        }
    }

    /// <summary>The pattern of an entity's short <c>id</c> (<c>id: uuid</c>) in app.schema.json.</summary>
    const string IdTypePattern = "^(int|uuid|string)$";

    /// <summary>A short <c>id:</c> that names no key type reads like an enum error: "must be one of int, uuid, string".</summary>
    static Diagnostic? IdTypeError(ValidationError e, YamlFile file) =>
        e.Token is { Type: JTokenType.String } t && Key(t) == "id" && e.Schema?.ActualSchema.Pattern == IdTypePattern
            ? Diag(null, file, t, Codes.NotAllowedValue, $"{Subject(t)} must be one of int, uuid, string, but is {Show(t)}")
            : null;

    /// <summary>Start of the description of <c>secretValue</c> in identity.schema.json.</summary>
    const string SecretForm = "clientSecret takes ";

    static Diagnostic TypeError(ValidationError e, YamlFile file, string expected, bool echo = true) =>
        Diag(null, file, e.Token, Codes.WrongType, $"{Subject(e.Token)} must be {expected}, but is {(echo ? Show(e.Token) : ShowKind(e.Token))}");

    /// <summary>What a value is, without the value itself.</summary>
    static string ShowKind(JToken? t) => t?.Type == JTokenType.String ? "a text value" : Show(t);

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
        ["entities"] = "entity", ["fields"] = "field", ["queries"] = "query",
        ["contracts"] = "contract", ["children"] = "collection", ["valueObjects"] = "value object",
        // UI files
        ["pages"] = "page", ["sections"] = "section", ["navigation"] = "navigation group", ["items"] = "item",
        ["actions"] = "action hint",
        // infra/identity.yaml
        ["users"] = "dev user",
        // *.app.yaml
        ["notifications"] = "notification",
        ["ports"] = "port", ["operations"] = "operation",
        // infra/connectors.yaml
        ["bindings"] = "binding", ["jobs"] = "job", ["settings"] = "setting",
        // infra/storage/*.yaml (entities is labelled above)
        ["columns"] = "column",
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
