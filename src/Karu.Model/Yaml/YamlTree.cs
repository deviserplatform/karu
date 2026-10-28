using System.Globalization;
using System.Text.RegularExpressions;
using Karu.Model.Diagnostics;
using Newtonsoft.Json.Linq;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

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
        try
        {
            var parser = new Parser(new StringReader(text));
            parser.Consume<StreamStart>();
            if (parser.Accept<StreamEnd>(out _))
            {
                file.Root = new YMap { File = displayPath, Line = 1, Col = 1 };
            }
            else
            {
                parser.Consume<DocumentStart>();
                file.Root = ReadNode(parser, displayPath, diags);
                parser.Consume<DocumentEnd>();
                if (parser.Accept<DocumentStart>(out var second))
                    diags.Add(Diagnostic.Error(displayPath, second.Start, Codes.MultipleDocuments,
                        "only one YAML document is allowed per file; remove the '---' separator"));
            }
        }
        catch (InvalidOperationException ex)
        {
            // YamlDotNet 18.1.0 throws InvalidOperationException (not YamlException) for some malformed input,
            // e.g. an unclosed flow sequence at end of file. Report at the last position the parser reached.
            diags.Add(new Diagnostic(displayPath, LastLine, LastCol, Severity.Error, Codes.YamlSyntax,
                "YAML syntax error: the file could not be read after this point. Check for an unclosed '[' or '{' or a missing quote" +
                $" (parser: {ex.Message})"));
            file.Root = null;
            return file;
        }
        catch (YamlException ex)
        {
            // YamlDotNet's Start is sometimes the start of the enclosing construct (e.g. "found a tab character" points
            // at the mapping above); when End is on a later line it is the actual problem position.
            var at = ex.End.Line > ex.Start.Line ? ex.End : ex.Start;
            var (line, col) = ((int)at.Line, (int)at.Column);
            // "found invalid tab as indentation" is reported at 1:1 by YamlDotNet 18.1.0; find the first tab-indented line.
            if (ex.Message.Contains("tab", StringComparison.OrdinalIgnoreCase))
            {
                var lines = text.Split('\n');
                var i = Array.FindIndex(lines, l => l.TakeWhile(char.IsWhiteSpace).Contains('\t'));
                if (i >= 0) (line, col) = (i + 1, lines[i].IndexOf('\t') + 1);
            }
            diags.Add(new Diagnostic(displayPath, line, col, Severity.Error, Codes.YamlSyntax,
                "YAML syntax error: " + CleanYamlMessage(ex)));
            file.Root = null;
            return file;
        }

        if (file.Root != null)
            file.Json = ToJson(file.Root, file);
        return file;
    }

    static string CleanYamlMessage(YamlException ex)
    {
        // YamlDotNet messages look like "(Line: 3, Col: 5, Idx: 20) - (Line: 3, Col: 6, Idx: 21): While scanning ...".
        var msg = ex.Message;
        var i = msg.IndexOf("): ", StringComparison.Ordinal);
        return i >= 0 ? msg[(i + 3)..] : msg;
    }

    [ThreadStatic] static int LastLine, LastCol;

    static YNode ReadNode(IParser parser, string file, List<Diagnostic> diags)
    {
        if (parser.Current is { } cur) { LastLine = (int)cur.Start.Line; LastCol = (int)cur.Start.Column; }
        if (parser.TryConsume<Scalar>(out var s))
        {
            CheckAnchor(s, file, diags);
            return new YScalar
            {
                File = file, Line = (int)s.Start.Line, Col = (int)s.Start.Column,
                Value = s.Value, Style = s.Style, Tag = s.Tag.IsEmpty ? null : s.Tag.Value
            };
        }
        if (parser.TryConsume<MappingStart>(out var ms))
        {
            CheckAnchor(ms, file, diags);
            var map = new YMap { File = file, Line = (int)ms.Start.Line, Col = (int)ms.Start.Column };
            var seen = new Dictionary<string, YScalar>();
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var keyNode = ReadNode(parser, file, diags);
                var value = ReadNode(parser, file, diags);
                if (keyNode is not YScalar key)
                {
                    diags.Add(Diagnostic.Error(keyNode, Codes.KeyNotName, "keys must be plain names, not lists or mappings"));
                    continue;
                }
                if (key.Value == "<<")
                {
                    diags.Add(Diagnostic.Error(key, Codes.AnchorOrMerge, "merge keys ('<<') are not supported in models; write the keys out"));
                    continue;
                }
                if (seen.TryGetValue(key.Value, out var first))
                {
                    diags.Add(Diagnostic.Error(key, Codes.DuplicateKey,
                        $"'{key.Value}' is defined twice in the same block (first at line {first.Line}); names must be unique"));
                    continue;
                }
                seen[key.Value] = key;
                map.Entries.Add(new(key, value));
            }
            return map;
        }
        if (parser.TryConsume<SequenceStart>(out var ss))
        {
            CheckAnchor(ss, file, diags);
            var seq = new YSeq { File = file, Line = (int)ss.Start.Line, Col = (int)ss.Start.Column };
            while (!parser.TryConsume<SequenceEnd>(out _))
                seq.Items.Add(ReadNode(parser, file, diags));
            return seq;
        }
        if (parser.TryConsume<AnchorAlias>(out var alias))
        {
            diags.Add(Diagnostic.Error(file, alias.Start, Codes.AnchorOrMerge,
                $"aliases ('*{alias.Value}') are not supported in models; repeat the value instead"));
            return new YScalar { File = file, Line = (int)alias.Start.Line, Col = (int)alias.Start.Column, Value = "", Style = ScalarStyle.Plain };
        }
        var ev = parser.Current!;
        throw new YamlException(ev.Start, ev.End, $"unexpected YAML event {ev.GetType().Name}");
    }

    static void CheckAnchor(NodeEvent ev, string file, List<Diagnostic> diags)
    {
        if (!ev.Anchor.IsEmpty)
            diags.Add(Diagnostic.Error(file, ev.Start, Codes.AnchorOrMerge,
                $"anchors ('&{ev.Anchor.Value}') are not supported in models; repeat the value instead"));
    }

    // YAML 1.2 core schema resolution for plain scalars (same as the Red Hat YAML extension's default yamlVersion 1.2).
    static readonly Regex IntRx = new(@"^[-+]?[0-9]+$");
    static readonly Regex FloatRx = new(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$");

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
        if (IntRx.IsMatch(v) && long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)) return new JValue(l);
        if (FloatRx.IsMatch(v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return new JValue(d);
        return new JValue(v);
    }
}
