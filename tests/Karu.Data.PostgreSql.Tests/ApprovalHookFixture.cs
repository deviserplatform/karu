using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

internal sealed class ApprovalHookFixture : IDisposable, IExtensionInvoker
{
    public ApprovalDecisionFixture Seed { get; }
    public AppModel Model { get; }
    public EntityDef Product { get; }
    public List<WriteRequest> Effects { get; } = [];
    public bool RefuseEvent { get; set; }
    public bool RefuseAfterEffects { get; set; }
    public Action<DbConnection, DbTransaction>? BeforeWrite { get; set; }

    public ApprovalHookFixture(ApprovalRuleDef? rule = null, bool autoSkip = false, bool multiple = false,
        string? emitsOn = null, bool requiredReason = false, IReadOnlyList<ApprovalStepDef>? steps = null)
    {
        Seed = new(rule, requiredReason: requiredReason, autoSkip: autoSkip);
        using (var c = Seed.Open()) c.Execute("SELECT setval(pg_get_serial_sequence('catalogue_product', 'id'), 1, true)"); // Explicit seed id does not advance PostgreSQL sequences.
        Product = Seed.Product with { StateMachines = [new("status", [new("Draft", ["Active"]), new("Active", ["Draft"])])] };
        var feature = Seed.Model.Features.Single();
        var definition = steps is null ? Seed.Definition : Seed.Definition with { Steps = steps };
        var extras = new List<CommandDef>
        {
            new("Enter", "catalogue", Product.QualifiedName, CommandKind.Custom, new("status", ["Active"], "Draft"), null, [], [], ["Manager"]),
            new("Leave", "catalogue", Product.QualifiedName, CommandKind.Custom, new("status", ["Draft"], "Active"), null, [], [], ["Manager"]),
            new("Touch", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null, [], [new("owner", SetToken.User)], ["Manager"]),
            new("Noop", "catalogue", Product.QualifiedName, CommandKind.Custom, null, null, [], [], ["Manager"], "Catalogue.Noop")
        };
        if (emitsOn is "Create" or "Update" or "Delete")
            extras.Add(new(emitsOn, "catalogue", Product.QualifiedName, Enum.Parse<CommandKind>(emitsOn), null, null,
                [], [], [], emits: ["Catalogue.Lifecycle"]));
        else if (emitsOn is not null)
            extras = extras.Select(c => c.Name == emitsOn ? new CommandDef(c.Name, c.Feature, c.Entity, c.Kind, c.Transition, c.AvailableWhen, c.Input, c.Sets, c.Roles, c.Handler, ["Catalogue.Lifecycle"]) : c).ToList();
        Model = Seed.Model with { Features = [feature with
        {
            Entities = [Product, Seed.Effect], Commands = feature.Commands.Concat(extras).ToArray(),
            Approvals = multiple ? [definition, definition with { Name = "Second" }] : [definition],
            Events = [.. feature.Events, new("Lifecycle", "catalogue", [])],
            Subscribers = [.. feature.Subscribers, new("Catalogue.Lifecycle", "Catalogue.LifecycleHook", "catalogue"),
                new("Catalogue.Lifecycle", "Catalogue.AfterHook", "catalogue")]
        }] };
        Synchronize(Model);
    }

    public void Synchronize(AppModel model)
    {
        using var c = Seed.Open(); using var t = c.BeginTransaction();
        new PlatformRegistrySynchronizer(Seed.Provider).Synchronize(model, c, t); t.Commit();
    }
    public AppModel WithoutDefinitions() => Model with { Features = [Model.Features.Single() with { Approvals = [] }] };
    public RecordService Records(AppModel? model = null, ApprovalRuntimeContext? runtime = null) => new(Seed.Provider, model ?? Model, this, runtime ?? Seed.Runtime);
    public CommandService Commands(AppModel? model = null, ApprovalRuntimeContext? runtime = null) =>
        new(Seed.Provider, model ?? Model, extensions: this, approvals: runtime ?? Seed.Runtime)
        { BeforeWrite = (c, t) => { Seed.Writes.Enqueue((c, t)); BeforeWrite?.Invoke(c, t); } };
    public CommandResult Run(string name, AppModel? model = null, ApprovalRuntimeContext? runtime = null) =>
        Commands(model, runtime).Run((model ?? Model).FindCommand("catalogue", name)!, 1, default, Seed.CallerFor());
    public ApprovalRequest[] Requests(long recordId = 1)
    {
        using var c = Seed.Open(); using var t = c.BeginTransaction();
        return Seed.Repository.Requests(c, t, recordId: recordId).ToArray();
    }
    public ApprovalStep[] Steps(long request)
    {
        using var c = Seed.Open(); using var t = c.BeginTransaction();
        return Seed.Repository.Steps(c, t, request).ToArray();
    }
    public void ExistingState(string state)
    {
        using var c = Seed.Open(); c.Execute("UPDATE catalogue_product SET status=@state WHERE id=1", new { state });
    }
    public long Create()
    {
        var result = Records().Create(Product, JsonSerializer.SerializeToElement(new { name = "created" }), Seed.CallerFor());
        Xunit.Assert.Empty(result.Errors); return (long)result.Record!["id"]!;
    }
    public long Enter()
    {
        ExistingState("Active"); Xunit.Assert.Equal(CommandStatus.Ok, Run("Enter").Status);
        return Requests().Last().Id;
    }
    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default) => contract switch
    {
        "Catalogue.Noop" => Task.FromResult(InvocationResult.ForHandler(contract, [], [])),
        "Catalogue.LifecycleHook" => Task.FromResult(InvocationResult.ForSubscriber(contract, RefuseEvent ? "lifecycle refused" : null, Effects)),
        "Catalogue.AfterHook" => Task.FromResult(InvocationResult.ForSubscriber(contract, RefuseAfterEffects ? "after effects refused" : null, [])),
        _ => Seed.InvokeAsync(contract, input, ct)
    };
    public void Dispose() => Seed.Dispose();
}
