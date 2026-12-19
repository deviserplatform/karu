using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Jobs;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Tests;

/// <summary>
/// add-record-keys 13.1: commands, record actions, events and jobs on string-, uuid- and integer-keyed entities, on one provider.
/// One copy, linked into the SQLite and PostgreSQL test projects; both assert the same literal results. The model is built in code
/// (tables from the DDL): <c>Parcel</c> (assigned string key, max 40), <c>Shipment</c> (generated uuid key), <c>Dock</c> (the
/// surrogate integer key) and <c>Receipt</c> (generated uuid key, written by a subscriber). Each of the first three has the
/// commands <c>Dispatch*</c> (emits <c>Dispatched</c>, unavailable while the label is <c>Held</c>), <c>Stamp*</c> (run back on the
/// source by the subscriber) and the System-only <c>Touch*</c> (run by the job); <c>Parcel</c> also has a standard delete command
/// that emits <c>Removed</c>.
/// </summary>
internal sealed class RecordKeyCommandScenarios
{
    /// <param name="Provider">The provider the tables are created on.</param>
    /// <param name="Open">Opens a connection to the database that holds them.</param>
    /// <param name="Postgres">True for PostgreSQL. The column types come from <c>Dialect.MappedTypes</c>; the flag is not read.</param>
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open, bool Postgres);

    const string UuidLike = "5d2c9a7e-3b41-4f08-8a6d-1c9e7b0a2f34";
    static readonly Regex UuidText = new("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Caller Alice = new("Alice", new HashSet<string>()) { Subject = "dev:Alice" };

    // ---- model ---------------------------------------------------------------------------------------------------

    static FieldDef F(string entity, string name, FieldType type, bool required = false, decimal? max = null) =>
        new(name, type, Naming.Column(name), Label.ForField("ops", entity, name), required: required, max: max);

    static IReadOnlyList<FieldDef> Fields(string entity) =>
    [
        F(entity, "label", FieldType.String, true, 50),
        F(entity, "stamp", FieldType.String, max: 50) with { ReadonlyWhen = new CondCompare("label", CondOp.Eq, "Locked") },
        F(entity, "touchedAt", FieldType.DateTime),
    ];

    static readonly FieldDef ParcelId = FieldDef.ForDeclaredId(KeyType.String, true, 40);
    static readonly EntityDef Parcel = new("ops", "Parcel", Fields("Parcel"), key: new([ParcelId], KeySource.Declared, KeyType.String, true, KeyGeneration.None, 40));

    static readonly FieldDef ShipmentId = FieldDef.ForDeclaredId(KeyType.Uuid, false, null);
    static readonly EntityDef Shipment = new("ops", "Shipment", Fields("Shipment"), key: new([ShipmentId], KeySource.Declared, KeyType.Uuid, false, KeyGeneration.Default, null));

    static readonly EntityDef Dock = new("ops", "Dock", Fields("Dock"));

    static readonly FieldDef ReceiptId = FieldDef.ForDeclaredId(KeyType.Uuid, false, null);
    static readonly EntityDef Receipt = new("ops", "Receipt",
        [F("Receipt", "note", FieldType.String, true, 100), F("Receipt", "source", FieldType.String, true, 50),
         new("parcel", FieldType.Ref, Naming.ReferenceColumn("parcel"), Label.ForField("ops", "Receipt", "parcel"),
             target: new ReferenceTarget("Ops.Parcel", Naming.Table("ops", "Parcel"), KeyType: KeyType.String, KeyMaxLength: 40))],
        key: new([ReceiptId], KeySource.Declared, KeyType.Uuid, false, KeyGeneration.Default, null));

    static readonly EntityDef[] Entities = [Parcel, Shipment, Dock, Receipt];

    static CommandDef Dispatch(EntityDef entity) =>
        new("Dispatch" + entity.Name, "ops", entity.QualifiedName, CommandKind.Custom, null, new CondCompare("label", CondOp.Ne, "Held"), [],
            [new SetDef("stamp", SetToken.User)], [], emits: ["Ops.Dispatched"]);

    static CommandDef Stamp(EntityDef entity) =>
        new("Stamp" + entity.Name, "ops", entity.QualifiedName, CommandKind.Custom, null, null, [], [new SetDef("touchedAt", SetToken.Now)], []);

    static CommandDef Touch(EntityDef entity) =>
        new("Touch" + entity.Name, "ops", entity.QualifiedName, CommandKind.Custom, null, null, [], [new SetDef("touchedAt", SetToken.Now)], [])
        { SystemOnly = true };

    static readonly CommandDef RemoveParcel = new("RemoveParcel", "ops", "Ops.Parcel", CommandKind.Delete, null, null, [], [], [], emits: ["Ops.Removed"]);

    static readonly ContractDef OnDispatched = new("OnDispatched", "ops", MetaKind.EventHandler, "", null, [], "Ops.Dispatched");
    static readonly ContractDef OnRemoved = new("OnRemoved", "ops", MetaKind.EventHandler, "", null, [], "Ops.Removed");

    static EventDef Event(string name) => new(name, "ops", [new EventFieldDef("label", FieldType.String)]);

    static readonly AppModel Model = new("ops", "Ops",
        [new FeatureDef("ops", "Ops", Entities,
            [new QueryDef("Parcels", "ops", "Ops.Parcel", ["id", "label"], null, []), new QueryDef("Shipments", "ops", "Ops.Shipment", ["id", "label"], null, []),
             new QueryDef("Docks", "ops", "Ops.Dock", ["id", "label"], null, [])])
        {
            Commands = [Dispatch(Parcel), Dispatch(Shipment), Dispatch(Dock), Stamp(Parcel), Stamp(Shipment), Stamp(Dock),
                Touch(Parcel), Touch(Shipment), Touch(Dock), RemoveParcel],
            Contracts = [OnDispatched, OnRemoved],
            Events = [Event("Dispatched"), Event("Removed")],
            Subscribers = [new SubscriberDef("Ops.Dispatched", "Ops.OnDispatched", "ops"), new SubscriberDef("Ops.Removed", "Ops.OnRemoved", "ops")],
        }],
        new DataSourceDef("default", "sqlite", null));

    static readonly JobDef Sweep = new("Sweep", "0 0 2 * * ?", "SweepAll");
    static readonly JobContractDef SweepContract = new("SweepAll", ["Ops.Parcels", "Ops.Shipments", "Ops.Docks"],
        ["Ops.TouchParcel", "Ops.TouchShipment", "Ops.TouchDock"]);

    // ---- subscribers -----------------------------------------------------------------------------------------------

    /// <summary>Remembers every event it gets; writes a receipt (a uuid-keyed entity) and runs <c>Stamp*</c> on the source key.</summary>
    sealed class DispatchedSubscriber : EventSubscriber
    {
        public List<EventRecord> Seen { get; } = [];

        public override SubscriberResult Handle(EventRecord e)
        {
            Seen.Add(e);
            var values = new Dictionary<string, object?> { ["note"] = "dispatched " + e.SourceKey.Text, ["source"] = e.SourceEntity };
            // A reference to the string-keyed Parcel, written by the subscriber (the effect reads it with the target's key type).
            if (e.SourceEntity == "Ops.Parcel") values["parcel"] = RecordKey.Of(e.SourceKey.Text);
            return SubscriberResult.Ok.Create("Ops.Receipt", values).Run("Ops.Stamp" + e.SourceEntity["Ops.".Length..], e.SourceKey);
        }
    }

    sealed class RemovedSubscriber : EventSubscriber
    {
        public List<EventRecord> Seen { get; } = [];

        public override SubscriberResult Handle(EventRecord e)
        {
            Seen.Add(e);
            return SubscriberResult.Ok;
        }
    }

    // ---- fixture ---------------------------------------------------------------------------------------------------

    readonly Db db;
    readonly DispatchedSubscriber dispatched = new();
    readonly RemovedSubscriber removed = new();
    readonly RecordService records;
    readonly CommandService commands;
    readonly RecordActions actions;

    public RecordKeyCommandScenarios(Db db)
    {
        this.db = db;
        var invoker = new InProcessInvoker([new BoundContract(SchemaMap.Contract(OnDispatched, Model), dispatched),
            new BoundContract(SchemaMap.Contract(OnRemoved, Model), removed)]);
        records = new RecordService(db.Provider, Model, invoker);
        commands = new CommandService(db.Provider, Model, extensions: invoker);
        actions = new RecordActions(db.Provider, Model);
        foreach (var entity in Entities)
        {
            using var c = db.Open();
            c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(entity).Select(db.Provider.Ddl.Render)));
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    static readonly JsonElement NoInput = JsonSerializer.SerializeToElement(new { });

    static JsonElement Body(params (string Name, object? Value)[] properties) =>
        JsonSerializer.SerializeToElement(properties.ToDictionary(p => p.Name, p => p.Value));

    static string Errs(IReadOnlyList<FieldError> errors) => string.Join(" | ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    /// <summary>Creates a record of <paramref name="entity"/> and returns its key (a given key for Parcel, else generated).</summary>
    RecordKey Created(EntityDef entity, string label, string? id = null)
    {
        var created = records.Create(entity, id is null ? Body(("label", label)) : Body(("id", id), ("label", label)));
        Assert.True(created.IsValid, Errs(created.Errors));
        return KeyValues.KeyOf(entity.Key, created.Record!["id"]!);
    }

    static CommandDef Command(string name) => Model.Commands.Single(c => c.Name == name);

    object? Column(EntityDef entity, RecordKey key, string field)
    {
        var f = entity.Field(field)!;
        using var c = db.Open();
        var stored = db.Provider.Values.ToDb(entity.Id, KeyValues.Raw(entity.Key, key));
        var parameters = new DynamicParameters();
        parameters.Add("id", stored);
        var raw = c.ExecuteScalar($"SELECT \"{f.Column}\" FROM \"{entity.Table}\" WHERE \"{entity.Id.Column}\" = @id", parameters);
        return db.Provider.Values.FromDb(f, raw is DBNull ? null : raw);
    }

    List<string> Notes()
    {
        using var c = db.Open();
        return c.Query<string>($"SELECT \"note\" FROM \"{Receipt.Table}\" ORDER BY 1").ToList();
    }

    /// <summary>The parcel keys the receipts reference, as text (receipts without one left out).</summary>
    List<string> ReceiptParcels()
    {
        var f = Receipt.Field("parcel")!;
        using var c = db.Open();
        return c.Query<string>($"SELECT \"{f.Column}\" FROM \"{Receipt.Table}\" WHERE \"{f.Column}\" IS NOT NULL").ToList();
    }

    // ---- 13.1 commands ---------------------------------------------------------------------------------------------

    /// <summary>A custom command runs on a record by its string, uuid or integer key: it sets <c>stamp</c> from the caller and reads
    /// the record back; the long and int overloads still serve integer keys.</summary>
    public void A_custom_command_runs_on_string_uuid_and_integer_keys()
    {
        var parcel = Created(Parcel, "Crate", "PKG/1");
        var shipment = Created(Shipment, "Pallet");
        var dock = Created(Dock, "North");
        Assert.Matches(UuidText, shipment.Text);

        foreach (var (entity, key) in new[] { (Parcel, parcel), (Shipment, shipment), (Dock, dock) })
        {
            var result = commands.Run(Command("Dispatch" + entity.Name), key, NoInput, Alice);
            Assert.True(result.IsOk, Errs(result.Errors));
            Assert.Equal(key, KeyValues.KeyOf(entity.Key, result.Record!["id"]!));
            Assert.Equal("Alice", result.Record["stamp"]);
        }

        // The integer overloads: a long and an int literal still bind, and so does a RecordKey.
        var second = Created(Dock, "South");
        var third = Created(Dock, "East");
        Assert.True(commands.Run(Command("DispatchDock"), second.AsInt64(), NoInput, Alice).IsOk);
        Assert.True(commands.Run(Command("DispatchDock"), 3, NoInput, Alice).IsOk);
        Assert.Equal(RecordKey.Of(3), third);
        Assert.Equal("Alice", Column(Dock, third, "stamp"));

        // The record's own key text is a string key whatever it looks like: a uuid-like key arrives typed as a uuid.
        Created(Parcel, "Odd", UuidLike);
        var odd = commands.Run(Command("DispatchParcel"), RecordKey.Of(Guid.Parse(UuidLike)), NoInput, Alice);
        Assert.True(odd.IsOk, Errs(odd.Errors));
        Assert.Equal(RecordKey.Of(UuidLike), KeyValues.KeyOf(Parcel.Key, odd.Record!["id"]!));
        Assert.Equal("Alice", Column(Parcel, RecordKey.Of(UuidLike), "stamp"));
    }

    /// <summary>A key that names no record, or is not a key of the entity's type, is <c>notFound</c> with nothing written; an
    /// unavailable command is <c>notAvailable</c>.</summary>
    public void Unknown_and_foreign_keys_are_not_found_and_availability_is_checked()
    {
        var parcel = Created(Parcel, "Held", "PKG/2");
        Created(Shipment, "Pallet");
        Created(Dock, "North");

        var missing = commands.Run(Command("DispatchParcel"), RecordKey.Of("NOPE"), NoInput, Alice);
        Assert.Equal(CommandStatus.NotFound, missing.Status);
        Assert.Equal(":notFound:Parcel NOPE was not found.", Errs(missing.Errors));

        var wrongForUuid = commands.Run(Command("DispatchShipment"), RecordKey.Of(5), NoInput, Alice);
        Assert.Equal(CommandStatus.NotFound, wrongForUuid.Status);
        Assert.Equal(":notFound:Shipment 5 was not found.", Errs(wrongForUuid.Errors));
        Assert.Equal(CommandStatus.NotFound, commands.Run(Command("DispatchShipment"), RecordKey.Of(Guid.NewGuid()), NoInput, Alice).Status);

        Assert.Equal(CommandStatus.NotFound, commands.Run(Command("DispatchDock"), RecordKey.Of(Guid.NewGuid()), NoInput, Alice).Status);
        Assert.Equal(CommandStatus.NotFound, commands.Run(Command("DispatchDock"), RecordKey.Of("one"), NoInput, Alice).Status);
        Assert.Equal(CommandStatus.NotFound, commands.Run(Command("DispatchDock"), 0L, NoInput, Alice).Status);
        Assert.Equal(CommandStatus.NotFound, commands.Run(Command("DispatchDock"), 99L, NoInput, Alice).Status);

        Assert.Equal(CommandStatus.NotAvailable, commands.Run(Command("DispatchParcel"), parcel, NoInput, Alice).Status);
        Assert.Null(Column(Parcel, parcel, "stamp"));
        Assert.Empty(dispatched.Seen);
        Assert.Empty(Notes());
    }

    // ---- 13.1 record actions ---------------------------------------------------------------------------------------

    /// <summary>The per-record actions are listed per key of any type (and per long for integer keys); a condition is evaluated on the
    /// key; <c>_readOnly</c> names are read per key.</summary>
    public void Record_actions_are_listed_per_key()
    {
        var open = Created(Parcel, "Crate", "PKG/1");
        var held = Created(Parcel, "Held", "PKG/2");
        var locked = Created(Parcel, "Locked", "PKG/3");
        var parcels = actions.ForKeys(Parcel, [open, held, locked], Alice);
        Assert.Equal(["update", "delete", "DispatchParcel", "StampParcel"], parcels[open]);
        Assert.Equal(["update", "delete", "StampParcel"], parcels[held]);
        Assert.Equal(["update", "delete", "DispatchParcel", "StampParcel"], parcels[locked]);
        Assert.Equal(["stamp"], actions.ReadOnlyNames(Parcel, locked));
        Assert.Empty(actions.ReadOnlyNames(Parcel, open));

        var pallet = Created(Shipment, "Pallet");
        var heldPallet = Created(Shipment, "Held");
        var shipments = actions.ForKeys(Shipment, [pallet, heldPallet], Alice);
        Assert.Equal(["update", "delete", "DispatchShipment", "StampShipment"], shipments[pallet]);
        Assert.Equal(["update", "delete", "StampShipment"], shipments[heldPallet]);
        Assert.Equal(2, shipments.Count);

        var north = Created(Dock, "North");
        var southLocked = Created(Dock, "Locked");
        var byLong = actions.For(Dock, [north.AsInt64(), southLocked.AsInt64()], Alice);
        Assert.Equal(["update", "delete", "DispatchDock", "StampDock"], byLong[1L]);
        Assert.Equal(["update", "delete", "DispatchDock", "StampDock"], byLong[2L]);
        Assert.Equal(["update", "delete", "DispatchDock", "StampDock"], actions.ForKeys(Dock, [north], Alice)[north]);
        Assert.Equal(["stamp"], actions.ReadOnlyNames(Dock, 2L));
        Assert.Equal(["stamp"], actions.ReadOnlyNames(Dock, southLocked));
        Assert.Empty(actions.ForKeys(Dock, [], Alice));
    }

    // ---- 13.1 events -----------------------------------------------------------------------------------------------

    /// <summary>An event from a command reaches its subscriber with <c>SourceKey</c> of the source's key type, and the subscriber
    /// writes to a uuid-keyed entity and runs a command back on the source key.</summary>
    public void An_event_reaches_a_subscriber_with_the_source_key()
    {
        var parcel = Created(Parcel, "Crate", "PKG/1");
        var odd = Created(Parcel, "Odd", UuidLike);
        var shipment = Created(Shipment, "Pallet");
        var dock = Created(Dock, "North");

        foreach (var (entity, key) in new[] { (Parcel, parcel), (Parcel, odd), (Shipment, shipment), (Dock, dock) })
        {
            var result = commands.Run(Command("Dispatch" + entity.Name), key, NoInput, Alice);
            Assert.True(result.IsOk, Errs(result.Errors));
        }

        Assert.Equal(["Ops.Parcel:PKG/1", "Ops.Parcel:" + UuidLike, "Ops.Shipment:" + shipment.Text, "Ops.Dock:1"],
            dispatched.Seen.Select(e => $"{e.SourceEntity}:{e.SourceKey.Text}"));
        Assert.Equal([RecordKeyPartType.String, RecordKeyPartType.Uuid, RecordKeyPartType.Uuid, RecordKeyPartType.Integer],
            dispatched.Seen.Select(e => e.SourceKey.Types[0])); // a uuid-like string key is typed as the wire guesses it
        Assert.Equal(1L, dispatched.Seen[3].SourceId);
        Assert.Throws<InvalidOperationException>(() => dispatched.Seen[0].SourceId);
        Assert.Equal(["Crate", "Odd", "Pallet", "North"], dispatched.Seen.Select(e => e.Get<string>("label")));

        // The subscriber wrote one receipt per event (a uuid-keyed entity) and ran Stamp* on the source key, whatever its guessed type.
        Assert.Equal(new[] { "dispatched 1", "dispatched " + shipment.Text, "dispatched " + UuidLike, "dispatched PKG/1" }.Order(StringComparer.Ordinal),
            Notes().Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "PKG/1", UuidLike }.Order(StringComparer.Ordinal), ReceiptParcels().Order(StringComparer.Ordinal));
        Assert.All(new[] { (Parcel, parcel), (Parcel, RecordKey.Of(UuidLike)), (Shipment, shipment), (Dock, dock) },
            t => Assert.NotNull(Column(t.Item1, t.Item2, "touchedAt")));
    }

    /// <summary>A standard delete command of a string-keyed entity emits its event with the source key, and the record is gone.</summary>
    public void A_standard_delete_emits_with_the_string_key()
    {
        var parcel = Created(Parcel, "Crate", "PKG/9");
        var updated = records.Update(Parcel, parcel, Body(("label", "Crate 2")), Alice);
        Assert.True(updated.IsValid, Errs(updated.Errors));

        var deleted = records.Delete(Parcel, parcel, Alice);
        Assert.True(deleted.IsDeleted, Errs(deleted.Errors));
        var seen = Assert.Single(removed.Seen);
        Assert.Equal("Ops.Parcel", seen.SourceEntity);
        Assert.Equal(RecordKey.Of("PKG/9"), seen.SourceKey);
        Assert.Equal("Crate 2", seen.Get<string>("label")); // the record as it was before the delete
        Assert.Null(records.Get(Parcel, parcel));
        Assert.Equal(CommandStatus.NotFound, commands.Run(Command("DispatchParcel"), parcel, NoInput, Alice).Status);
    }

    // ---- 13.1 jobs -------------------------------------------------------------------------------------------------

    PlatformJobContext JobContext() => new(Sweep, SweepContract, Model, records, commands, 1);

    /// <summary>A job queries uuid rows and runs a command per <c>JobRow.Key</c>; the same for string and integer keys, for a key
    /// typed as the wire guesses it, and for an unknown or foreign key.</summary>
    public void A_job_queries_rows_and_runs_a_command_per_key()
    {
        var shipments = new[] { Created(Shipment, "One"), Created(Shipment, "Two") };
        Created(Parcel, "Crate", "PKG/1");
        Created(Parcel, "Odd", UuidLike);
        Created(Dock, "North");
        var context = JobContext();

        var rows = context.Query("Ops.Shipments").Rows.OrderBy(r => r.Key.Text, StringComparer.Ordinal).ToList();
        Assert.Equal(shipments.Select(s => s.Text).Order(StringComparer.Ordinal), rows.Select(r => r.Key.Text));
        Assert.All(rows, r => Assert.Equal(RecordKeyPartType.Uuid, r.Key.Types[0]));
        Assert.Throws<InvalidOperationException>(() => rows[0].Id);
        foreach (var row in rows)
        {
            var ran = context.Run("Ops.TouchShipment", row.Key);
            Assert.Equal(JobCommandStatus.Ok, ran.Status);
        }
        Assert.All(shipments, s => Assert.NotNull(Column(Shipment, s, "touchedAt")));

        var parcels = context.Query("Ops.Parcels").Rows;
        Assert.Equal(new[] { "PKG/1", UuidLike }.Order(StringComparer.Ordinal), parcels.Select(r => r.Key.Text).Order(StringComparer.Ordinal));
        Assert.All(parcels, r => Assert.Equal(RecordKeyPartType.String, r.Key.Types[0]));
        foreach (var row in parcels) Assert.Equal(JobCommandStatus.Ok, context.Run("Ops.TouchParcel", row.Key).Status);
        Assert.NotNull(Column(Parcel, RecordKey.Of("PKG/1"), "touchedAt"));
        Assert.NotNull(Column(Parcel, RecordKey.Of(UuidLike), "touchedAt"));

        var odd = Created(Parcel, "Odd 2", "5d2c9a7e-3b41-4f08-8a6d-1c9e7b0a2f35");
        Assert.Equal(JobCommandStatus.Ok, context.Run("Ops.TouchParcel", RecordKey.Of(Guid.Parse(odd.Text))).Status); // typed as a uuid
        Assert.NotNull(Column(Parcel, odd, "touchedAt"));

        var dock = Assert.Single(context.Query("Ops.Docks").Rows);
        Assert.Equal(1L, dock.Id);
        Assert.Equal(JobCommandStatus.Ok, context.Run("Ops.TouchDock", dock.Key).Status);
        Assert.Equal(JobCommandStatus.Ok, context.Run("Ops.TouchDock", 1L).Status);
        Assert.Equal(JobCommandStatus.Ok, context.Run("Ops.TouchDock", 1).Status);
        Assert.NotNull(Column(Dock, dock.Key, "touchedAt"));

        Assert.Equal(JobCommandStatus.NotFound, context.Run("Ops.TouchShipment", RecordKey.Of(Guid.NewGuid())).Status);
        Assert.Equal(JobCommandStatus.NotFound, context.Run("Ops.TouchShipment", RecordKey.Of(5)).Status);
        Assert.Equal(JobCommandStatus.NotFound, context.Run("Ops.TouchDock", RecordKey.Of(Guid.NewGuid())).Status);
        Assert.Equal(JobCommandStatus.NotFound, context.Run("Ops.TouchDock", 0L).Status);
        Assert.Equal(JobCommandStatus.NotFound, context.Run("Ops.TouchParcel", RecordKey.Of("missing")).Status);
        Assert.Throws<JobUsageException>(() => context.Run("Ops.DispatchShipment", shipments[0]));
    }
}
