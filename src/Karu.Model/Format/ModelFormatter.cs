using System.Text;
using Karu.Shared;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Karu.Model.Format;

/// <summary>Which model file is formatted. The short field form (ADR-0030) applies to application files only
/// (<c>app.yaml</c> and <c>features/*/*.app.yaml</c>). The top-level keys are sections, always block style, except in
/// infrastructure files (<c>infra/*.yaml</c>), where they name data sources and the like.</summary>
public enum ModelFileKind { Application, Ui, Scenarios, Infrastructure, Storage }

/// <summary>A file the formatter cannot rewrite: a YAML syntax error, or a construct the model format refuses anyway
/// (anchors, aliases, tags, complex keys, more than one document). Nothing is written for it.</summary>
public sealed class ModelFormatException(int line, int col, string message) : Exception(message)
{
    public int Line { get; } = line;
    public int Col { get; } = col;
}

/// <summary>Writes a model file in the model style (add-model-format design D2): block style for the structure, flow
/// style for small leaf maps and lists, short fields in application files, YAML 1.2 quoting only where it is needed.
/// Every comment and the order of keys are kept (design D3); blank lines between entries are kept, at most one.
/// Formatting a formatted text returns it unchanged. The caller checks that the model still loads the same (D4).</summary>
public static class ModelFormatter
{
    /// <summary>The longest line a flow map or list may make, with its indentation and key (design D2 rule 3).</summary>
    public const int MaxLine = 120;

    static readonly HashSet<string> SectionEntries = ["entities", "commands", "queries", "contracts", "pages", "scenarios"];
    static readonly HashSet<string> StructuralMaps = ["fields", "input", "children", "sets", "where"];
    static readonly HashSet<string> Conditions = ["all", "any", "not"];

    /// <summary>The kind of a model file from its path relative to the model folder, or null for a file that
    /// <c>karu fmt</c> leaves alone (design D6).</summary>
    public static ModelFileKind? KindOf(string relativePath)
    {
        var parts = relativePath.Replace('\\', '/').Split('/');
        var name = parts[^1];
        if (parts.Length == 1 && name == "app.yaml") return ModelFileKind.Application;
        if (parts.Length == 2 && parts[0] == "infra" && name.EndsWith(".yaml", StringComparison.Ordinal)) return ModelFileKind.Infrastructure;
        if (parts.Length == 3 && parts[0] == "infra" && parts[1] == "storage" && name.EndsWith(".yaml", StringComparison.Ordinal)) return ModelFileKind.Storage;
        if (parts.Length != 3 || parts[0] != "features" || !name.StartsWith(parts[1] + ".", StringComparison.Ordinal)) return null;
        return name[(parts[1].Length + 1)..] switch
        {
            "app.yaml" => ModelFileKind.Application,
            "ui.yaml" => ModelFileKind.Ui,
            "scenarios.yaml" => ModelFileKind.Scenarios,
            _ => null,
        };
    }

    public static string Format(string text, ModelFileKind kind)
    {
        text = text.Replace("\r\n", "\n");
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var lines = text.Split('\n');
        var root = Read(text);
        var comments = CommentScanner.Scan(text, lines);
        var header = new List<string?>();
        if (root != null) Attach(root, comments, lines, header);
        else header.AddRange(Trivia(comments, lines));

        var output = new Writer(kind);
        output.Trivia(header, 0, first: true);
        if (root != null) output.Root(root);
        var result = string.Join("\n", output.Lines).TrimEnd('\n');
        return result.Length == 0 ? "" : result + "\n";
    }

