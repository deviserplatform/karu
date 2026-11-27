using System;
using System.Collections.Immutable;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Karu.Extensions.Generator;

/// <summary>Compiler-only views over supplied application inputs; no runtime model dependency.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class ModelGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var inputs = context.AdditionalTextsProvider
            .Where(static file => file.Path.EndsWith(".app.yaml", StringComparison.OrdinalIgnoreCase) || Projection.IsManifestFile(file.Path))
            .Select(static (file, ct) => new ModelInput(file.Path, file.GetText(ct)?.ToString()))
            .WithTrackingName("ModelText");
        var parsed = inputs.Select(static (input, ct) => Projection.Parse(input, ct)).WithTrackingName("Parse");
        var outputs = parsed.Collect().Select(static (files, ct) => Generate(files, ct));
        context.RegisterSourceOutput(outputs, static (spc, output) =>
        {
            foreach (var diagnostic in output.Diagnostics) spc.ReportDiagnostic(diagnostic);
            foreach (var source in output.Sources) spc.AddSource(source.Key, SourceText.From(source.Value, Encoding.UTF8));
        });
    }

    static Generation Generate(ImmutableArray<Feature> files, CancellationToken ct)
    {
        var output = new Generation();
        // app.yaml holds only the application types (add-model-format design D5); its own errors are reported once.
        var manifests = files.Where(f => f.IsManifest).OrderBy(f => f.Input.Path, StringComparer.Ordinal).ToArray();
        foreach (var manifest in manifests) output.Diagnostics.AddRange(manifest.Diagnostics);
        var ordered = Resolution.Expand(files.Where(f => !f.IsManifest).OrderBy(f => f.Qualifier, StringComparer.Ordinal).ThenBy(f => f.Input.Path, StringComparer.Ordinal).ToArray(),
            manifests.SelectMany(m => m.Types).ToArray(), manifests.Length != 0, ct);
        var invalid = Resolution.Validate(ordered, output.Diagnostics, ct);
        // A value object used by any optional value field has nullable parts: such a field may hold a partial value.
        var optionalUse = new HashSet<string>(ordered.SelectMany(f => f.Entities.SelectMany(e => e.Fields)
            .Where(field => field.Type == "value" && !field.Required).Select(field => Projection.Qualified(f, field.ValueObject!))), StringComparer.Ordinal);
        foreach (var feature in ordered)
        {
            ct.ThrowIfCancellationRequested();
            if (invalid.Contains(feature)) continue;
            foreach (var valueObject in feature.ValueObjects)
                output.Sources.Add(feature.Qualifier + "." + valueObject.Name + "Value.g.cs", Emission.ValueObject(feature, valueObject, optionalUse.Contains(feature.Qualifier + "." + valueObject.Name)));
            foreach (var entity in feature.Entities)
                output.Sources.Add(feature.Qualifier + "." + entity.Name + ".g.cs", Emission.Entity(feature, entity));
            foreach (var contract in feature.Contracts.Where(c => c.Kind == "calculation" || c.Kind == "rule"))
                output.Sources.Add(feature.Qualifier + "." + contract.Name + (contract.Kind == "calculation" ? "Calculation" : "Rule") + ".g.cs", Emission.Contract(feature, contract));
            foreach (var command in feature.Commands)
                output.Sources.Add(feature.Qualifier + "." + command.Name + "Input.g.cs", HandlerEmission.Input(feature, command));
            foreach (var contract in feature.Contracts.Where(c => c.Kind == "commandHandler"))
                output.Sources.Add(feature.Qualifier + "." + contract.Name + "CommandHandler.g.cs", HandlerEmission.Handler(feature, contract, ordered));
            foreach (var declaration in feature.Events)
                output.Sources.Add(feature.Qualifier + "." + declaration.Name + "Event.g.cs", EventEmission.View(feature, declaration));
            foreach (var contract in feature.Contracts.Where(c => c.Kind == "approverResolver"))
                output.Sources.Add(feature.Qualifier + "." + contract.Name + "ApproverResolver.g.cs", ResolverEmission.Resolver(feature, contract));
            foreach (var contract in feature.Contracts.Where(c => c.Kind == "rowFilter"))
                output.Sources.Add(feature.Qualifier + "." + contract.Name + "RowFilter.g.cs", RowFilterEmission.Filter(feature, contract));
            foreach (var contract in feature.Contracts.Where(c => c.Kind == "eventHandler"))
            {
                var input = Projection.Qualified(feature, contract.Input).Split('.');
                var eventFeature = input[0];
                var eventName = input[1];
                output.Sources.Add(feature.Qualifier + "." + contract.Name + "EventSubscriber.g.cs", EventEmission.Subscriber(feature, contract, eventFeature, eventName));
            }
        }
        // Typed handler data (add-typed-handler-data): one class per feature with a declared target.
        foreach (var pair in Resolution.DataCalls(ordered, invalid, ct))
        {
            ct.ThrowIfCancellationRequested();
            DataEmission.Emit(pair.Key, pair.Value, output);
        }
        return output;
    }
}