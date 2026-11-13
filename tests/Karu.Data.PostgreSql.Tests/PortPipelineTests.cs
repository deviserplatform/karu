using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// add-connector-ports group 8 on PostgreSQL (design D10): request ids and invocation numbers in the write pipeline, port
/// calls inside the write's transaction, and port failures. The real InProcessInvoker and PortGateway run over an
/// in-test adapter that records its calls. Copied from the SQLite project's PortPipelineTests (keep the copies in step); each test
/// runs in a fresh schema.
/// </summary>
public class PortPipelineTests : IDisposable
{
    private readonly PgSchema _schema = new();

    public PortPipelineTests() => PortShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private PortShop.Db D => new(_schema.Provider, _schema.Open);

    [PostgresFact] public void Two_requests_have_different_ids() => PortPipelineScenarios.Two_requests_have_different_ids(D);
    [PostgresFact] public void Rule_fails_after_the_port_call() => PortPipelineScenarios.Rule_fails_after_the_port_call(D);
    [PostgresFact] public void Handler_refuses_after_the_port_answered() => PortPipelineScenarios.Handler_refuses_after_the_port_answered(D);
    [PostgresFact] public void Timeout_rolls_back_and_raises_PortFailedException() => PortPipelineScenarios.Timeout_rolls_back_and_raises_PortFailedException(D);
    [PostgresFact] public void Throwing_adapter_raises_PortFailedException_with_a_redacted_failure() => PortPipelineScenarios.Throwing_adapter_raises_PortFailedException_with_a_redacted_failure(D);
    [PostgresFact] public void Other_extension_failures_stay_ExtensionFailedException() => PortPipelineScenarios.Other_extension_failures_stay_ExtensionFailedException(D);
    [PostgresFact] public void A_command_and_its_subscriber_write_share_one_request_id() => PortPipelineScenarios.A_command_and_its_subscriber_write_share_one_request_id(D);
    [PostgresFact] public void Subscriber_runs_a_command_that_calls_a_port() => PortPipelineScenarios.Subscriber_runs_a_command_that_calls_a_port(D);
    [PostgresFact] public void Approval_completion_may_call_a_port_and_shares_the_request() => PortPipelineScenarios.Approval_completion_may_call_a_port_and_shares_the_request(D);
}

/// <summary>The adapter of Customers.TaxRegistry: records every call; valid unless the tax number is XX1.</summary>
[PortSetting("apiKey")]
public sealed class PortPipeRegistry : PortAdapter
{
    public enum Mode { Answer, Slow, Throw }

    public Mode Behaviour { get; set; }
    public List<(string RequestId, string IdempotencyKey, string? TaxNumber)> Calls { get; } = [];
    public const string Secret = "k-7f3c9a";

    public async Task<PortPipeVerifyOut> Verify(PortPipeVerifyIn input, PortCallContext context)
    {
        Calls.Add((context.RequestId, context.IdempotencyKey, input.TaxNumber));
        if (Behaviour == Mode.Slow) await Task.Delay(Timeout.Infinite, context.CancellationToken);
        if (Behaviour == Mode.Throw) throw new InvalidOperationException($"the key {Secret} was refused");
        return new PortPipeVerifyOut { Valid = input.TaxNumber != "XX1" };
    }
}

public sealed class PortPipeVerifyIn { public string? TaxNumber { get; set; } }

public sealed class PortPipeVerifyOut { public bool Valid { get; set; } }

/// <summary>Handlers, rule and subscribers of the port pipeline model, bound with <see cref="InProcessInvoker"/>.</summary>
internal static class PortImpls
{
    private static bool Verify(EntityRecord record, HandlerContext context) =>
        context.Port("TaxRegistry").Call("Verify", new Dictionary<string, object?> { ["taxNumber"] = record.Get<string>("taxNumber") }).Get<bool>("valid");