    /// <summary>A loaded tree as text without positions, quoting or the order of keys within a map: two trees with the
    /// same text hold the same values of the same kinds (string, number, boolean, null). Used by the safety check of
    /// <c>karu fmt</c> (design D4), which compares field order through the metamodel. For an application file
    /// (<paramref name="application"/>), <c>required: false</c> counts as absent: it is the default, and the short
    /// form <c>T?</c> expands to it.</summary>
    public static string Canonical(Karu.Model.Yaml.YNode? node, bool application = false) => node switch
    {
        Karu.Model.Yaml.YScalar s => ModelYamlReader.ClassifyScalar(s.Value, s.Style, s.Tag) + ":" + System.Text.Json.JsonSerializer.Serialize(s.Value),
        Karu.Model.Yaml.YMap m => "{" + string.Join(",", m.Entries
            .Where(e => !(application && e.Key.Value == "required" && e.Value is Karu.Model.Yaml.YScalar { IsPlain: true, Value: "false" }))
            .Select(e => Canonical(e.Key, application) + "=" + Canonical(e.Value, application)).Order(StringComparer.Ordinal)) + "}",
        Karu.Model.Yaml.YSeq q => "[" + string.Join(",", q.Items.Select(i => Canonical(i, application))) + "]",
        _ => "~",
    };

    // ---- the tree, with positions ----

    enum Kind { Scalar, Map, Seq }

    sealed class Node
    {
        public Kind Kind;
        public string Value = "";
        public ScalarStyle Style;
        public ModelYamlScalarKind ScalarKind;
        public bool Flow;
        public int Line, Col, EndLine;
        public readonly List<Slot> Slots = [];
        /// <summary>Comments (and blank lines, as null) after the last entry, at the entries' indentation.</summary>
        public readonly List<string?> End = [];
        public Slot? Owner;
        public bool IsEmptyNull => Kind == Kind.Scalar && Style == ScalarStyle.Plain && Value.Length == 0;
    }

    /// <summary>A map entry (with its key) or a list item (no key), with the comments attached to it.</summary>
    sealed class Slot
    {
        public Node? Key;
        public Node Value = null!;
        public Node Parent = null!;
        public int Line, Col, Depth;
        /// <summary>Full-line comments and blank lines (null) before the entry.</summary>
        public readonly List<string?> Leading = [];
        public string? Trailing;
    }

    static Node? Read(string text)
    {
        try
        {
            var parser = new Parser(new StringReader(text));
            parser.Consume<StreamStart>();
            if (parser.Accept<StreamEnd>(out _)) return null;
            parser.Consume<DocumentStart>();
            var root = ReadNode(parser, text.Split('\n'), 0);
            parser.Consume<DocumentEnd>();
            if (parser.Accept<DocumentStart>(out var second))
                throw new ModelFormatException((int)second.Start.Line, (int)second.Start.Column, "only one YAML document is allowed per file");
            return root;
        }
        catch (YamlException ex)
        {
            throw new ModelFormatException((int)ex.Start.Line, (int)ex.Start.Column, "YAML syntax error: " + ex.Message);
        }
    }

