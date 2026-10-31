// Shared between the source generator (netstandard2.0) and the runtime (net10.0) as a linked file.
// Keep it netstandard2.0-safe: no records, no init accessors, no newer BCL APIs.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YamlDotNet.RepresentationModel;

namespace Karu.Model.Yaml
{
    public sealed class YamlField
    {
        public string Name = "";
        public string Type = "";            // string | int | decimal | bool | date | enum | ref
        public bool Required;
        public string? Ref;                 // Feature.Element for ref fields
        public string? Computed;            // contract name for computed fields
        public List<string> Values = new List<string>(); // enum values
    }

    public sealed class YamlEntity
    {
        public string Name = "";
        public List<YamlField> Fields = new List<YamlField>();
        public List<KeyValuePair<string, string>> Children = new List<KeyValuePair<string, string>>(); // name -> entity
    }

    public sealed class YamlContract
    {
        public string Name = "";
        public string Kind = "";            // calculation | rule
        public string Input = "";           // entity name
        public string? Output;              // calculations only
    }

    public sealed class YamlFeature
    {
        public string Name = "";            // PascalCase feature name, from the file name
        public string Path = "";
        public List<YamlEntity> Entities = new List<YamlEntity>();
        public List<YamlContract> Contracts = new List<YamlContract>();
    }

    public sealed class ModelYamlException : Exception
    {
        public ModelYamlException(string message, int line = 0, int column = 0) : base(message) { Line = line; Column = column; }
        public int Line { get; }
        public int Column { get; }
    }

    public static class ModelYaml
    {
        public static string FeatureNameFromPath(string path)
        {
            var file = System.IO.Path.GetFileName(path);
            var stem = file.EndsWith(".app.yaml", StringComparison.OrdinalIgnoreCase) ? file.Substring(0, file.Length - ".app.yaml".Length) : System.IO.Path.GetFileNameWithoutExtension(file);
            return string.Concat(stem.Split(new[] { '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));
        }

        public static YamlFeature Parse(string path, string text)
        {
            var stream = new YamlStream();
            try { stream.Load(new StringReader(text)); }
            catch (YamlDotNet.Core.YamlException e) { throw new ModelYamlException(e.Message, (int)e.Start.Line, (int)e.Start.Column); }

            var feature = new YamlFeature { Name = FeatureNameFromPath(path), Path = path };
            if (stream.Documents.Count == 0) return feature;
            if (!(stream.Documents[0].RootNode is YamlMappingNode root)) throw new ModelYamlException("Root of an .app.yaml must be a mapping");

            if (Child(root, "entities") is YamlMappingNode entities)
            {
                foreach (var e in entities.Children)
                {
                    var entity = new YamlEntity { Name = Scalar(e.Key) };
                    var body = e.Value as YamlMappingNode ?? throw Err(e.Value, "Entity '" + entity.Name + "' must be a mapping");
                    if (Child(body, "fields") is YamlMappingNode fields)
                    {
                        foreach (var f in fields.Children)
                        {
                            var field = new YamlField { Name = Scalar(f.Key) };
                            var fb = f.Value as YamlMappingNode ?? throw Err(f.Value, "Field '" + entity.Name + "." + field.Name + "' must be a mapping");
                            field.Ref = OptScalar(fb, "ref");
                            field.Type = OptScalar(fb, "type") ?? (field.Ref != null ? "ref" : throw Err(fb, "Field '" + entity.Name + "." + field.Name + "' has no type"));
                            field.Required = OptScalar(fb, "required") == "true";
                            field.Computed = OptScalar(fb, "computed");
                            if (Child(fb, "values") is YamlSequenceNode values) field.Values = values.Children.Select(Scalar).ToList();
                            entity.Fields.Add(field);
                        }
                    }
                    if (Child(body, "children") is YamlMappingNode children)
                        foreach (var c in children.Children)
                            entity.Children.Add(new KeyValuePair<string, string>(Scalar(c.Key), Scalar(c.Value)));
                    feature.Entities.Add(entity);
                }
            }

            if (Child(root, "contracts") is YamlMappingNode contracts)
            {
                foreach (var c in contracts.Children)
                {
                    var body = c.Value as YamlMappingNode ?? throw Err(c.Value, "Contract must be a mapping");
                    feature.Contracts.Add(new YamlContract
                    {
                        Name = Scalar(c.Key),
                        Kind = OptScalar(body, "kind") ?? throw Err(body, "Contract '" + Scalar(c.Key) + "' has no kind"),
                        Input = OptScalar(body, "input") ?? throw Err(body, "Contract '" + Scalar(c.Key) + "' has no input"),
                        Output = OptScalar(body, "output"),
                    });
                }
            }
            return feature;
        }

        static YamlNode? Child(YamlMappingNode node, string key)
        {
            foreach (var kv in node.Children)
                if (kv.Key is YamlScalarNode s && s.Value == key) return kv.Value;
            return null;
        }

        static string? OptScalar(YamlMappingNode node, string key) => Child(node, key) is YamlScalarNode s ? s.Value : null;

        static string Scalar(YamlNode node) => node is YamlScalarNode s && s.Value != null ? s.Value : throw Err(node, "Expected a scalar");

        static ModelYamlException Err(YamlNode node, string message) => new ModelYamlException(message, (int)node.Start.Line, (int)node.Start.Column);
    }
}