    public sealed class CheckTaxNumber : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) =>
            Verify(record, context)
                ? HandlerResult.Ok.Set("note", "verified")
                : HandlerResult.Fail("taxNumber", "The tax registry does not know this tax number.");
    }

    public sealed class VerifyThenBreak : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            Verify(record, context);
            return HandlerResult.Ok.Set("note", "banned");
        }
    }

    /// <summary>Accepts without changes and keeps the request id of its context.</summary>
    public sealed class RecordRequest : CommandHandler
    {
        public List<string?> RequestIds { get; } = [];

        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            RequestIds.Add(context.RequestId);
            return HandlerResult.Ok;
        }
    }

    public sealed class Boom : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) => throw new InvalidOperationException("boom");
    }

    /// <summary>Asks for a port the contract does not use: a usage error, not a port failure.</summary>
    public sealed class AsksForShipping : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context)
        {
            context.Port("Shipping");
            return HandlerResult.Ok;
        }
    }

    public sealed class NoteNotBanned : Rule
    {
        public override RuleResult Check(EntityRecord record) =>
            record.Get<string?>("note") == "banned" ? RuleResult.Fail("note", "The note is banned.") : RuleResult.Ok;
    }

    public sealed class RunsCommand(string command) : EventSubscriber
    {
        public override SubscriberResult Handle(EventRecord e) => SubscriberResult.Ok.Run(command, e.SourceId);
    }
}

/// <summary>The invoker of the tests: forwards to the real one and keeps the request id, invocation and subscriber of every
/// command handler call (the JSON of its HandlerInput).</summary>
internal sealed class PortPipeCapture(IExtensionInvoker inner) : IExtensionInvoker
{
    public List<(string Contract, string? RequestId, int? Invocation, string? Subscriber)> Handlers { get; } = [];

    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        if (input.TryGetProperty("requestId", out var id) || input.TryGetProperty("invocation", out _) || input.TryGetProperty("subscriber", out _))
            Handlers.Add((contract, input.TryGetProperty("requestId", out id) ? id.GetString() : null,
                input.TryGetProperty("invocation", out var n) ? n.GetInt32() : null,
                input.TryGetProperty("subscriber", out var s) ? s.GetString() : null));
        return inner.InvokeAsync(contract, input, ct);
    }
}