    static Node ReadNode(IParser parser, string[] lines, int depth)
    {
        if (parser.Current is NodeEvent { Anchor.IsEmpty: false } anchored)
            throw new ModelFormatException((int)anchored.Start.Line, (int)anchored.Start.Column, "anchors are not supported in models");
        if (parser.TryConsume<Scalar>(out var s))
        {
            var tag = s.Tag.IsEmpty ? null : s.Tag.Value;
            if (tag != null && tag != "tag:yaml.org,2002:str")
                throw new ModelFormatException((int)s.Start.Line, (int)s.Start.Column, $"the tag '{tag}' is not supported in models");
            return new Node
            {
                Kind = Kind.Scalar, Value = s.Value, Style = s.Style, ScalarKind = ModelYamlReader.ClassifyScalar(s.Value, s.Style, tag),
                Line = (int)s.Start.Line, Col = (int)s.Start.Column,
                // A block scalar ends at column 1 of the line after its last line.
                EndLine = s.End.Column == 1 && s.End.Line > s.Start.Line ? (int)s.End.Line - 1 : (int)s.End.Line,
            };
        }
        if (parser.TryConsume<MappingStart>(out var ms))
        {
            var map = new Node { Kind = Kind.Map, Flow = ms.Style == MappingStyle.Flow, Line = (int)ms.Start.Line, Col = (int)ms.Start.Column };
            map.EndLine = map.Line;
            while (true)
            {
                if (parser.TryConsume<MappingEnd>(out var end)) { if (map.Flow) map.EndLine = (int)end.End.Line; break; }
                var key = ReadNode(parser, lines, depth + 1);
                if (key.Kind != Kind.Scalar) throw new ModelFormatException(key.Line, key.Col, "keys must be plain names, not lists or maps");
                var value = ReadNode(parser, lines, depth + 1);
                var slot = new Slot { Key = key, Value = value, Parent = map, Line = key.Line, Col = key.Col, Depth = depth };
                value.Owner = slot;
                map.Slots.Add(slot);
                map.EndLine = Math.Max(map.EndLine, value.EndLine);
            }
            return map;
        }
        if (parser.TryConsume<SequenceStart>(out var ss))
        {
            var seq = new Node { Kind = Kind.Seq, Flow = ss.Style == SequenceStyle.Flow, Line = (int)ss.Start.Line, Col = (int)ss.Start.Column };
            seq.EndLine = seq.Line;
            while (true)
            {
                if (parser.TryConsume<SequenceEnd>(out var end)) { if (seq.Flow) seq.EndLine = (int)end.End.Line; break; }
                var value = ReadNode(parser, lines, depth + 1);
                var (line, col) = seq.Flow ? (value.Line, value.Col) : Dash(lines, value);
                var slot = new Slot { Value = value, Parent = seq, Line = line, Col = col, Depth = depth };
                value.Owner = slot;
                seq.Slots.Add(slot);
                seq.EndLine = Math.Max(seq.EndLine, value.EndLine);
            }
            return seq;
        }
        var ev = parser.Current!;
        if (ev is AnchorAlias)
            throw new ModelFormatException((int)ev.Start.Line, (int)ev.Start.Column, "aliases are not supported in models");
        throw new ModelFormatException((int)ev.Start.Line, (int)ev.Start.Column, $"unexpected YAML event {ev.GetType().Name}");
    }

    /// <summary>The line and column of the dash of a block list item: before its value on the same line, or alone
    /// on an earlier line (<c>-</c> followed by the value on the next lines).</summary>
    static (int Line, int Col) Dash(string[] lines, Node value)
    {
        var source = lines[value.Line - 1];
        for (var i = Math.Min(value.Col - 2, source.Length - 1); i >= 0; i--)
        {
            if (source[i] == '-' && (i + 1 >= source.Length || source[i + 1] == ' ')) return (value.Line, i + 1);
            if (source[i] != ' ') break;
        }
        for (var l = value.Line - 1; l >= 1; l--)
        {
            var text = lines[l - 1];
            var trimmed = text.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            // A dash alone on its line, perhaps with a comment after it.
            var at = text.IndexOf('-');
            var rest = text[(at + 1)..].Trim();
            if (at >= 0 && text[..at].Trim().Length == 0 && (rest.Length == 0 || rest.StartsWith('#'))) return (l, at + 1);
            break;
        }
        return (value.Line, value.Col);
    }

    // ---- comments and blank lines (design D3) ----

    static List<string?> Trivia(List<SourceComment> comments, string[] lines)
    {
        var result = new List<string?>();
        var byLine = comments.ToDictionary(c => c.Line);
        for (var i = 0; i < lines.Length; i++)
            if (byLine.TryGetValue(i + 1, out var c)) result.Add(c.Text);
            else if (lines[i].Trim().Length == 0 && result.Count > 0) result.Add(null);
        return result;
    }

