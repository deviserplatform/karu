using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Karu.Model.Format;

/// <summary>Small text edits to model files that keep every other line byte for byte (add-db-import design D9). YamlDotNet
/// is used only to find positions; the text is spliced and the result goes through <see cref="ModelFormatter.Format"/>.
/// An edit that has nothing to add returns its input unchanged (not formatted). Both functions are pure; text that does
/// not parse, or that does not have the expected shape, is returned unchanged.</summary>
public static class ModelEdits
{
    /// <summary>The value of the <c>platformSchema</c> the import writes (B7 as amended, design D9).</summary>
    public const string PlatformSchemaName = "karu_platform";

    /// <summary>Adds <paramref name="feature"/> to the <c>features</c> list of an <c>app.yaml</c>: <c>[]</c> becomes
    /// <c>[f]</c>, a flow list gains <c>, f</c>, a block list gains <c>- f</c> after its last item at the same indent,
    /// and a missing key is added as <c>features: [f]</c> after the manifest's name or label. A listed feature leaves the
    /// text unchanged.</summary>
    public static string AddFeature(string appYaml, string feature)
    {
        var events = Parse(appYaml);
        if (events is null || Root(events) is not { } root) return appYaml;
        var nl = appYaml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        var entries = Entries(events, root);
        var features = entries.FirstOrDefault(e => e.Key.Value == "features");
        if (features.Key is null)
        {
            var anchor = entries.LastOrDefault(e => e.Key.Value is "schemaVersion" or "name" or "label");
            var at = anchor.Key is null ? 0 : LineEnd(appYaml, LastScalarEnd(events, anchor.ValueIndex));
            var line = "features: [" + feature + "]";
            var edited = anchor.Key is null ? line + nl + appYaml : InsertLine(appYaml, at, line, nl);
            return ModelFormatter.Format(edited, ModelFileKind.Application);
        }

        var value = events[features.ValueIndex];
        if (value is Scalar { Value.Length: 0, Style: ScalarStyle.Plain } empty)
        {
            // "features:" with nothing after the colon.
            var colon = appYaml.IndexOf(':', Ix(features.Key.End));
            if (colon < 0) return appYaml;
            return ModelFormatter.Format(appYaml.Insert(colon + 1, " [" + feature + "]"), ModelFileKind.Application);
        }
        if (value is not SequenceStart start) return appYaml;

        var items = Items(events, features.ValueIndex);
        if (items.Any(i => i.Value == feature)) return appYaml;

        string result;
        if (start.Style == SequenceStyle.Flow)
        {
            if (items.Count == 0)
            {
                var open = appYaml.IndexOf('[', Ix(start.Start));
                var close = appYaml.IndexOf(']', open);
                if (open < 0 || close < 0) return appYaml;
                result = appYaml[..(open + 1)] + feature + appYaml[close..];
            }
            else
            {
                var at = Ix(items[^1].End);
                result = appYaml[..at] + ", " + feature + appYaml[at..];
            }
        }
        else
        {
            if (items.Count == 0) return appYaml;
            var last = items[^1];
            var lineStart = LineStart(appYaml, Ix(last.Start));
            var indent = appYaml[lineStart..Ix(last.Start)];
            // The dash is the last "- " before the item; keep the text up to it.
            var dash = indent.LastIndexOf('-');
            if (dash < 0) return appYaml;
            result = InsertLine(appYaml, LineEnd(appYaml, Ix(last.End)), indent[..(dash + 1)] + " " + feature, nl);
        }
        return ModelFormatter.Format(result, ModelFileKind.Application);
    }