internal static class PortShop
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string name, bool required = false) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", "Customer", name), required: required);

    public static EntityDef Customer { get; } = new("customers", "Customer", [F("name", true), F("taxNumber", true), F("note")])
    {
        Rules = ["Customers.NoteNotBanned"],
    };

    private static CommandDef Custom(string name, string? handler, IReadOnlyList<string>? emits = null, IReadOnlyList<FieldDef>? input = null,
        IReadOnlyList<SetDef>? sets = null) =>
        new(name, "customers", "Customers.Customer", CommandKind.Custom, null, null, input ?? [], sets ?? [], [],
            handler: handler is null ? null : "Customers." + handler, emits: emits?.Select(e => "Customers." + e).ToList());

    private static readonly FieldDef NoteInput =
        new("note", FieldType.String, Naming.Column("note"), Label.ForField("customers", "Announce", "note"));

    public static readonly CommandDef VerifyTaxNumber = Custom("VerifyTaxNumber", "CheckTaxNumber");
    public static readonly CommandDef VerifyThenBreak = Custom("VerifyThenBreak", "VerifyThenBreak");
    public static readonly CommandDef RecordRequest = Custom("RecordRequest", "RecordRequest");
    public static readonly CommandDef Explode = Custom("Explode", "Boom");
    public static readonly CommandDef AskShipping = Custom("AskShipping", "AsksForShipping");
    /// <summary>No handler: writes the note, then Announced runs the subscriber that runs VerifyTaxNumber.</summary>
    public static readonly CommandDef Announce = Custom("Announce", null, ["Announced"], [NoteInput], [new SetDef("note", SetToken.Input("note"))]);
    /// <summary>A handler (invocation 1), then Noted runs the subscriber that runs RecordRequest (invocation 2).</summary>
    public static readonly CommandDef NoteIt = Custom("NoteIt", "RecordRequest", ["Noted"]);

    public static PortDef TaxRegistry { get; } = new("TaxRegistry", "customers",
        [new PortOperationDef("Verify", [new PortFieldDef("taxNumber", FieldType.String)], [new PortFieldDef("valid", FieldType.Bool)])]);

    public static PortDef Shipping { get; } = new("Shipping", "customers",
        [new PortOperationDef("Quote", [new PortFieldDef("taxNumber", FieldType.String)], [new PortFieldDef("price", FieldType.Decimal)])]);

    private static ContractDef Handler(string name, params string[] uses) =>
        new(name, "customers", MetaKind.CommandHandler, "Customers.Customer", null, [], uses: uses);

    private static ContractDef Subscriber(string name, string @event) =>
        new(name, "customers", MetaKind.EventHandler, "", null, [], @event);

    private static EventDef Event(string name) => new(name, "customers", [new EventFieldDef("name", FieldType.String)]);

    public static AppModel Model { get; } = new("shop", "Shop",
        [new FeatureDef("customers", "Customers", [Customer], [])
        {
            Commands = [VerifyTaxNumber, VerifyThenBreak, RecordRequest, Explode, AskShipping, Announce, NoteIt],
            Ports = [TaxRegistry, Shipping],
            Events = [Event("Announced"), Event("Noted")],
            Subscribers =
            [
                new SubscriberDef("Customers.Announced", "Customers.RunsVerify", "customers"),
                new SubscriberDef("Customers.Noted", "Customers.RunsRecord", "customers"),
            ],
            Contracts =
            [
                new ContractDef("NoteNotBanned", "customers", MetaKind.Rule, "Customers.Customer", null, []),
                Handler("CheckTaxNumber", "Customers.TaxRegistry"),
                Handler("VerifyThenBreak", "Customers.TaxRegistry"),
                Handler("RecordRequest"),
                Handler("Boom"),
                Handler("AsksForShipping", "Customers.TaxRegistry"),
                Subscriber("RunsVerify", "Customers.Announced"),
                Subscriber("RunsRecord", "Customers.Noted"),
            ],
        }],
        [new DataSourceDef("default", "sqlite", null)]);

    internal sealed record Rig(PortPipeCapture Invoker, PortGateway Gateway, PortPipeRegistry Adapter, PortImpls.RecordRequest Recorder,
        AppModel Model) : IDisposable
    {
        public void Dispose() => Gateway.Dispose();
    }

    /// <summary>The real invoker and gateway over one recording adapter (timeout <paramref name="timeout"/>, the secret redacted).</summary>
    public static Rig Build(PortPipeRegistry.Mode mode = PortPipeRegistry.Mode.Answer, TimeSpan? timeout = null)
    {
        var adapter = new PortPipeRegistry { Behaviour = mode };
        var bound = new BoundAdapter(TaxRegistry.QualifiedName, adapter, ["apiKey"],
            new Dictionary<string, AdapterOperation>
            {
                ["Verify"] = new(typeof(PortPipeRegistry).GetMethod(nameof(PortPipeRegistry.Verify))!, typeof(PortPipeVerifyIn), typeof(PortPipeVerifyOut)),
            });
        var gateway = PortGateway.ForAdapter(TaxRegistry, bound, new PortSettings(new Dictionary<string, string> { ["apiKey"] = PortPipeRegistry.Secret }),
            timeout ?? TimeSpan.FromSeconds(5), redact: text => text.Replace(PortPipeRegistry.Secret, "***"));
        var recorder = new PortImpls.RecordRequest();
        var implementations = new Dictionary<string, object>
        {
            ["Customers.NoteNotBanned"] = new PortImpls.NoteNotBanned(),
            ["Customers.CheckTaxNumber"] = new PortImpls.CheckTaxNumber(),
            ["Customers.VerifyThenBreak"] = new PortImpls.VerifyThenBreak(),
            ["Customers.RecordRequest"] = recorder,
            ["Customers.Boom"] = new PortImpls.Boom(),
            ["Customers.AsksForShipping"] = new PortImpls.AsksForShipping(),
            ["Customers.RunsVerify"] = new PortImpls.RunsCommand("Customers.VerifyTaxNumber"),
            ["Customers.RunsRecord"] = new PortImpls.RunsCommand("Customers.RecordRequest"),
        };
        var invoker = new PortPipeCapture(new InProcessInvoker(
            Model.Contracts.Select(c => new BoundContract(SchemaMap.Contract(c, Model), implementations[c.QualifiedName])), gateway));
        return new Rig(invoker, gateway, adapter, recorder, Model);
    }

    public static CommandResult Run(Db db, Rig rig, CommandDef command, long id, string input = "{}") =>
        new CommandService(db.Provider, rig.Model, null, rig.Invoker).Run(command, id, Json(input), Caller.Unrestricted);

    public static void CreateTables(IDialectProvider provider, Func<DbConnection> open)
    {
        using var c = open();
        TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(Customer).Select(provider.Ddl.Render)));
    }

    public static long Insert(Db db, string name, string taxNumber)
    {
        var stored = new Dictionary<string, object?>
        {
            ["name"] = db.Provider.Values.ToDb(Customer.Field("name")!, name),
            ["taxNumber"] = db.Provider.Values.ToDb(Customer.Field("taxNumber")!, taxNumber),
        };
        var insert = db.Provider.Writes.Insert(Customer, stored);
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(insert.Sql, new DynamicParameters(insert.Parameters)), CultureInfo.InvariantCulture);
    }

    public static string? Note(Db db, long id)
    {
        using var c = db.Open();
        var raw = c.ExecuteScalar($"SELECT \"note\" FROM \"{Customer.Table}\" WHERE \"id\" = {id}");
        return raw is DBNull or null ? null : (string)raw;
    }

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}