    /// <summary>Attaches each comment to a slot or a container. A trailing comment goes to the outermost entry that
    /// starts and ends on its line, else to the innermost entry that starts on it. A full-line comment goes before the next
    /// entry, unless it is indented deeper than that entry: then it closes the deepest finished block it fits.</summary>
    static void Attach(Node root, List<SourceComment> comments, string[] lines, List<string?> header)
    {
        var slots = new List<Slot>();
        void Collect(Node n) { foreach (var s in n.Slots) { slots.Add(s); Collect(s.Value); } }
        Collect(root);

        // Lines inside a block scalar or a multi-line quoted scalar are content, never blank lines between entries.
        var content = new bool[lines.Length + 2];
        void Mark(Node n)
        {
            if (n.Kind == Kind.Scalar) for (var l = n.Line; l <= n.EndLine && l < content.Length; l++) content[l] = true;
            foreach (var s in n.Slots) { if (s.Key != null) Mark(s.Key); Mark(s.Value); }
        }
        Mark(root);

        var fullLine = new Dictionary<int, SourceComment>();
        foreach (var c in comments)
        {
            if (!c.Inline) { fullLine[c.Line] = c; continue; }
            var target = slots.Where(s => s.Line == c.Line && s.Value.EndLine == c.Line).OrderBy(s => s.Depth).FirstOrDefault()
                ?? slots.Where(s => s.Line == c.Line).OrderByDescending(s => s.Depth).FirstOrDefault()
                ?? slots.Where(s => s.Value.EndLine == c.Line).OrderBy(s => s.Depth).FirstOrDefault();
            if (target != null && target.Trailing == null) target.Trailing = c.Text;
            else fullLine[c.Line] = c with { Inline = false };
        }

        var startsAt = slots.GroupBy(s => s.Line).ToDictionary(g => g.Key, g => g.OrderBy(s => s.Depth).First());
        var pendingBlank = false;
        for (var line = 1; line <= lines.Length; line++)
        {
            if (fullLine.TryGetValue(line, out var c))
            {
                var list = FullLineTarget(root, slots, c, header);
                if (pendingBlank) list.Add(null);
                list.Add(c.Text);
                pendingBlank = false;
            }
            else if (startsAt.TryGetValue(line, out var slot))
            {
                if (pendingBlank) slot.Leading.Add(null);
                pendingBlank = false;
            }
            else if (!content[line] && lines[line - 1].Trim().Length == 0) pendingBlank = true;
            else pendingBlank = false;
        }
    }

    static List<string?> FullLineTarget(Node root, List<Slot> slots, SourceComment c, List<string?> header)
    {
        Slot? previous = null, next = null;
        foreach (var s in slots)
        {
            if (s.Line < c.Line) previous = s;
            else if (s.Line > c.Line) { next = s; break; }
        }
        if (next != null && c.Col <= next.Col) return next.Leading;
        if (previous != null)
        {
            var open = new HashSet<Node>();
            for (var n = next?.Parent; n != null; n = n.Owner?.Parent) open.Add(n);
            for (var n = previous.Parent; n != null; n = n.Owner?.Parent)
                if (!open.Contains(n) && n.Slots.Count > 0 && n.Slots[0].Col <= c.Col) return n.End;
        }
        if (next != null) return next.Leading;
        if (previous == null) return header;
        return root.Kind == Kind.Scalar ? header : root.End;
    }

    // ---- writing (design D2) ----

    sealed class Writer(ModelFileKind kind)
    {
        public readonly List<string> Lines = [];

        public void Root(Node root)
        {
            if (root.Kind == Kind.Scalar)
            {
                if (Literal(root, 0) is { } literal) { Lines.Add(literal.Header.TrimStart()); Lines.AddRange(literal.Body); }
                else Lines.Add(Text(root, flow: false, key: false));
                return;
            }
            if (root.Slots.Count == 0) { Lines.Add(root.Kind == Kind.Map ? "{}" : "[]"); Trivia(root.End, 0, false); return; }
            Block(root, 0, []);
        }

        /// <summary>Writes comments and blank lines (null, at most one in a row). Blank lines before the first comment
        /// or entry of a block (<paramref name="first"/>) and at the top of the file are dropped.</summary>
        public void Trivia(List<string?> trivia, int indent, bool first)
        {
            var started = !first;
            var blank = false;
            foreach (var item in trivia)
            {
                if (item == null) { blank = true; continue; }
                if (blank && started && Lines.Count > 0) Lines.Add("");
                blank = false;
                Lines.Add(new string(' ', indent) + item);
                started = true;
            }
            if (blank && started && Lines.Count > 0) Lines.Add("");
        }

