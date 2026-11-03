using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Karu.Shared;

internal enum ModelYamlNodeKind { Scalar, Mapping, Sequence }
internal enum ModelYamlScalarKind { String, Null, Boolean, Integer, Float }

internal sealed class ModelYamlNode
{
    internal ModelYamlNodeKind Kind { get; set; }
    internal string File { get; set; } = string.Empty;
    internal int Line { get; set; }
    internal int Column { get; set; }
    internal string Value { get; set; } = string.Empty;
    internal ScalarStyle Style { get; set; }
    internal string? Tag { get; set; }
    internal ModelYamlScalarKind ScalarKind { get; set; }
    internal List<KeyValuePair<ModelYamlNode, ModelYamlNode>> Entries { get; } = new List<KeyValuePair<ModelYamlNode, ModelYamlNode>>();
    internal List<ModelYamlNode> Items { get; } = new List<ModelYamlNode>();
}

internal sealed class ModelYamlDiagnostic
{
    internal ModelYamlDiagnostic(string file, int line, int column, string code, string message)
    { File = file; Line = line; Column = column; Code = code; Message = message; }
    internal string File { get; }
    internal int Line { get; }
    internal int Column { get; }
    internal string Code { get; }
    internal string Message { get; }
}

internal sealed class ModelYamlParseResult
{
    internal ModelYamlNode? Root { get; set; }
    internal List<ModelYamlDiagnostic> Diagnostics { get; } = new List<ModelYamlDiagnostic>();
}

internal static class ModelYamlReader
{
    private static readonly Regex IntRx = new Regex(@"^[-+]?[0-9]+$", RegexOptions.Compiled);
    private static readonly Regex FloatRx = new Regex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$", RegexOptions.Compiled);

    internal static ModelYamlParseResult Parse(string text, string file)
    {
        var result = new ModelYamlParseResult();
        var lastLine = 1; var lastColumn = 1;
        try
        {
            var parser = new Parser(new StringReader(text));
            parser.Consume<StreamStart>();
            if (parser.Accept<StreamEnd>(out _)) result.Root = new ModelYamlNode { Kind = ModelYamlNodeKind.Mapping, File = file, Line = 1, Column = 1 };
            else
            {
                parser.Consume<DocumentStart>();
                result.Root = ReadNode(parser, file, result, ref lastLine, ref lastColumn);
                parser.Consume<DocumentEnd>();
                if (parser.Accept<DocumentStart>(out var second)) result.Diagnostics.Add(new ModelYamlDiagnostic(file, (int)second.Start.Line, (int)second.Start.Column, "KARU103", "only one YAML document is allowed per file; remove the '---' separator"));
            }
        }
        catch (InvalidOperationException ex)
        {
            result.Diagnostics.Add(new ModelYamlDiagnostic(file, lastLine, lastColumn, "KARU101", "YAML syntax error: the file could not be read after this point. Check for an unclosed '[' or '{' or a missing quote" + $" (parser: {ex.Message})"));
            result.Root = null;
        }
        catch (YamlException ex)
        {
            var at = ex.End.Line > ex.Start.Line ? ex.End : ex.Start;
            var line = (int)at.Line; var col = (int)at.Column;
            if (ex.Message.IndexOf("tab", StringComparison.OrdinalIgnoreCase) >= 0)
            { var lines = text.Split('\n'); var i = Array.FindIndex(lines, l => l.TakeWhile(char.IsWhiteSpace).Contains('\t')); if (i >= 0) { line = i + 1; col = lines[i].IndexOf('\t') + 1; } }
            var message = ex.Message; var ix = message.IndexOf("): ", StringComparison.Ordinal);
            result.Diagnostics.Add(new ModelYamlDiagnostic(file, line, col, "KARU101", "YAML syntax error: " + (ix >= 0 ? message.Substring(ix + 3) : message)));
            result.Root = null;
        }
        return result;
    }