    /// <summary>Adds <c>platformSchema: <paramref name="schema"/></c> to the data source <paramref name="dataSource"/> of an
    /// <c>infra/datasources.yaml</c>: a flow map gains <c>, platformSchema: s</c> before its closing brace, a block map a
    /// line at the key indent after its last entry. A data source that is neither PostgreSQL nor SQL Server, one that already has
    /// <c>platformSchema</c> and an undeclared name leave the text unchanged.</summary>
    public static string AddPlatformSchema(string datasourcesYaml, string dataSource, string schema)
    {
        var events = Parse(datasourcesYaml);
        if (events is null || Root(events) is not { } root) return datasourcesYaml;
        var nl = datasourcesYaml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        var entry = Entries(events, root).FirstOrDefault(e => e.Key.Value == dataSource);
        if (entry.Key is null || events[entry.ValueIndex] is not MappingStart map) return datasourcesYaml;

        var fields = Entries(events, entry.ValueIndex);
        if (fields.Any(f => f.Key.Value == "platformSchema")) return datasourcesYaml;
        if (fields.FirstOrDefault(f => f.Key.Value == "dialect") is not { Key: not null } dialect
            || events[dialect.ValueIndex] is not Scalar { Value: "postgresql" or "sqlserver" }) return datasourcesYaml;
        var lastValue = LastScalarEnd(events, fields[^1].ValueIndex);

        string result;
        if (map.Style == MappingStyle.Flow)
        {
            result = datasourcesYaml[..lastValue] + ", platformSchema: " + schema + datasourcesYaml[lastValue..];
        }
        else
        {
            var first = fields[0].Key.Start;
            var indent = new string(' ', (int)first.Column - 1);
            result = InsertLine(datasourcesYaml, LineEnd(datasourcesYaml, lastValue), indent + "platformSchema: " + schema, nl);
        }
        return ModelFormatter.Format(result, ModelFileKind.Infrastructure);
    }

    /// <summary>All parser events of the document, or null when the text does not parse.</summary>
    static List<ParsingEvent>? Parse(string text)
    {
        try
        {
            var parser = new Parser(new StringReader(text));
            var events = new List<ParsingEvent>();
            while (parser.MoveNext()) events.Add(parser.Current!);
            return events;
        }
        catch (YamlException)
        {
            return null;
        }
    }

    /// <summary>The index of the root mapping's <see cref="MappingStart"/>, or null when the document root is not a mapping.</summary>
    static int? Root(List<ParsingEvent> events)
    {
        var i = events.FindIndex(e => e is DocumentStart);
        return i >= 0 && i + 1 < events.Count && events[i + 1] is MappingStart ? i + 1 : null;
    }

    /// <summary>The scalar keys of the mapping that starts at <paramref name="mapIndex"/>, each with the index of its value's first event.</summary>
    static List<(Scalar Key, int ValueIndex)> Entries(List<ParsingEvent> events, int? mapIndex)
    {
        var list = new List<(Scalar, int)>();
        if (mapIndex is not { } m) return list;
        var i = m + 1;
        while (i < events.Count && events[i] is not MappingEnd)
        {
            var key = events[i] as Scalar;
            var value = Skip(events, i);
            if (key is not null && value < events.Count) list.Add((key, value));
            i = Skip(events, value);
        }
        return list;
    }

    /// <summary>The index just after the node that starts at <paramref name="i"/>.</summary>
    static int Skip(List<ParsingEvent> events, int i)
    {
        var depth = 0;
        do
        {
            depth += events[i] switch { MappingStart or SequenceStart => 1, MappingEnd or SequenceEnd => -1, _ => 0 };
            i++;
        } while (depth > 0 && i < events.Count);
        return i;
    }

    /// <summary>The scalar items of the sequence that starts at <paramref name="seqIndex"/>.</summary>
    static List<Scalar> Items(List<ParsingEvent> events, int seqIndex)
    {
        var items = new List<Scalar>();
        var i = seqIndex + 1;
        while (i < events.Count && events[i] is not SequenceEnd)
        {
            if (events[i] is Scalar s) items.Add(s);
            i = Skip(events, i);
        }
        return items;
    }

    /// <summary>The end index of the last scalar inside the node that starts at <paramref name="i"/>.</summary>
    static int LastScalarEnd(List<ParsingEvent> events, int i)
    {
        var end = Skip(events, i);
        for (var j = end - 1; j >= i; j--)
            if (events[j] is Scalar s) return Ix(s.End);
        return Ix(events[i].End);
    }

    static int Ix(Mark m) => (int)m.Index;

    static int LineStart(string text, int index) => index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;

    /// <summary>The index of the newline that ends the line holding <paramref name="index"/>, or the text length.</summary>
    static int LineEnd(string text, int index)
    {
        var nl = text.IndexOf('\n', index);
        if (nl < 0) return text.Length;
        return nl > 0 && text[nl - 1] == '\r' ? nl - 1 : nl;
    }

    /// <summary>Inserts <paramref name="line"/> as a new line after the line that ends at <paramref name="lineEnd"/>.</summary>
    static string InsertLine(string text, int lineEnd, string line, string nl) =>
        lineEnd >= text.Length
            ? text + (text.EndsWith('\n') ? "" : nl) + line + nl
            : text[..lineEnd] + nl + line + text[lineEnd..];
}