        void Block(Node node, int indent, List<string> path)
        {
            for (var i = 0; i < node.Slots.Count; i++)
            {
                var slot = node.Slots[i];
                Trivia(slot.Leading, indent, first: i == 0);
                if (node.Kind == Kind.Map) Entry(slot, indent, path);
                else Item(slot, indent, path);
            }
            Trivia(node.End, indent, first: false);
        }

        void Entry(Slot slot, int indent, List<string> path)
        {
            var pad = new string(' ', indent);
            var key = Text(slot.Key!, flow: false, key: true);
            var childPath = new List<string>(path) { slot.Key!.Value };
            var value = slot.Value;
            var trailing = slot.Trailing == null ? "" : " " + slot.Trailing;
            if (kind == ModelFileKind.Application && ShortField(childPath, value) is { } shortForm)
            {
                Lines.Add(pad + key + ": " + shortForm + trailing);
                return;
            }
            if (value.Kind == Kind.Scalar)
            {
                if (Literal(value, indent + 2) is { } literal)
                {
                    Lines.Add(pad + key + ": " + literal.Header + trailing);
                    Lines.AddRange(literal.Body);
                }
                else if (value.IsEmptyNull) Lines.Add(pad + key + ":" + trailing);
                else Lines.Add(pad + key + ": " + Text(value, flow: false, key: false) + trailing);
                return;
            }
            if (value.Slots.Count == 0 && value.End.All(t => t == null))
            {
                Lines.Add(pad + key + ": " + (value.Kind == Kind.Map ? "{}" : "[]") + trailing);
                return;
            }
            if (Flowable(value, childPath) && FlowText(value) is var flow && indent + key.Length + 2 + flow.Length <= MaxLine)
            {
                Lines.Add(pad + key + ": " + flow + trailing);
                return;
            }
            Lines.Add(pad + key + ":" + trailing);
            Block(value, indent + 2, childPath);
        }

        void Item(Slot slot, int indent, List<string> path)
        {
            var pad = new string(' ', indent);
            var childPath = new List<string>(path) { "[]" };
            var value = slot.Value;
            var trailing = slot.Trailing == null ? "" : " " + slot.Trailing;
            if (value.Kind == Kind.Scalar)
            {
                if (Literal(value, indent + 2) is { } literal)
                {
                    Lines.Add(pad + "- " + literal.Header + trailing);
                    Lines.AddRange(literal.Body);
                }
                else if (value.IsEmptyNull) Lines.Add(pad + "-" + trailing);
                else Lines.Add(pad + "- " + Text(value, flow: false, key: false) + trailing);
                return;
            }
            if (value.Slots.Count == 0 && value.End.All(t => t == null))
            {
                Lines.Add(pad + "- " + (value.Kind == Kind.Map ? "{}" : "[]") + trailing);
                return;
            }
            if (Flowable(value, childPath) && FlowText(value) is var flow && indent + 2 + flow.Length <= MaxLine)
            {
                Lines.Add(pad + "- " + flow + trailing);
                return;
            }
            if (slot.Trailing != null)
            {
                // "- # comment" on its own line, the block below it.
                Lines.Add(pad + "-" + trailing);
                Block(value, indent + 2, childPath);
                return;
            }
            // The first entry goes on the dash line; comments before it go above the dash.
            var first = value.Slots[0];
            var hoisted = first.Leading.Where(t => t != null).ToList();
            first.Leading.Clear();
            Trivia(hoisted, indent + 2, first: true);
            var start = Lines.Count;
            Block(value, indent + 2, childPath);
            Lines[start] = pad + "- " + Lines[start][(indent + 2)..];
        }

        /// <summary>Design D2 rules 1, 2 and 4. Rule 3 (the line length) is checked by the caller.</summary>
        bool Flowable(Node node, List<string> path)
        {
            if (node.End.Any(t => t != null) || node.Slots.Any(s => s.Trailing != null || s.Leading.Any(t => t != null))) return false;
            if (node.Kind == Kind.Seq) return node.Slots.All(s => Leaf(s.Value));
            if (Structural(node, path)) return false;
            return node.Slots.All(s => Leaf(s.Value) || s.Value.Kind == Kind.Seq && Flowable(s.Value, [.. path, s.Key!.Value]));
        }