internal static class PortPipelineScenarios
{
    private static bool IsRequestId(string? id) => id is { Length: 32 } && id.All(Uri.IsHexDigit);

    /// <summary>connector-ports "Two requests": the same command twice gives the adapter two different request ids.</summary>
    public static void Two_requests_have_different_ids(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "DE123");
        using var rig = PortShop.Build();

        Assert.Equal(CommandStatus.Ok, PortShop.Run(db, rig, PortShop.VerifyTaxNumber, id).Status);
        Assert.Equal(CommandStatus.Ok, PortShop.Run(db, rig, PortShop.VerifyTaxNumber, id).Status);

        var calls = rig.Adapter.Calls;
        Assert.Equal(2, calls.Count);
        Assert.NotEqual(calls[0].RequestId, calls[1].RequestId);
        Assert.All(calls, c => Assert.True(IsRequestId(c.RequestId), c.RequestId));
        // Each root write counts its handler runs from 1; the adapter's key is <request>-<invocation>-<call>.
        Assert.Equal([$"{calls[0].RequestId}-1-1", $"{calls[1].RequestId}-1-1"], calls.Select(c => c.IdempotencyKey));
        Assert.Equal([(calls[0].RequestId, 1, (string?)null), (calls[1].RequestId, 1, null)],
            rig.Invoker.Handlers.Select(h => (h.RequestId, h.Invocation, h.Subscriber)));
        Assert.Equal("verified", PortShop.Note(db, id));
    }

    /// <summary>connector-ports "Rule fails after the port call": 422 with the rule error, nothing written, the call recorded.</summary>
    public static void Rule_fails_after_the_port_call(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "DE123");
        using var rig = PortShop.Build();

        var r = PortShop.Run(db, rig, PortShop.VerifyThenBreak, id);

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal([new FieldError("note", "rule", "The note is banned.")], r.Errors);
        Assert.Equal("DE123", Assert.Single(rig.Adapter.Calls).TaxNumber);
        Assert.Null(PortShop.Note(db, id));
    }

    /// <summary>connector-ports "Handler refuses after the port answered".</summary>
    public static void Handler_refuses_after_the_port_answered(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "XX1");
        using var rig = PortShop.Build();

        var r = PortShop.Run(db, rig, PortShop.VerifyTaxNumber, id);

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal([new FieldError("taxNumber", "handler", "The tax registry does not know this tax number.")], r.Errors);
        Assert.Equal("XX1", Assert.Single(rig.Adapter.Calls).TaxNumber);
        Assert.Null(PortShop.Note(db, id));
    }

    /// <summary>connector-ports "Slow adapter" and "Rollback on PostgreSQL": a timeout raises PortFailedException with the port,
    /// the request id the adapter saw and the public message; the record is unchanged.</summary>
    public static void Timeout_rolls_back_and_raises_PortFailedException(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "DE123");
        using var rig = PortShop.Build(PortPipeRegistry.Mode.Slow, TimeSpan.FromMilliseconds(300));

        var e = Assert.Throws<PortFailedException>(() => PortShop.Run(db, rig, PortShop.VerifyTaxNumber, id));

        Assert.Equal("Customers.TaxRegistry", e.Port);
        Assert.Equal("Customers.CheckTaxNumber", e.Contract);
        Assert.Equal("The outside service Customers.TaxRegistry failed; nothing was saved.", e.PublicMessage);
        Assert.Equal(Assert.Single(rig.Adapter.Calls).RequestId, e.RequestId);
        Assert.True(IsRequestId(e.RequestId));
        Assert.StartsWith("Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify timed out after", e.Failure);
        Assert.Null(PortShop.Note(db, id));
    }

    /// <summary>A throwing adapter: the failure holds the gateway's redacted text (never the secret), the public message
    /// names only the port, nothing is written.</summary>
    public static void Throwing_adapter_raises_PortFailedException_with_a_redacted_failure(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "DE123");
        using var rig = PortShop.Build(PortPipeRegistry.Mode.Throw);

        var e = Assert.Throws<PortFailedException>(() => PortShop.Run(db, rig, PortShop.VerifyTaxNumber, id));

        Assert.Equal("Customers.TaxRegistry", e.Port);
        Assert.Equal(Assert.Single(rig.Adapter.Calls).RequestId, e.RequestId);
        Assert.Equal("Contract 'Customers.CheckTaxNumber' failed: Customers.TaxRegistry.Verify failed. InvalidOperationException: the key *** was refused", e.Failure);
        Assert.DoesNotContain(PortPipeRegistry.Secret, e.Failure);
        Assert.Equal("The outside service Customers.TaxRegistry failed; nothing was saved.", e.PublicMessage);
        Assert.DoesNotContain("refused", e.PublicMessage);
        Assert.Null(PortShop.Note(db, id));
    }

    /// <summary>A handler that throws, and a port call outside its uses, stay ExtensionFailedException (500), not port failures.</summary>
    public static void Other_extension_failures_stay_ExtensionFailedException(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "DE123");
        using var rig = PortShop.Build();

        var boom = Assert.Throws<ExtensionFailedException>(() => PortShop.Run(db, rig, PortShop.Explode, id));
        Assert.Equal("Customers.Boom", boom.Contract);
        Assert.Equal("Customers.Boom failed.", boom.PublicMessage);

        var usage = Assert.Throws<ExtensionFailedException>(() => PortShop.Run(db, rig, PortShop.AskShipping, id));
        Assert.Equal("Customers.AsksForShipping", usage.Contract);
        Assert.Contains("Port 'Shipping' is not in the uses of Customers.AsksForShipping.", usage.Failure);
        Assert.Empty(rig.Adapter.Calls);
    }

    /// <summary>One id for a command and the write its subscriber returned; invocation numbers count the handler runs of the
    /// root write (1 for the command, 2 for the subscriber's command), the subscriber is named on the second; a second request
    /// has a new id and counts from 1 again.</summary>
    public static void A_command_and_its_subscriber_write_share_one_request_id(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "DE123");
        using var rig = PortShop.Build();

        Assert.Equal(CommandStatus.Ok, PortShop.Run(db, rig, PortShop.NoteIt, id).Status);
        Assert.Equal(CommandStatus.Ok, PortShop.Run(db, rig, PortShop.NoteIt, id).Status);

        var h = rig.Invoker.Handlers;
        Assert.Equal(4, h.Count);
        Assert.All(h, x => Assert.Equal("Customers.RecordRequest", x.Contract));
        Assert.True(IsRequestId(h[0].RequestId));
        Assert.Equal(h[0].RequestId, h[1].RequestId);
        Assert.Equal(h[2].RequestId, h[3].RequestId);
        Assert.NotEqual(h[0].RequestId, h[2].RequestId);
        Assert.Equal([(1, (string?)null), (2, "Customers.RunsRecord"), (1, null), (2, "Customers.RunsRecord")],
            h.Select(x => (x.Invocation!.Value, x.Subscriber)));
        // The handlers' own context carries the same ids.
        Assert.Equal(h.Select(x => x.RequestId), rig.Recorder.RequestIds);
    }

    /// <summary>connector-ports "Subscriber runs a command that calls a port": an extension failure naming the subscriber and
    /// ADR-0028, the adapter is not called, the emitting command is rolled back.</summary>
    public static void Subscriber_runs_a_command_that_calls_a_port(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "DE123");
        using var rig = PortShop.Build();

        var e = Assert.Throws<ExtensionFailedException>(() => PortShop.Run(db, rig, PortShop.Announce, id, """{"note":"announced"}"""));

        Assert.Equal("Customers.CheckTaxNumber", e.Contract);
        Assert.Contains("Port calls are not allowed in a write made by event subscriber Customers.RunsVerify (ADR-0028).", e.Failure);
        Assert.Empty(rig.Adapter.Calls);
        Assert.Null(PortShop.Note(db, id));
    }

    /// <summary>An approval completion (a trusted-platform scope without subscriber) runs a command whose handler calls a port:
    /// it succeeds, shares the root write's request id, and counts as the next invocation. Built the way
    /// ApprovalEngine does: <c>scope.AsTrustedPlatform(request)</c> on the root scope, committed by the owner.</summary>
    public static void Approval_completion_may_call_a_port_and_shares_the_request(PortShop.Db db)
    {
        var id = PortShop.Insert(db, "Acme", "DE123");
        using var rig = PortShop.Build();
        var pipeline = new SavePipeline(db.Provider, rig.Model, rig.Invoker);

        using (var connection = db.Open())
        using (var tx = connection.BeginTransaction())
        {
            var root = new SaveScope(connection, tx, Caller.Unrestricted, pipeline);
            var completion = root.AsTrustedPlatform(7);
            Assert.Same(root.Request, completion.Request);
            Assert.Same(root.Request, root.Nested("Customers.Announced", "Customers.RunsVerify").Request);
            Assert.NotNull(completion.PlatformOrigin);
            Assert.Null(completion.Subscriber);

            Assert.Equal(WriteStatus.Ok, pipeline.Run(root, PortShop.RecordRequest, id, PortShop.Json("{}")).Status);
            var result = pipeline.Run(completion, PortShop.VerifyTaxNumber, id, PortShop.Json("{}"));
            Assert.Equal(WriteStatus.Ok, result.Status);
            tx.Commit();
        }

        var call = Assert.Single(rig.Adapter.Calls);
        Assert.Equal(root(rig), call.RequestId);
        Assert.Equal($"{call.RequestId}-2-1", call.IdempotencyKey);
        Assert.Equal([1, 2], rig.Invoker.Handlers.Select(h => h.Invocation!.Value));
        Assert.All(rig.Invoker.Handlers, h => Assert.Equal(call.RequestId, h.RequestId));
        Assert.Equal("verified", PortShop.Note(db, id));
    }

    private static string? root(PortShop.Rig rig) => rig.Invoker.Handlers[0].RequestId;
}
