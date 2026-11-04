using System.Globalization;
using Karu.Model.Diagnostics;
using Newtonsoft.Json.Linq;
using YamlDotNet.Core;

namespace Karu.Model.Yaml;

/// <summary>Minimal YAML tree that keeps line/column for every node, including keys.</summary>
public abstract class YNode
{
    public required string File { get; init; }
    public int Line { get; init; }
    public int Col { get; init; }
}

public sealed class YScalar : YNode
{
    public required string Value { get; init; }
    public ScalarStyle Style { get; init; }
    public string? Tag { get; init; }
    public bool IsPlain => Style == ScalarStyle.Plain;
    public override string ToString() => Value;
}

public sealed class YMap : YNode
{
    public List<KeyValuePair<YScalar, YNode>> Entries { get; } = new();
    public YNode? this[string key] => Entries.FirstOrDefault(e => e.Key.Value == key).Value;
    public YScalar? KeyOf(string key) => Entries.FirstOrDefault(e => e.Key.Value == key).Key;
}

public sealed class YSeq : YNode
{
    public List<YNode> Items { get; } = new();
}

public sealed class YamlFile
{
    public required string Path { get; init; }
    public YNode? Root { get; set; }
    /// <summary>JSON view for schema validation, and a map back from every JSON token to its YAML node.</summary>
    public JToken? Json { get; set; }
    public Dictionary<JToken, YNode> TokenToNode { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Map an RFC 6901 JSON Pointer (as reported by pointer-based schema validators) to the YAML node.
    /// With <paramref name="key"/> the key node of the last segment is returned instead of its value.</summary>
    public YNode? PointerToNode(string pointer, bool key = false)
    {
        if (Json == null) return null;
        if (pointer is "" or "/" or "#") return Root;
        JToken? t = Json;
        JProperty? lastProp = null;
        foreach (var raw in pointer.TrimStart('#').TrimStart('/').Split('/'))
        {
            var seg = raw.Replace("~1", "/").Replace("~0", "~");
            switch (t)
            {
                case JObject o:
                    lastProp = o.Property(seg);
                    t = lastProp?.Value;
                    break;
                case JArray a when int.TryParse(seg, out var i) && i >= 0 && i < a.Count:
                    lastProp = null;
                    t = a[i];
                    break;
                default: return null;
            }
            if (t == null) return null;
        }
        if (key && lastProp != null) return TokenToNode.GetValueOrDefault(lastProp);
        return TokenToNode.GetValueOrDefault(t!);
    }
}

public static class YamlTreeLoader
{
    public static YamlFile Load(string path, string displayPath, List<Diagnostic> diags)
    {
        return LoadText(System.IO.File.ReadAllText(path), displayPath, diags);
    }

    public static YamlFile LoadText(string text, string displayPath, List<Diagnostic> diags)
    {
        var file = new YamlFile { Path = displayPath };
        var parsed = Karu.Shared.ModelYamlReader.Parse(text, displayPath);
        foreach (var item in parsed.Diagnostics)
        {
            var code = item.Code switch
            {
                "KARU101" => Codes.YamlSyntax,
                "KARU103" => Codes.MultipleDocuments,
                "KARU104" => Codes.KeyNotName,
                "KARU105" => Codes.AnchorOrMerge,
                "KARU501" => Codes.DuplicateKey,
                _ => item.Code
            };
            diags.Add(new Diagnostic(item.File, item.Line, item.Column, Severity.Error, code, item.Message));
        }
        if (parsed.Root != null) file.Root = Adapt(parsed.Root);
        if (file.Root != null) file.Json = ToJson(file.Root, file);
        return file;
    }

    static YNode Adapt(Karu.Shared.ModelYamlNode node)
    {
        switch (node.Kind)
        {
            case Karu.Shared.ModelYamlNodeKind.Mapping:
                var map = new YMap { File = node.File, Line = node.Line, Col = node.Column };
                foreach (var entry in node.Entries)
                    map.Entries.Add(new((YScalar)Adapt(entry.Key), Adapt(entry.Value)));
                return map;
            case Karu.Shared.ModelYamlNodeKind.Sequence:
                var seq = new YSeq { File = node.File, Line = node.Line, Col = node.Column };
                foreach (var item in node.Items) seq.Items.Add(Adapt(item));
                return seq;
            default:
                return new YScalar { File = node.File, Line = node.Line, Col = node.Column, Value = node.Value, Style = node.Style, Tag = node.Tag };
        }
    }

    static JToken ToJson(YNode node, YamlFile file)
    {
        JToken token;
        switch (node)
        {
            case YMap m:
                var obj = new JObject();
                foreach (var (k, v) in m.Entries)
                {
                    var prop = new JProperty(k.Value, ToJson(v, file));
                    obj.Add(prop);
                    file.TokenToNode[prop] = k;
                }
                token = obj;
                break;
            case YSeq s:
                token = new JArray(s.Items.Select(i => ToJson(i, file)));
                break;
            case YScalar sc:
                token = ScalarToJson(sc);
                break;
            default: throw new InvalidOperationException();
        }
        file.TokenToNode[token] = node;
        return token;
    }

    public static JValue ScalarToJson(YScalar sc)
    {
        if (sc.Tag is "tag:yaml.org,2002:str" || !sc.IsPlain) return new JValue(sc.Value);
        var v = sc.Value;
        switch (v)
        {
            case "" or "~" or "null" or "Null" or "NULL": return JValue.CreateNull();
            case "true" or "True" or "TRUE": return new JValue(true);
            case "false" or "False" or "FALSE": return new JValue(false);
        }
        var kind = Karu.Shared.ModelYamlReader.ClassifyScalar(v, sc.Style, sc.Tag);
        if (kind == Karu.Shared.ModelYamlScalarKind.Integer && long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)) return new JValue(l);
        if ((kind == Karu.Shared.ModelYamlScalarKind.Integer || kind == Karu.Shared.ModelYamlScalarKind.Float) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return new JValue(d);
        return new JValue(v);
    }
}