        static bool Leaf(Node n) => n.Kind == Kind.Scalar && !n.IsEmptyNull && !n.Value.Contains('\n')
            && n.Style is not (ScalarStyle.Literal or ScalarStyle.Folded);

        /// <summary>Design D2 rule 4, for maps: the top-level sections (not in infrastructure files), the entries of the model sections, the field,
        /// input, children, sets and where maps, and the nodes of a condition tree (all, any, not and their branches).</summary>
        bool Structural(Node map, List<string> path)
        {
            if (path.Count == 0 || path.Count == 1 && kind != ModelFileKind.Infrastructure) return true;
            if (path.Count >= 2 && SectionEntries.Contains(path[^2])) return true;
            // A storage entry keeps id, softDelete and { column, type } on one line; its columns map has one entry per line.
            if (kind == ModelFileKind.Storage && path.Count == 3 && path[2] == "columns") return true;
            if (StructuralMaps.Contains(path[^1]) || path[^1] == "not") return true;
            if (path.Count >= 2 && path[^1] == "[]" && path[^2] is "all" or "any") return true;
            return map.Slots.Any(s => Conditions.Contains(s.Key!.Value));
        }

        static string FlowText(Node node)
        {
            if (node.Kind == Kind.Seq)
                return "[" + string.Join(", ", node.Slots.Select(s => Text(s.Value, flow: true, key: false))) + "]";
            return "{ " + string.Join(", ", node.Slots.Select(s =>
                Text(s.Key!, flow: true, key: true) + ": " + (s.Value.Kind == Kind.Seq ? FlowText(s.Value) : Text(s.Value, flow: true, key: false)))) + " }";
        }

        /// <summary>The short field form (ADR-0030): <c>{ type|ref|value: T, required: true }</c> is <c>T</c>, without
        /// <c>required: true</c> it is <c>T?</c>. Only for the fields of entities and value objects and command inputs.</summary>
        static string? ShortField(List<string> path, Node value)
        {
            if (path.Count != 4) return null;
            var part = path[0] == "valueObjects" && path[2] == "fields";
            if (!(path[0] == "entities" && path[2] == "fields" || path[0] == "commands" && path[2] == "input" || part)) return null;
            if (value.Kind != Kind.Map) return null;
            if (value.End.Any(t => t != null) || value.Slots.Any(s => s.Trailing != null || s.Leading.Any(t => t != null))) return null;
            string? name = null;
            var required = false;
            foreach (var s in value.Slots)
            {
                var v = s.Value;
                if (v.Kind != Kind.Scalar || v.Style != ScalarStyle.Plain) return null;
                switch (s.Key!.Value)
                {
                    case "type":
                        if (name != null || !(FieldShorthand.IsBuiltIn(v.Value) || FieldShorthand.IsTypeName(v.Value))) return null;
                        name = v.Value;
                        break;
                    case "ref" or "value":
                        if (part || name != null || FieldShorthand.IsBuiltIn(v.Value) || !FieldShorthand.IsTypeName(v.Value)) return null;
                        name = v.Value;
                        break;
                    case "required":
                        if (v.ScalarKind != ModelYamlScalarKind.Boolean || !bool.TryParse(v.Value, out required)) return null;
                        break;
                    default:
                        return null;
                }
            }
            return name == null ? null : required ? name : name + "?";
        }

        /// <summary>A multi-line value written as a literal block scalar was written as one: kept as a literal block.</summary>
        static (string Header, List<string> Body)? Literal(Node n, int indent)
        {
            if (n.Kind != Kind.Scalar || n.Style is not (ScalarStyle.Literal or ScalarStyle.Folded)) return null;
            var value = n.Value;
            var trailing = value.Length - value.TrimEnd('\n').Length;
            var core = value[..(value.Length - trailing)];
            if (core.Length == 0) return null;
            var header = "|" + (core[0] == ' ' ? "2" : "") + (trailing == 0 ? "-" : trailing == 1 ? "" : "+");
            var body = core.Split('\n').Select(l => l.Length == 0 ? "" : new string(' ', indent) + l).ToList();
            for (var i = 1; i < trailing; i++) body.Add("");
            // Only when it reads back as the same value; otherwise the value is quoted.
            var probe = "k: " + header + "\n" + string.Join("\n", core.Split('\n').Select(l => l.Length == 0 ? "" : "  " + l))
                + string.Concat(Enumerable.Repeat("\n", Math.Max(trailing, 1)));
            return ReadsBack(Probe.BlockValue, probe, value, ScalarStyle.Literal) ? (header, body) : null;
        }

