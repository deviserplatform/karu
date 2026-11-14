using System.Text.RegularExpressions;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Name casing, reserved names and storage-name collisions.</summary>
static partial class NameRules
{
    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$")] private static partial Regex FolderRx();
    [GeneratedRegex("^[A-Z][a-zA-Z0-9]*$")] private static partial Regex PascalRx();
    [GeneratedRegex("^[a-z][a-zA-Z0-9]*$")] private static partial Regex CamelRx();

    public static void CheckFeatureFolder(YScalar item, List<Diagnostic> diags)
    {
        if (!FolderRx().IsMatch(item.Value))
            diags.Add(Diagnostic.Error(item, Codes.NameCasing,
                $"feature folder '{item.Value}' must be lowercase letters and digits (words may be joined with '-'), e.g. order-management"));
    }

    public static void CheckEntity(string feature, YScalar key, Dictionary<string, string> tables, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(key.Value))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"entity name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
            return;
        }
        var table = $"{Naming.SnakeCase(feature)}_{Naming.SnakeCase(key.Value)}";
        if (table.StartsWith(Naming.ReservedPrefix, StringComparison.Ordinal))
        {
            diags.Add(Diagnostic.Error(key, Codes.ReservedTable,
                $"entity {key.Value} would use table '{table}', but the '{Naming.ReservedPrefix}' table prefix is reserved for the platform; rename the feature or the entity"));
            return;
        }
        var qualified = $"{feature}.{key.Value}";
        if (tables.TryGetValue(table, out var other))
            diags.Add(Diagnostic.Error(key, Codes.StorageCollision,
                $"entity {qualified} maps to table '{table}', which {other} already uses; rename one of them"));
        else tables[table] = qualified;
    }

    /// <param name="reference">The field declares <c>ref</c>, so its column is <see cref="Naming.ReferenceColumn"/>.</param>
    /// <param name="value">The field is a value field: it has no column of its own (see <see cref="CheckPartColumns"/>).</param>
    public static void CheckField(YScalar key, Dictionary<string, string> columns, List<Diagnostic> diags, bool reference = false, bool value = false)
    {
        if (key.Value == "id")
        {
            diags.Add(Diagnostic.Error(key, Codes.ReservedFieldId,
                "the platform provides the id field; remove 'id' from the declared fields"));
            return;
        }
        if (key.Value == "deletedAt")
        {
            diags.Add(Diagnostic.Error(key, Codes.ReservedFieldDeletedAt,
                "the platform provides the deletedAt field (soft delete); remove 'deletedAt' from the declared fields"));
            return;
        }
        if (!CamelRx().IsMatch(key.Value))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"field names are camelCase, e.g. {Suggest(key.Value, pascal: false)}; '{key.Value}' is not"));
            return;
        }
        if (value) return;
        var column = reference ? Naming.SnakeCase(key.Value) + "_id" : Naming.SnakeCase(key.Value);
        if (columns.TryGetValue(column, out var other))
            diags.Add(Diagnostic.Error(key, Codes.StorageCollision,
                $"field '{key.Value}' maps to column '{column}', which field '{other}' already uses; rename one of them"));
        else columns[column] = key.Value;
    }

    /// <summary>KARU504: the flattened columns of a value field (<c>billing_city</c>) against the columns of the entity so
    /// far, naming <c>billing.city</c> and the field that already uses the column. A valid field name is expected.</summary>
    public static void CheckPartColumns(YScalar key, YMap valueFields, Dictionary<string, string> columns, List<Diagnostic> diags)
    {
        if (!CamelRx().IsMatch(key.Value)) return;
        foreach (var (partKey, _) in valueFields.Entries)
        {
            var column = Naming.SnakeCase(key.Value) + "_" + Naming.SnakeCase(partKey.Value);
            var shown = $"{key.Value}.{partKey.Value}";
            if (columns.TryGetValue(column, out var other))
                diags.Add(Diagnostic.Error(key, Codes.StorageCollision,
                    $"field '{shown}' maps to column '{column}', which field '{other}' already uses; rename one of them"));
            else columns[column] = shown;
        }
    }

    /// <summary>Checks a value object name: PascalCase (KARU305), and not the name of an entity, query or command of its
    /// feature (KARU505, reported at the value object; a command named like a value object is reported at the command by
    /// <see cref="CheckCommand"/>).</summary>
    public static void CheckValueObject(YScalar key, FeatureSymbols feature, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(key.Value))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"value object name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
            return;
        }
        var kind = feature.Entities.ContainsKey(key.Value) ? $"an entity (declared at line {feature.Entities[key.Value].Key.Line})"
            : feature.Queries.ContainsKey(key.Value) ? $"a query (declared at line {feature.Queries[key.Value].Line})" : null;
        if (kind != null)
            diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
                $"'{key.Value}' is already {kind} in this feature; entities, queries, commands and value objects of a feature need unique names, so rename the value object"));
    }

    public static void CheckQuery(YScalar key, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(key.Value))
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"query name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
    }

    /// <summary>Checks a declared page name: PascalCase (KARU305), and not the name of an entity, query, event,
    /// contract or command of its feature (KARU505, ADR-0015; a page clash is always reported at the page). Returns false when the name is reported.</summary>
    public static bool CheckPage(YScalar key, FeatureSymbols feature, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(key.Value))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"page name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
            return false;
        }
        var kind = feature.Entities.ContainsKey(key.Value) ? "an entity" : feature.Queries.ContainsKey(key.Value) ? "a query"
            : feature.ValueObjects.ContainsKey(key.Value) ? "a value object" : null;
        if (kind == null)
        {
            if ((feature.App?["events"] as YMap)?.KeyOf(key.Value) != null)
            {
                diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
                    $"'{key.Value}' is already an event in this feature; pages, entities, queries, commands, contracts and events of a feature need unique names, so rename the page"));
                return false;
            }
            if ((feature.App?["contracts"] as YMap)?.KeyOf(key.Value) != null)
            {
                diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
                    $"'{key.Value}' is already a contract in this feature; pages, entities, queries, commands and contracts of a feature need unique names, so rename the page"));
                return false;
            }
            if ((feature.App?["commands"] as YMap)?.KeyOf(key.Value) == null) return true;
            diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
                $"'{key.Value}' is already a command in this feature; pages, entities, queries and commands of a feature need unique names, so rename the page"));
            return false;
        }
        diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
            $"'{key.Value}' is already {kind} in this feature; pages, entities and queries of a feature need unique names, so rename the page"));
        return false;
    }

    /// <summary>Checks a command name: PascalCase (KARU305), and not the name of an entity or query of its feature
    /// (KARU505; a page named like a command is reported at the page by <see cref="CheckPage"/>). Returns false when
    /// the name is reported.</summary>
    public static bool CheckCommand(YScalar key, FeatureSymbols feature, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(key.Value))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"command name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
            return false;
        }
        var kind = feature.Entities.ContainsKey(key.Value) ? "an entity" : feature.Queries.ContainsKey(key.Value) ? "a query"
            : feature.ValueObjects.ContainsKey(key.Value) ? "a value object" : null;
        if (kind == null) return true;
        diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
            $"'{key.Value}' is already {kind} in this feature; entities, queries, pages and commands of a feature need unique names, so rename the command"));
        return false;
    }

    /// <summary>Checks a contract name: PascalCase (KARU305), and not the name of an entity, query or command of its
    /// feature (KARU505; a page named like a contract is reported at the page by <see cref="CheckPage"/>). Returns
    /// false when the name is reported.</summary>
    public static bool CheckContract(YScalar key, FeatureSymbols feature, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(key.Value))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"contract name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
            return false;
        }
        var kind = feature.Entities.ContainsKey(key.Value) ? "an entity"
            : feature.Queries.ContainsKey(key.Value) ? "a query"
            : feature.ValueObjects.ContainsKey(key.Value) ? "a value object"
            : (feature.App?["commands"] as YMap)?.KeyOf(key.Value) != null ? "a command" : null;
        if (kind == null) return true;
        diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
            $"'{key.Value}' is already {kind} in this feature; entities, queries, commands, pages and contracts of a feature need unique names, so rename the contract"));
        return false;
    }

    /// <summary>Checks the key of a job or of a job contract in infra/jobs.yaml: PascalCase (KARU305; add-jobs-and-escalation
    /// D4, "Reused: KARU305 for job and contract names"). <paramref name="what"/> is "job" or "job contract". Returns
    /// false when the name is reported.</summary>
    public static bool CheckJobFileName(YScalar key, string what, List<Diagnostic> diags)
    {
        if (PascalRx().IsMatch(key.Value)) return true;
        diags.Add(Diagnostic.Error(key, Codes.NameCasing,
            $"{what} name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
        return false;
    }

    /// <summary>Checks an event name (add-handlers-and-events D3): PascalCase (KARU305), and not the name of an
    /// entity, query, command, contract or computed default page (&lt;Entity&gt;List, Detail, Create) of its feature
    /// (KARU505). A clash is reported once, at the event; a declared page named like an event is reported at the page
    /// by <see cref="CheckPage"/>. Returns false when the name is reported.</summary>
    public static bool CheckEvent(YScalar key, FeatureSymbols feature, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(key.Value))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"event name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
            return false;
        }
        var name = key.Value;
        var kind = feature.Entities.ContainsKey(name) ? "an entity"
            : feature.Queries.ContainsKey(name) ? "a query"
            : feature.ValueObjects.ContainsKey(name) ? "a value object"
            : (feature.App?["commands"] as YMap)?.KeyOf(name) != null ? "a command"
            : (feature.App?["contracts"] as YMap)?.KeyOf(name) != null ? "a contract"
            : new[] { "List", "Detail", "Create" }.Any(suffix => name.Length > suffix.Length
                && name.EndsWith(suffix, StringComparison.Ordinal) && feature.Entities.ContainsKey(name[..^suffix.Length])) ? "a page"
            : null;
        if (kind == null) return true;
        diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
            $"'{name}' is already {kind} in this feature; entities, queries, commands, contracts, pages and events of a feature need unique names, so rename the event"));
        return false;
    }

    /// <summary>Checks a view name (a key of a page's <c>views</c>): PascalCase (KARU305). Returns false when the name
    /// is reported.</summary>
    public static bool CheckView(YScalar key, List<Diagnostic> diags)
    {
        if (PascalRx().IsMatch(key.Value)) return true;
        diags.Add(Diagnostic.Error(key, Codes.NameCasing,
            $"view names are PascalCase, e.g. {Suggest(key.Value, pascal: true)}; '{key.Value}' is not"));
        return false;
    }

    /// <summary>Checks a notification rule name (add-notifications D2): PascalCase (KARU305), and not the name of an
    /// entity, query, value object, command, contract, event, approval or page of its feature (KARU505, reported once,
    /// at the rule). Returns false when the name is reported.</summary>
    public static bool CheckNotification(YScalar key, FeatureSymbols feature, YMap? ui, List<Diagnostic> diags)
    {
        var name = key.Value;
        if (!PascalRx().IsMatch(name))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"notification name '{name}' must be PascalCase, e.g. {Suggest(name, pascal: true)}"));
            return false;
        }
        var kind = feature.Entities.ContainsKey(name) ? "an entity"
            : feature.Queries.ContainsKey(name) ? "a query"
            : feature.ValueObjects.ContainsKey(name) ? "a value object"
            : (feature.App?["commands"] as YMap)?.KeyOf(name) != null ? "a command"
            : (feature.App?["contracts"] as YMap)?.KeyOf(name) != null ? "a contract"
            : (feature.App?["events"] as YMap)?.KeyOf(name) != null ? "an event"
            : (feature.App?["approvals"] as YMap)?.KeyOf(name) != null ? "an approval"
            : (ui?["pages"] as YMap)?.KeyOf(name) != null || new[] { "List", "Detail", "Create" }.Any(suffix =>
                name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal)
                && feature.Entities.ContainsKey(name[..^suffix.Length])) ? "a page" : null;
        if (kind == null) return true;
        diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
            $"'{name}' is already {kind} in this feature; notifications share the element namespace, so rename the notification"));
        return false;
    }

    /// <summary>Checks a port name (add-connector-ports D4): PascalCase (KARU305), and not the name of an entity, query,
    /// value object, command, contract, event or approval of its feature (KARU505, reported once, at the port). Returns
    /// false when the name is reported.</summary>
    public static bool CheckPort(YScalar key, FeatureSymbols feature, List<Diagnostic> diags)
    {
        var name = key.Value;
        if (!PascalRx().IsMatch(name))
        {
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"port name '{name}' must be PascalCase, e.g. {Suggest(name, pascal: true)}"));
            return false;
        }
        var kind = feature.Entities.ContainsKey(name) ? "an entity"
            : feature.Queries.ContainsKey(name) ? "a query"
            : feature.ValueObjects.ContainsKey(name) ? "a value object"
            : (feature.App?["commands"] as YMap)?.KeyOf(name) != null ? "a command"
            : (feature.App?["contracts"] as YMap)?.KeyOf(name) != null ? "a contract"
            : (feature.App?["events"] as YMap)?.KeyOf(name) != null ? "an event"
            : (feature.App?["approvals"] as YMap)?.KeyOf(name) != null ? "an approval" : null;
        if (kind == null) return true;
        diags.Add(Diagnostic.Error(key, Codes.DuplicateElementName,
            $"'{name}' is already {kind} in this feature; ports share the element namespace, so rename the port"));
        return false;
    }

    /// <summary>Checks a port operation name: PascalCase (KARU305).</summary>
    public static void CheckPortOperation(YScalar key, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(key.Value))
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"operation name '{key.Value}' must be PascalCase, e.g. {Suggest(key.Value, pascal: true)}"));
    }

    /// <summary>Checks a port field name: camelCase (KARU305).</summary>
    public static void CheckPortField(YScalar key, List<Diagnostic> diags)
    {
        if (!CamelRx().IsMatch(key.Value))
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"field names are camelCase, e.g. {Suggest(key.Value, pascal: false)}; '{key.Value}' is not"));
    }

    /// <summary>Checks a binding's setting key: camelCase (KARU305).</summary>
    public static void CheckSettingKey(YScalar key, List<Diagnostic> diags)
    {
        if (!CamelRx().IsMatch(key.Value))
            diags.Add(Diagnostic.Error(key, Codes.NameCasing,
                $"setting keys are camelCase, e.g. {Suggest(key.Value, pascal: false)}; '{key.Value}' is not"));
    }

    public static void CheckEnumValue(YScalar value, List<Diagnostic> diags)
    {
        if (!PascalRx().IsMatch(value.Value))
            diags.Add(Diagnostic.Error(value, Codes.NameCasing,
                $"enum value '{value.Value}' must be PascalCase, e.g. {Suggest(value.Value, pascal: true)}"));
    }

    static string Suggest(string name, bool pascal)
    {
        var words = Regex.Split(name, "[^A-Za-z0-9]+|(?<=[a-z0-9])(?=[A-Z])").Where(w => w.Length > 0).ToArray();
        if (words.Length == 0) return pascal ? "Name" : "name";
        var s = string.Concat(words.Select(w => char.ToUpperInvariant(w[0]) + (w.All(char.IsUpper) ? w[1..].ToLowerInvariant() : w[1..])));
        if (!char.IsLetter(s[0])) return pascal ? "Name" : "name";
        return pascal ? s : char.ToLowerInvariant(s[0]) + s[1..];
    }
}
