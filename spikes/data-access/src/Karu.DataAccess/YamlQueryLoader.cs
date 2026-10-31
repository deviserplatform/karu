using YamlDotNet.Serialization;

namespace Karu.DataAccess;

/// <summary>
/// Minimal YAML -> definition mapper for the spike (the real loader/validator is a separate spike).
/// Accepts the explicit form { field, op, value }, all/any/not, and the shorthand { status: [Submitted] }
/// from the design plan (list = in, scalar = eq). A value { param: name } refers to a declared parameter.
/// </summary>
public static class YamlQueryLoader
{
    public sealed record Loaded(
        IReadOnlyDictionary<string, QueryDefinition> Queries,
        IReadOnlyDictionary<string, SqlFileQueryDefinition> SqlQueries);

    public static Loaded Load(string yaml, string baseDirectory)
    {
        var root = (Dictionary<object, object>)new DeserializerBuilder().Build().Deserialize<object>(yaml)!;
        var queries = new Dictionary<string, QueryDefinition>(StringComparer.Ordinal);
        var sqlQueries = new Dictionary<string, SqlFileQueryDefinition>(StringComparer.Ordinal);

        foreach (var (k, v) in (Dictionary<object, object>)root["queries"])
        {
            var name = (string)k;
            var q = (Dictionary<object, object>)v;
            var parameters = q.TryGetValue("parameters", out var p)
                ? ((Dictionary<object, object>)p).ToDictionary(e => (string)e.Key, e => ParseType((string)e.Value), StringComparer.Ordinal)
                : new Dictionary<string, FieldType>();

            if (q.TryGetValue("sql", out var sqlPath))
            {
                var columns = ((Dictionary<object, object>)q["columns"])
                    .ToDictionary(e => (string)e.Key, e => ParseType((string)e.Value), StringComparer.Ordinal);
                var text = File.ReadAllText(Path.Combine(baseDirectory, (string)sqlPath));
                var def = new SqlFileQueryDefinition(name, text, parameters, columns);
                SqlFileQueries.Validate(def);
                sqlQueries[name] = def;
                continue;
            }

            queries[name] = new QueryDefinition(
                name,
                (string)q["from"],
                Strings(q["fields"]),
                q.TryGetValue("where", out var w) ? ParseCondition(w) : null,
                q.TryGetValue("orderBy", out var o) ? Strings(o).Select(ParseSort).ToList() : null,
                parameters,
                q.TryGetValue("userFilters", out var uf) ? Strings(uf) : null);
        }
        return new Loaded(queries, sqlQueries);
    }

    private static List<string> Strings(object o) => ((List<object>)o).Cast<string>().ToList();

    private static SortSpec ParseSort(string s)
    {
        var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts switch
        {
            [var f] => new SortSpec(f),
            [var f, "asc"] => new SortSpec(f),
            [var f, "desc"] => new SortSpec(f, true),
            _ => throw new QueryValidationException($"Bad orderBy '{s}'"),
        };
    }

    private static FieldType ParseType(string s) => Enum.TryParse<FieldType>(s, ignoreCase: true, out var t)
        ? t : throw new QueryValidationException($"Unknown type '{s}'");

    public static Condition ParseCondition(object node)
    {
        var map = node as Dictionary<object, object> ?? throw new QueryValidationException("Condition must be a mapping");
        if (map.TryGetValue("all", out var all)) return new All(((List<object>)all).Select(ParseCondition).ToList());
        if (map.TryGetValue("any", out var any)) return new Any(((List<object>)any).Select(ParseCondition).ToList());
        if (map.TryGetValue("not", out var not)) return new Not(ParseCondition(not));
        if (map.ContainsKey("field"))
            return new Compare((string)map["field"], (string)map["op"], ParseValue(map.GetValueOrDefault("value")));

        // Shorthand: { status: [Submitted], priority: 1 }
        var items = map.Select(e => (Condition)new Compare((string)e.Key, e.Value is List<object> ? "in" : "eq", ParseValue(e.Value))).ToList();
        return items.Count == 1 ? items[0] : new All(items);
    }

    private static object? ParseValue(object? v) => v switch
    {
        Dictionary<object, object> m when m.TryGetValue("param", out var p) => new ParamRef((string)p),
        List<object> l => l.Select(ParseValue).ToList(),
        _ => v, // scalars stay strings; the converter parses them by field type
    };
}