    private static ModelYamlNode ReadNode(IParser parser, string file, ModelYamlParseResult result, ref int lastLine, ref int lastColumn)
    {
        if (parser.Current != null) { lastLine = (int)parser.Current.Start.Line; lastColumn = (int)parser.Current.Start.Column; }
        if (parser.TryConsume<Scalar>(out var s))
        {
            CheckAnchor(s, file, result);
            var node = new ModelYamlNode { Kind = ModelYamlNodeKind.Scalar, File = file, Line = (int)s.Start.Line, Column = (int)s.Start.Column, Value = s.Value, Style = s.Style, Tag = s.Tag.IsEmpty ? null : s.Tag.Value };
            node.ScalarKind = ClassifyScalar(node.Value, node.Style, node.Tag); return node;
        }
        if (parser.TryConsume<MappingStart>(out var ms))
        {
            CheckAnchor(ms, file, result); var map = new ModelYamlNode { Kind = ModelYamlNodeKind.Mapping, File = file, Line = (int)ms.Start.Line, Column = (int)ms.Start.Column }; var seen = new Dictionary<string, ModelYamlNode>();
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var keyNode = ReadNode(parser, file, result, ref lastLine, ref lastColumn); var value = ReadNode(parser, file, result, ref lastLine, ref lastColumn);
                if (keyNode.Kind != ModelYamlNodeKind.Scalar) { result.Diagnostics.Add(new ModelYamlDiagnostic(file, keyNode.Line, keyNode.Column, "KARU104", "keys must be plain names, not lists or mappings")); continue; }
                if (keyNode.Value == "<<") { result.Diagnostics.Add(new ModelYamlDiagnostic(file, keyNode.Line, keyNode.Column, "KARU105", "merge keys ('<<') are not supported in models; write the keys out")); continue; }
                if (seen.TryGetValue(keyNode.Value, out var first)) { result.Diagnostics.Add(new ModelYamlDiagnostic(file, keyNode.Line, keyNode.Column, "KARU501", $"'{keyNode.Value}' is defined twice in the same block (first at line {first.Line}); names must be unique")); continue; }
                seen.Add(keyNode.Value, keyNode); map.Entries.Add(new KeyValuePair<ModelYamlNode, ModelYamlNode>(keyNode, value));
            }
            return map;
        }
        if (parser.TryConsume<SequenceStart>(out var ss))
        {
            CheckAnchor(ss, file, result); var seq = new ModelYamlNode { Kind = ModelYamlNodeKind.Sequence, File = file, Line = (int)ss.Start.Line, Column = (int)ss.Start.Column };
            while (!parser.TryConsume<SequenceEnd>(out _)) seq.Items.Add(ReadNode(parser, file, result, ref lastLine, ref lastColumn)); return seq;
        }
        if (parser.TryConsume<AnchorAlias>(out var alias))
        { result.Diagnostics.Add(new ModelYamlDiagnostic(file, (int)alias.Start.Line, (int)alias.Start.Column, "KARU105", $"aliases ('*{alias.Value}') are not supported in models; repeat the value instead")); return new ModelYamlNode { Kind = ModelYamlNodeKind.Scalar, File = file, Line = (int)alias.Start.Line, Column = (int)alias.Start.Column }; }
        var ev = parser.Current!; throw new YamlException(ev.Start, ev.End, $"unexpected YAML event {ev.GetType().Name}");
    }

    private static void CheckAnchor(NodeEvent ev, string file, ModelYamlParseResult result)
    { if (!ev.Anchor.IsEmpty) result.Diagnostics.Add(new ModelYamlDiagnostic(file, (int)ev.Start.Line, (int)ev.Start.Column, "KARU105", $"anchors ('&{ev.Anchor.Value}') are not supported in models; repeat the value instead")); }

    internal static ModelYamlScalarKind ClassifyScalar(string value, ScalarStyle style, string? tag)
    {
        if (tag == "tag:yaml.org,2002:str" || style != ScalarStyle.Plain) return ModelYamlScalarKind.String;
        if (value == "" || value == "~" || value == "null" || value == "Null" || value == "NULL") return ModelYamlScalarKind.Null;
        if (value == "true" || value == "True" || value == "TRUE" || value == "false" || value == "False" || value == "FALSE") return ModelYamlScalarKind.Boolean;
        if (IntRx.IsMatch(value)) return ModelYamlScalarKind.Integer;
        if (FloatRx.IsMatch(value)) return ModelYamlScalarKind.Float;
        return ModelYamlScalarKind.String;
    }
}