        /// <summary>A key or value as YAML 1.2 needs it: plain when it reads back as the same text and the same kind of
        /// value (string, number, boolean, null), else single-quoted, else double-quoted with escapes.</summary>
        static string Text(Node n, bool flow, bool key)
        {
            if (Plain(n.Value, n.ScalarKind, flow, key)) return n.Value;
            if (n.Value.Any(ch => ch < ' ' || ch == '\u007f') || n.Value.Contains('\'') && !n.Value.Contains('"'))
                return Double(n.Value);
            return "'" + n.Value.Replace("'", "''") + "'";
        }

        static string Double(string value)
        {
            var sb = new StringBuilder("\"");
            foreach (var ch in value)
                sb.Append(ch switch
                {
                    '\\' => "\\\\", '"' => "\\\"", '\n' => "\\n", '\t' => "\\t", '\r' => "\\r",
                    < ' ' or '\u007f' => $"\\x{(int)ch:x2}",
                    _ => ch.ToString(),
                });
            return sb.Append('"').ToString();
        }

        static readonly Dictionary<(string, bool, bool), bool> PlainCache = [];

        static bool Plain(string value, ModelYamlScalarKind kindOf, bool flow, bool key)
        {
            if (value.Length == 0 || value.Contains('\n')) return false;
            if (ModelYamlReader.ClassifyScalar(value, ScalarStyle.Plain, null) != kindOf) return false;
            lock (PlainCache)
            {
                if (PlainCache.TryGetValue((value, flow, key), out var known)) return known;
                var (mode, probe) = (flow, key) switch
                {
                    (false, false) => (Probe.BlockValue, "k: " + value + "\n"),
                    (false, true) => (Probe.Key, value + ": v\n"),
                    (true, false) => (Probe.FlowValue, "[" + value + "]\n"),
                    (true, true) => (Probe.Key, "{" + value + ": v}\n"),
                };
                return PlainCache[(value, flow, key)] = ReadsBack(mode, probe, value, ScalarStyle.Plain);
            }
        }

        enum Probe { BlockValue, FlowValue, Key }

        /// <summary>True when <paramref name="probe"/> reads back as <paramref name="value"/> in <paramref name="style"/>,
        /// with no tag, anchor or comment: the value of <c>k: …</c>, the item of <c>[…]</c>, or the key of <c>…: v</c>.</summary>
        static bool ReadsBack(Probe mode, string probe, string value, ScalarStyle style)
        {
            try
            {
                var parser = new Parser(new StringReader(probe));
                var scalars = new List<Scalar>();
                var comments = 0;
                while (parser.MoveNext())
                    if (parser.Current is Scalar s) scalars.Add(s);
                    else if (parser.Current is NodeEvent { Anchor.IsEmpty: false } or AnchorAlias) return false;
                var scanner = new Scanner(new StringReader(probe), skipComments: false);
                while (scanner.MoveNext()) if (scanner.Current is YamlDotNet.Core.Tokens.Comment) comments++;
                if (comments != 0) return false;
                bool Is(Scalar s) => s.Value == value && s.Style == style && s.Tag.IsEmpty;
                return mode switch
                {
                    Probe.FlowValue => scalars.Count == 1 && Is(scalars[0]),
                    Probe.BlockValue => scalars.Count == 2 && scalars[0].Value == "k" && Is(scalars[1]),
                    _ => scalars.Count == 2 && Is(scalars[0]) && scalars[1].Value == "v",
                };
            }
            catch (YamlException) { return false; }
        }
    }
}
