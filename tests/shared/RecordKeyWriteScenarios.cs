using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;
using Record = Karu.Data.Records.Record;

namespace Karu.Tests;

/// <summary>
/// add-record-keys 9.1 to 9.4: single-record writes of uuid- and string-keyed (and integer-keyed) entities on one provider.
/// One copy, linked into the SQLite and PostgreSQL test projects; both assert the same literal results, so a difference between
/// the providers fails one of them. The model is built in code. Mapped (tables created by hand): <c>Shipper</c> (uuid key from a
/// database default), <c>Territory</c> (string key, <c>varchar(20)</c>, primary key named <c>pk_terr</c> on PostgreSQL), <c>Region</c>
/// (assigned integer key, <c>integer</c> column) and <c>Depot</c> (identity key, references all three). Managed (tables created by
/// the group 5 DDL): <c>Carrier</c> (uuid key), <c>Country</c> (assigned string key, max 20), <c>Badge</c> (assigned uuid key) and
/// <c>Port</c> (the surrogate key). One handler contract runs through the command <c>Bootstrap</c> of <c>Port</c>.
/// </summary>
internal sealed class RecordKeyWriteScenarios
{
    /// <param name="Provider">The provider the tables are created on.</param>
    /// <param name="Open">Opens a connection to the database that holds them.</param>
    /// <param name="Postgres">True for PostgreSQL. The column types come from <c>Dialect.MappedTypes</c>; the flag is not read.</param>
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open, bool Postgres);

    const string S1 = "0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d";
    const string UuidLike = "5d2c9a7e-3b41-4f08-8a6d-1c9e7b0a2f34";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Regex UuidText = new("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$");

    // ---- model ---------------------------------------------------------------------------------------------------

    static EntityStorage Mapped(KeyGeneration generation) =>
        new(StorageMode.Mapped, null, generation, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null);

    static FieldDef F(string entity, string name, FieldType type, string? column = null, bool required = false, bool unique = false,
        bool mapped = false, ReferenceTarget? target = null, decimal? max = null) =>
        new(name, type, column ?? Naming.Column(name), Label.ForField("sales", entity, name), required: required, unique: unique,
            max: max, target: target, mapped: mapped);

    static KeyDef Key(FieldDef id, KeyType type, bool assigned, KeyGeneration generation, int? max) =>
        new([id], KeySource.Declared, type, assigned, generation, max);

    static readonly ReferenceTarget ShipperTarget = new("Sales.Shipper", "shippers", null, "shipper_id", Mapped: true, KeyType: KeyType.Uuid);
    static readonly ReferenceTarget TerritoryTarget = new("Sales.Territory", "territories", null, "TerritoryCode", Mapped: true, KeyType: KeyType.String);
    static readonly ReferenceTarget TagTarget = new("Sales.Tag", "sales_tag", null, "id", Mapped: false, KeyType: KeyType.String);
    static readonly ReferenceTarget RegionTarget = new("Sales.Region", "regions", null, "region_id", Mapped: true, KeyType: KeyType.Int);

    static readonly EntityDef Shipper = new("sales", "Shipper", [F("Shipper", "name", FieldType.String, "name", true, true, true, max: 50)],
        storage: Mapped(KeyGeneration.Default), table: "shippers", id: FieldDef.ForMappedId("shipper_id", "uuid", KeyType.Uuid));

    static readonly FieldDef TerritoryId = FieldDef.ForDeclaredId(KeyType.String, true, 20, "TerritoryCode", "varchar(20)");

    static readonly EntityDef Territory = new("sales", "Territory",
        [
            F("Territory", "name", FieldType.String, "name", true, mapped: true),
            F("Territory", "shipper", FieldType.Ref, "shipper_id", mapped: true, target: ShipperTarget),
            F("Territory", "parent", FieldType.Ref, "ParentCode", mapped: true, target: TerritoryTarget),
        ],
        storage: Mapped(KeyGeneration.None), table: "territories", id: TerritoryId, key: Key(TerritoryId, KeyType.String, true, KeyGeneration.None, 20));

    static readonly FieldDef RegionId = FieldDef.ForDeclaredId(KeyType.Int, true, null, "region_id", "integer");

    static readonly EntityDef Region = new("sales", "Region", [F("Region", "name", FieldType.String, "name", true, mapped: true)],
        storage: Mapped(KeyGeneration.None), table: "regions", id: RegionId, key: Key(RegionId, KeyType.Int, true, KeyGeneration.None, null));

    static readonly EntityDef Depot = new("sales", "Depot",
        [
            F("Depot", "name", FieldType.String, "name", true, mapped: true),
            F("Depot", "territory", FieldType.Ref, "territory_code", mapped: true, target: TerritoryTarget),
            F("Depot", "shipper", FieldType.Ref, "shipper_id", mapped: true, target: ShipperTarget),
            F("Depot", "region", FieldType.Ref, "region_id", mapped: true, target: RegionTarget),
            F("Depot", "tag", FieldType.Ref, "tag_id", mapped: true, target: TagTarget),
        ],
        storage: Mapped(KeyGeneration.Identity), table: "depots", id: FieldDef.ForMappedId("depot_id"));

    static FieldDef Stamp(string entity) => F(entity, "stamp", FieldType.String, max: 50) with { RequiredWhen = new CondCompare("name", CondOp.Eq, "NeedsStamp") };

    static FieldDef Note(string entity) => F(entity, "note", FieldType.String, max: 50) with { ReadonlyWhen = new CondCompare("name", CondOp.Eq, "Locked") };

    static readonly FieldDef CarrierId = FieldDef.ForDeclaredId(KeyType.Uuid, false, null);

    static readonly EntityDef Carrier = new("sales", "Carrier",
        [F("Carrier", "name", FieldType.String, required: true, unique: true, max: 50), Stamp("Carrier"), Note("Carrier")],
        key: Key(CarrierId, KeyType.Uuid, false, KeyGeneration.Default, null));

    static readonly FieldDef CountryId = FieldDef.ForDeclaredId(KeyType.String, true, 20);

    static readonly EntityDef Country = new("sales", "Country",
        [F("Country", "name", FieldType.String, required: true, max: 50), Stamp("Country"), Note("Country")],
        key: Key(CountryId, KeyType.String, true, KeyGeneration.None, 20));

    static readonly FieldDef BadgeId = FieldDef.ForDeclaredId(KeyType.Uuid, true, null);

    static readonly EntityDef Badge = new("sales", "Badge", [F("Badge", "name", FieldType.String, required: true, max: 50)],
        key: Key(BadgeId, KeyType.Uuid, true, KeyGeneration.None, null));

    static readonly FieldDef TagId = FieldDef.ForDeclaredId(KeyType.String, true, 40);

    static readonly EntityDef Tag = new("sales", "Tag", [F("Tag", "name", FieldType.String, required: true, max: 50), F("Tag", "stamp", FieldType.String, max: 50)],
        key: Key(TagId, KeyType.String, true, KeyGeneration.None, 40));

    static readonly EntityDef Port = new("sales", "Port", [F("Port", "name", FieldType.String, required: true, max: 50), F("Port", "stamp", FieldType.String, max: 50)]);

    static CommandDef StampOf(string entity) =>
        new("Stamp" + entity, "sales", "Sales." + entity, CommandKind.Custom, null, null, [], [new SetDef("stamp", SetToken.User)], []);

    static readonly CommandDef Bootstrap = new("Bootstrap", "sales", "Sales.Port", CommandKind.Custom, null, null, [], [], [], handler: "Sales.Bootstrap");

    static readonly CommandDef ReviewCarrier = new("ReviewCarrier", "sales", "Sales.Carrier", CommandKind.Custom, null, null, [], [], [], handler: "Sales.ReviewCarrier");
    static readonly CommandDef ReviewCountry = new("ReviewCountry", "sales", "Sales.Country", CommandKind.Custom, null, null, [], [], [], handler: "Sales.ReviewCountry");

    static readonly ContractDef ReviewCarrierContract = new("ReviewCarrier", "sales", MetaKind.CommandHandler, "Sales.Carrier", null, []);
    static readonly ContractDef ReviewCountryContract = new("ReviewCountry", "sales", MetaKind.CommandHandler, "Sales.Country", null, []);

    static readonly ContractDef BootstrapContract = new("Bootstrap", "sales", MetaKind.CommandHandler, "Sales.Port", null, [],
        data: new(["Sales.Carriers", "Sales.Countries", "Sales.Tags"], ["Sales.Carrier", "Sales.Country", "Sales.Tag", "Sales.Port"],
            ["Sales.StampCarrier", "Sales.StampCountry", "Sales.StampTag", "Sales.StampPort", "Sales.ReviewCarrier", "Sales.ReviewCountry"]));

    static readonly AppModel Model = new("sales", "Sales",
        [new FeatureDef("sales", "Sales", [Shipper, Territory, Region, Depot, Carrier, Country, Badge, Tag, Port],
            [new QueryDef("Carriers", "sales", "Sales.Carrier", ["id"], null, []), new QueryDef("Countries", "sales", "Sales.Country", ["id"], null, []),
             new QueryDef("Tags", "sales", "Sales.Tag", ["id"], null, [])])
        { Commands = [Bootstrap, StampOf("Carrier"), StampOf("Country"), StampOf("Tag"), StampOf("Port"), ReviewCarrier, ReviewCountry],
            Contracts = [BootstrapContract, ReviewCarrierContract, ReviewCountryContract] }],
        new DataSourceDef("default", "sqlite", null));

    // ---- golden SQL ------------------------------------------------------------------------------------------------

    /// <summary>The golden cases of 9.1 and 9.2: the SQL the write builder makes for uuid, string and integer keys.</summary>
    public static readonly IReadOnlyList<string> GoldenNames =
    [
        "key_write_insert_uuid_default", "key_write_insert_uuid_managed", "key_write_insert_uuid_assigned", "key_write_insert_string_assigned",
        "key_write_insert_int_assigned", "key_write_update_uuid", "key_write_update_string", "key_write_soft_delete_uuid",
        "key_write_hard_delete_string", "key_write_key_exists_string", "key_write_key_exists_uuid",
    ];

    /// <summary>The golden text of <paramref name="name"/> for a dialect's write builder and converter: the statement, then each
    /// parameter with its .NET type.</summary>
    public static string GoldenSql(string name, IWriteBuilder writes, IValueConverter values)
    {
        object? Id(EntityDef entity, object raw) => values.ToDb(entity.Id, raw);
        var deleted = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var uuid = RecordKey.Of(Guid.Parse(S1));
        var sql = name switch
        {
            "key_write_insert_uuid_default" => writes.Insert(Shipper, new Dictionary<string, object?> { ["name"] = "Speedy Express" }),
            "key_write_insert_uuid_managed" => writes.Insert(Carrier, new Dictionary<string, object?> { ["name"] = "Speedy Express" }),
            "key_write_insert_uuid_assigned" => writes.Insert(Badge, new Dictionary<string, object?> { ["id"] = Id(Badge, S1), ["name"] = "Front door" }),
            "key_write_insert_string_assigned" => writes.Insert(Territory, new Dictionary<string, object?> { ["id"] = Id(Territory, "EU/WEST,2"), ["name"] = "Western Europe 2" }),
            "key_write_insert_int_assigned" => writes.Insert(Region, new Dictionary<string, object?> { ["id"] = 4L, ["name"] = "Quarter" }),
            "key_write_update_uuid" => writes.Update(Shipper, uuid, new Dictionary<string, object?> { ["name"] = "Speedy" }),
            "key_write_update_string" => writes.Update(Territory, RecordKey.Of("EU/WEST,2"), new Dictionary<string, object?> { ["name"] = "West" }),
            "key_write_soft_delete_uuid" => writes.SoftDelete(Carrier, uuid, values.ToDb(Carrier.DeletedAt, deleted)!),
            "key_write_hard_delete_string" => writes.HardDelete(Territory, RecordKey.Of("EU/WEST,2")),
            "key_write_key_exists_string" => writes.KeyExists(Territory, RecordKey.Of("EU/WEST,2")),
            "key_write_key_exists_uuid" => writes.KeyExists(Badge, uuid),
            _ => throw new ArgumentException(name),
        };
        return $"-- {name}\n{sql.Sql}\n\n-- parameters\n" + string.Concat(sql.Parameters.Select(p => $"@{p.Key} = {Render(p.Value)}\n"));
    }

    static string Render(object? value) => value switch
    {
        null => "NULL",
        DateTime d => $"{d:yyyy-MM-dd HH:mm:ss} ({d.Kind})",
        _ => $"{Convert.ToString(value, Inv)} ({value.GetType().Name})",
    };

    // ---- fixture ---------------------------------------------------------------------------------------------------

    readonly Db db;
    readonly BootstrapHandler handler = new();
    readonly ReviewHandler review = new();
    readonly IExtensionInvoker invoker;
    readonly RecordService records;

    public RecordKeyWriteScenarios(Db db)
    {
        this.db = db;
        invoker = new InProcessInvoker([new BoundContract(SchemaMap.Contract(BootstrapContract, Model), handler),
            new BoundContract(SchemaMap.Contract(ReviewCarrierContract, Model), review), new BoundContract(SchemaMap.Contract(ReviewCountryContract, Model), review)]);
        records = new RecordService(db.Provider, Model, invoker);
        CreateTables();
    }

    static string UuidDefault => Dialect.MappedTypes.UuidDefault;

    void CreateTables()
    {
        foreach (var entity in new[] { Carrier, Country, Badge, Tag, Port })
            Exec(string.Join("\n", SchemaOperation.ForNewEntity(entity).Select(db.Provider.Ddl.Render)));
        var t = Dialect.MappedTypes;
        var (uuid, text, ident, @int, key) = (t.Uuid, t.Text, t.Identity, t.Int, t.Key);
        Exec($"CREATE TABLE shippers (shipper_id {uuid} PRIMARY KEY NOT NULL {UuidDefault}, name {text} NOT NULL)");
        Exec($"CREATE TABLE territories (\"TerritoryCode\" {key} NOT NULL, name {text} NOT NULL, shipper_id {uuid} NULL REFERENCES shippers (shipper_id), " +
             $"\"ParentCode\" {key} NULL REFERENCES territories (\"TerritoryCode\"), CONSTRAINT pk_terr PRIMARY KEY (\"TerritoryCode\"))");
        Exec($"CREATE TABLE regions (region_id {@int} PRIMARY KEY NOT NULL, name {text} NOT NULL)");
        Exec($"CREATE TABLE depots (depot_id {ident} PRIMARY KEY, name {text} NOT NULL, territory_code {key} NULL REFERENCES territories (\"TerritoryCode\"), " +
             $"shipper_id {uuid} NULL REFERENCES shippers (shipper_id), region_id {@int} NULL REFERENCES regions (region_id), " +
             $"tag_id {Dialect.MappedTypes.TagKey} NULL REFERENCES sales_tag (\"id\"))");
    }

    void Exec(string sql)
    {
        using var c = db.Open();
        c.Execute(sql);
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    static JsonElement Body(params (string Name, object? Value)[] properties) =>
        JsonSerializer.SerializeToElement(properties.ToDictionary(p => p.Name, p => p.Value));

    CreateResult Create(EntityDef entity, params (string Name, object? Value)[] properties) => records.Create(entity, Body(properties));

    static string Errs(IReadOnlyList<FieldError> errors) => string.Join(" | ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    static object? IdJson(EntityDef entity, Record record) => RecordJson.ToJson(entity, record)["id"];

    string Created(EntityDef entity, params (string Name, object? Value)[] properties)
    {
        var created = Create(entity, properties);
        Assert.True(created.IsValid, Errs(created.Errors));
        return Convert.ToString(IdJson(entity, created.Record!), Inv)!;
    }

    long Count(EntityDef entity)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>($"SELECT COUNT(*) FROM \"{entity.Table}\"");
    }

    string Stored(EntityDef entity)
    {
        using var c = db.Open();
        var column = $"\"{entity.Id.Column}\"";
        var text = entity.Id.KeyType == KeyType.Uuid ? Dialect.UuidText(column) : $"CAST({column} AS text)";
        return string.Join(",", c.Query<string>($"SELECT {text} FROM \"{entity.Table}\" ORDER BY 1"));
    }

    // ---- 9.1 generated keys ------------------------------------------------------------------------------------------

    /// <summary>"Create with a generated uuid", "Uuid key with a database default": a mapped (default) and a managed uuid key is
    /// generated by the database, returned lowercase, and addressed by update and delete; integer keys stay numbers.</summary>
    public void Generated_uuid_keys_are_returned_lowercase_and_addressed_by_update_and_delete()
    {
        foreach (var entity in new[] { Shipper, Carrier })
        {
            var created = Create(entity, ("name", "Speedy Express"));
            Assert.True(created.IsValid, Errs(created.Errors));
            var id = Assert.IsType<string>(IdJson(entity, created.Record!));
            Assert.Matches(UuidText, id);
            Assert.Equal(id, Stored(entity));

            var key = RecordKey.Of(Guid.Parse(id));
            var updated = records.Update(entity, key, Body(("name", "Speedy Express Ltd")));
            Assert.True(updated.IsValid, Errs(updated.Errors));
            Assert.Equal("Speedy Express Ltd", updated.Record!["name"]);
            Assert.Equal(id, IdJson(entity, updated.Record));
            Assert.Equal("Speedy Express Ltd", records.Get(entity, key)!["name"]);

            Assert.True(records.Delete(entity, key).IsDeleted);
            Assert.Null(records.Get(entity, key));
            Assert.Equal(DeleteStatus.Missing, records.Delete(entity, key).Status);
            Assert.True(records.Update(entity, key, Body(("name", "Gone"))).NotFound);
            Assert.Equal(entity == Carrier ? 1 : 0, Count(entity)); // managed: soft deleted; mapped: hard delete
        }

        var depot = Created(Depot, ("name", "North Depot"));
        Assert.Equal("1", depot);
        Assert.IsType<long>(IdJson(Depot, records.Create(Depot, Body(("name", "South Depot"))).Record!));
    }

    /// <summary>A generated key refuses an <c>id</c> in the body on create and on update (D6).</summary>
    public void A_generated_key_cannot_be_sent()
    {
        foreach (var entity in new[] { Shipper, Carrier, Depot })
        {
            var sent = entity == Depot ? (object)7L : S1;
            var created = Create(entity, ("id", sent), ("name", "Sent"));
            Assert.Equal("id:readOnly:Id is generated and cannot be set.", Errs(created.Errors));
            Assert.Equal(0, Count(entity));
        }

        var shipper = Created(Shipper, ("name", "Speedy"));
        var update = records.Update(Shipper, RecordKey.Of(Guid.Parse(shipper)), Body(("id", shipper), ("name", "Speedy 2")));
        Assert.Equal("id:readOnly:Id is generated and cannot be set.", Errs(update.Errors));
    }

    /// <summary>Uniqueness of a field on a uuid key: the mapped pre-check (key excluded as a uuid) and the managed index.</summary>
    public void Unique_fields_are_checked_on_uuid_keys()
    {
        foreach (var entity in new[] { Shipper, Carrier })
        {
            var first = Created(entity, ("name", "Dup"));
            var duplicate = Create(entity, ("name", "Dup"));
            Assert.Equal("name:unique:Name is already used.", Errs(duplicate.Errors));

            // The record itself is not a duplicate of itself.
            var key = RecordKey.Of(Guid.Parse(first));
            Assert.True(records.Update(entity, key, Body(("name", "Dup"))).IsValid);
            var other = RecordKey.Of(Guid.Parse(Created(entity, ("name", "Other"))));
            Assert.Equal("name:unique:Name is already used.", Errs(records.Update(entity, other, Body(("name", "Dup"))).Errors));
            Assert.Equal("Other", records.Get(entity, other)!["name"]);
        }
    }

    /// <summary>requiredWhen and readonlyWhen on a uuid- and a string-keyed entity: the proposed record, the matching query and
    /// the stored record are read by key.</summary>
    public void Conditions_run_on_uuid_and_string_keys()
    {
        foreach (var entity in new[] { Carrier, Country })
        {
            (string Name, object? Value)[] With(params (string Name, object? Value)[] fields) =>
                entity == Country ? [("id", "XK"), .. fields] : fields;

            // requiredWhen on create (the proposed record has no key yet).
            Assert.Equal("stamp:required:Stamp is required.", Errs(Create(entity, With(("name", "NeedsStamp"))).Errors));
            var plain = Created(entity, With(("name", "Plain")));
            var key = entity == Country ? RecordKey.Of(plain) : RecordKey.Of(Guid.Parse(plain));

            // requiredWhen on update.
            Assert.Equal("stamp:required:Stamp is required.", Errs(records.Update(entity, key, Body(("name", "NeedsStamp"))).Errors));
            Assert.True(records.Update(entity, key, Body(("name", "NeedsStamp"), ("stamp", "ok"))).IsValid);

            // readonlyWhen: a field of a record the condition holds for is kept; a different value is refused.
            var locked = records.Update(entity, key, Body(("name", "Locked"), ("stamp", "ok"), ("note", "n1")));
            Assert.True(locked.IsValid, Errs(locked.Errors));
            var refused = records.Update(entity, key, Body(("name", "Locked"), ("stamp", "ok"), ("note", "n2")));
            Assert.True(refused.NotAvailable);
            Assert.Equal("note:notAvailable", string.Join(",", refused.Errors.Select(e => $"{e.Field}:{e.Code}")));
            Assert.Equal("n1", records.Get(entity, key)!["note"]);
            Assert.True(records.Update(entity, key, Body(("name", "Locked"), ("stamp", "ok"), ("note", "n1"))).IsValid);
        }
    }

    /// <summary>Deleting a record that live records reference counts them by the key, a uuid bound as the provider does.</summary>
    public void A_referenced_key_is_not_deleted()
    {
        var shipper = Created(Shipper, ("name", "Speedy"));
        var territory = Created(Territory, ("id", "EU/WEST"), ("name", "West"), ("shipper", shipper));
        var shipperKey = RecordKey.Of(Guid.Parse(shipper));
        var refused = records.Delete(Shipper, shipperKey);
        Assert.Equal(DeleteStatus.Referenced, refused.Status);
        Assert.Equal("referenced:Shipper Speedy is used by 1 Territories.", string.Join(",", refused.Errors.Select(e => $"{e.Code}:{e.Message}")));
        Assert.Equal("EU/WEST", territory);

        Assert.True(records.Delete(Territory, RecordKey.Of("EU/WEST")).IsDeleted);
        Assert.True(records.Delete(Shipper, shipperKey).IsDeleted);

        // A string key referenced by its own children.
        Created(Territory, ("id", "NA"), ("name", "North America"));
        Created(Territory, ("id", "NA/EAST"), ("name", "East"), ("parent", "NA"));
        Assert.Equal(DeleteStatus.Referenced, records.Delete(Territory, RecordKey.Of("NA")).Status);
    }

    // ---- 9.2 assigned keys -------------------------------------------------------------------------------------------

    /// <summary>"Create a territory", "String key with a slash and a comma" (write part), "Update cannot change the key" (same id):
    /// a string key with <c>/</c>, <c>,</c>, <c>%</c>, a space, <c>+</c> and non-ASCII text is created, read, updated by key and deleted.</summary>
    /// <param name="trailingSpacesCount">False on SQL Server, where trailing spaces never count in equality and unique indexes
    /// (ADR-0047, ADR-0048): <c>A/B </c> is then a duplicate of <c>A/B</c>.</param>
    public void Assigned_string_keys_are_created_read_updated_and_deleted(bool trailingSpacesCount = true)
    {
        foreach (var text in new[] { "EU/WEST", "EU/WEST,2", "A%2FB", "A+B", "A B", "100%", "Zürich" })
        {
            var created = Create(Territory, ("id", text), ("name", "Name of " + text));
            Assert.True(created.IsValid, text + ": " + Errs(created.Errors));
            Assert.Equal(text, IdJson(Territory, created.Record!));
            Assert.Equal(text, Stored(Territory));

            var key = RecordKey.Of(text);
            Assert.Equal("Name of " + text, records.Get(Territory, key)!["name"]);
            var same = records.Update(Territory, key, Body(("id", text), ("name", "Renamed")));
            Assert.True(same.IsValid, text + ": " + Errs(same.Errors));
            Assert.Equal("Renamed", same.Record!["name"]);
            Assert.Equal(text, IdJson(Territory, same.Record));
            var without = records.Update(Territory, key, Body(("name", "Again")));
            Assert.True(without.IsValid, text + ": " + Errs(without.Errors));
            Assert.Equal("Again", records.Get(Territory, key)!["name"]);

            Assert.True(records.Delete(Territory, key).IsDeleted);
            Assert.Null(records.Get(Territory, key));
            Assert.Equal(0, Count(Territory));
        }

        // A slash and its escape are two keys; no case folding or trimming.
        Created(Territory, ("id", "A/B"), ("name", "slash"));
        Created(Territory, ("id", "A%2FB"), ("name", "escaped"));
        Created(Territory, ("id", "a/b"), ("name", "lower"));
        if (trailingSpacesCount)
            Created(Territory, ("id", "A/B "), ("name", "trailing space"));
        else
            Assert.Equal("id:unique:Territory A/B  already exists.", Errs(Create(Territory, ("id", "A/B "), ("name", "trailing space")).Errors));
        Assert.Equal("slash", records.Get(Territory, RecordKey.Of("A/B"))!["name"]);
        Assert.Equal("escaped", records.Get(Territory, RecordKey.Of("A%2FB"))!["name"]);
        Assert.Equal("lower", records.Get(Territory, RecordKey.Of("a/b"))!["name"]);
        if (trailingSpacesCount) Assert.Equal("trailing space", records.Get(Territory, RecordKey.Of("A/B "))!["name"]);
        else Assert.Equal("slash", records.Get(Territory, RecordKey.Of("A/B "))!["name"]);
        Assert.Equal(trailingSpacesCount ? 4 : 3, Count(Territory));
    }

    /// <summary>"Assigned integer key": region 4 is created with its id, updated by key and deleted.</summary>
    public void Assigned_integer_keys_are_created_updated_and_deleted()
    {
        var created = Create(Region, ("id", 4), ("name", "Quarter"));
        Assert.True(created.IsValid, Errs(created.Errors));
        Assert.Equal(4L, IdJson(Region, created.Record!));
        Assert.Equal("4", Stored(Region));

        var key = RecordKey.Of(4L);
        Assert.True(records.Update(Region, key, Body(("id", 4), ("name", "Fourth"))).IsValid);
        Assert.Equal("Fourth", records.Get(Region, key)!["name"]);
        var changed = records.Update(Region, key, Body(("id", 5), ("name", "Fifth")));
        Assert.Equal("id:readOnly:Id cannot be changed.", Errs(changed.Errors));
        Assert.Equal("4", Stored(Region));

        var largest = Create(Region, ("id", 2147483647), ("name", "Largest"));
        Assert.True(largest.IsValid, Errs(largest.Errors));
        Assert.Equal(2147483647L, IdJson(Region, largest.Record!));

        Assert.True(records.Delete(Region, key).IsDeleted);
        Assert.Null(records.Get(Region, key));
        Assert.Equal("2147483647", Stored(Region));
    }

    /// <summary>"Missing assigned key", wrong JSON kinds, "Key too long"'s neighbours (range) and non-canonical uuids: each is a 422 on
    /// <c>id</c> with its own code, and nothing is inserted.</summary>
    public void A_required_key_wrong_kinds_and_non_canonical_uuids_are_refused()
    {
        string First(CreateResult result) => Errs(result.Errors);

        // required
        Assert.Equal("id:required:Id is required.", First(Create(Territory, ("name", "West"))));
        Assert.Equal("id:required:Id is required.", First(Create(Territory, ("id", null), ("name", "West"))));
        Assert.Equal("id:required:Id is required.", First(Create(Territory, ("id", ""), ("name", "West"))));
        Assert.Equal("id:required:Id is required.", First(Create(Region, ("name", "Quarter"))));
        Assert.Equal("id:required:Id is required.", First(Create(Badge, ("name", "Front door"))));
        Assert.Equal("id:required:Id is required.", First(Create(Country, ("name", "France"))));

        // type
        Assert.Equal("id:type:Id must be text.", First(Create(Territory, ("id", 5), ("name", "West"))));
        Assert.Equal("id:type:Id must be text.", First(Create(Country, ("id", true), ("name", "France"))));
        Assert.Equal("id:type:Id must be a whole number.", First(Create(Region, ("id", "4"), ("name", "Quarter"))));
        Assert.Equal("id:type:Id must be a whole number.", First(Create(Region, ("id", 1.5), ("name", "Quarter"))));
        Assert.Equal("id:type:Id must be a lowercase uuid as text.", First(Create(Badge, ("id", 5), ("name", "Front door"))));
        Assert.Equal("id:type:Id must be a lowercase uuid as text.", First(Create(Badge, ("id", S1.ToUpperInvariant()), ("name", "Front door"))));
        Assert.Equal("id:type:Id must be a lowercase uuid as text.", First(Create(Badge, ("id", S1.Replace("-", "")), ("name", "Front door"))));
        Assert.Equal("id:type:Id must be a lowercase uuid as text.", First(Create(Badge, ("id", "not-a-uuid"), ("name", "Front door"))));

        // range: from 1 up to the width of the column (the mapped column is a 32-bit integer)
        Assert.Equal("id:outOfRange:Id must be between 1 and 2147483647.", First(Create(Region, ("id", 0), ("name", "Quarter"))));
        Assert.Equal("id:outOfRange:Id must be between 1 and 2147483647.", First(Create(Region, ("id", -3), ("name", "Quarter"))));
        Assert.Equal("id:outOfRange:Id must be between 1 and 2147483647.", First(Create(Region, ("id", 2147483648L), ("name", "Quarter"))));

        // the key is checked with the other fields
        Assert.Equal("id:required:Id is required. | name:required:Name is required.", First(Create(Territory)));

        foreach (var entity in new[] { Territory, Region, Badge, Country }) Assert.Equal(0, Count(entity));

        var badge = Created(Badge, ("id", S1), ("name", "Front door"));
        Assert.Equal(S1, badge);
        Assert.Equal(S1, Stored(Badge));
        Assert.Equal("Front door", records.Get(Badge, RecordKey.Of(Guid.Parse(S1)))!["name"]);
    }

    /// <summary>"Key too long": <c>max</c> counts characters (code points), not bytes or UTF-16 units: 20 of <c>ü</c> or of an emoji
    /// fit, 21 do not, and the database check agrees on both providers.</summary>
    /// <param name="utf16Units">True on SQL Server, whose <c>nvarchar(n)</c> column of a managed key counts UTF-16 units: a key of
    /// 20 supplementary characters passes the application check (it counts characters) and does not fit the 20-unit column, so the
    /// database refuses it. Everything else holds as on the other providers.</param>
    public void Key_length_counts_characters(bool utf16Units = false)
    {
        var umlauts = new string('ü', 20);
        var emoji = string.Concat(Enumerable.Repeat("😀", 20));
        Assert.Equal(20, umlauts.Length);
        Assert.Equal(40, emoji.Length); // UTF-16 units; 20 characters

        foreach (var entity in new[] { Territory, Country })
        {
            foreach (var fitting in new[] { "Zürich", umlauts, emoji, new string('x', 20) })
            {
                if (utf16Units && entity == Country && fitting == emoji)
                {
                    Assert.ThrowsAny<DbException>(() => Create(entity, ("id", fitting), ("name", "Fits")));
                    continue;
                }
                var created = Create(entity, ("id", fitting), ("name", "Fits"));
                Assert.True(created.IsValid, entity.Name + ": " + Errs(created.Errors));
                Assert.Equal(fitting, IdJson(entity, created.Record!));
                Assert.Equal("Fits", records.Get(entity, RecordKey.Of(fitting))!["name"]);
                Assert.True(records.Delete(entity, RecordKey.Of(fitting)).IsDeleted);
            }

            foreach (var tooLong in new[] { new string('x', 21), new string('ü', 21), string.Concat(Enumerable.Repeat("😀", 21)) })
            {
                var refused = Create(entity, ("id", tooLong), ("name", "Too long"));
                Assert.Equal("id:maxLength:Id must be at most 20 characters.", Errs(refused.Errors));
            }
        }

        // The managed CHECK counts the same characters when the key is written without the application check: 20 characters
        // pass in either form, 21 do not.
        foreach (var text in new[] { string.Concat(Enumerable.Repeat("😀", 19)) + "z", new string('é', 19) + "z" })
            if (utf16Units && text.Length > 20) Assert.ThrowsAny<DbException>(() => Exec($"INSERT INTO \"{Country.Table}\" (\"id\", \"name\") VALUES ('{text}', 'Direct')"));
            else Exec($"INSERT INTO \"{Country.Table}\" (\"id\", \"name\") VALUES ('{text}', 'Direct')");
        foreach (var text in new[] { string.Concat(Enumerable.Repeat("😀", 20)) + "z", new string('é', 20) + "z" })
            Assert.ThrowsAny<DbException>(() => Exec($"INSERT INTO \"{Country.Table}\" (\"id\", \"name\") VALUES ('{text}', 'Direct')"));
    }

    /// <summary>"Duplicate assigned key": an existing key, live or soft-deleted, is 422 <c>unique</c> on <c>id</c> with
    /// <c>&lt;Label&gt; &lt;key&gt; already exists.</c>; nothing is inserted.</summary>
    public void A_duplicate_key_is_refused_also_against_a_soft_deleted_row()
    {
        var expected = new (EntityDef Entity, string Id, string Message)[]
        {
            (Territory, "EU/WEST", "id:unique:Territory EU/WEST already exists."),
            (Country, "FR", "id:unique:Country FR already exists."),
            (Region, "4", "id:unique:Region 4 already exists."),
            (Badge, S1, $"id:unique:Badge {S1} already exists."),
        };
        foreach (var (entity, id, message) in expected)
        {
            object sent = entity == Region ? 4 : id;
            Created(entity, ("id", sent), ("name", "First"));
            Assert.Equal(message, Errs(Create(entity, ("id", sent), ("name", "Second")).Errors));
            Assert.Equal(1, Count(entity));
            Assert.Equal("First", records.Get(entity, entity == Region ? RecordKey.Of(4L) : entity == Badge ? RecordKey.Of(Guid.Parse(id)) : RecordKey.Of(id))!["name"]);
        }

        // A soft-deleted row keeps its key: the managed entities delete softly.
        foreach (var entity in new[] { Country, Badge })
        {
            var id = entity == Country ? "FR" : S1;
            var key = entity == Country ? RecordKey.Of(id) : RecordKey.Of(Guid.Parse(id));
            Assert.True(records.Delete(entity, key).IsDeleted);
            Assert.Null(records.Get(entity, key));
            Assert.Equal(expected.First(e => e.Entity == entity).Message, Errs(Create(entity, ("id", id), ("name", "Third")).Errors));
            Assert.Equal(1, Count(entity));
            Assert.Null(records.Get(entity, key));
        }
    }

    /// <summary>The unique violation of a concurrent insert: the existence check sees nothing (a provider whose check is blind
    /// stands for a competitor that inserted in between), the insert fails on the primary key, and each dialect's error mapper turns
    /// that into the same 422 <c>unique</c> as the check, whatever the constraint is named.</summary>
    public void A_concurrent_insert_of_the_same_key_is_unique_on_the_primary_key()
    {
        var blind = new RecordService(new BlindKeyCheck(db.Provider), Model, invoker);
        var cases = new (EntityDef Entity, string Insert, object Id, string Message)[]
        {
            (Territory, "INSERT INTO territories (\"TerritoryCode\", name) VALUES ('EU/WEST', 'Competitor')", "EU/WEST", "id:unique:Territory EU/WEST already exists."),
            (Region, "INSERT INTO regions (region_id, name) VALUES (4, 'Competitor')", 4, "id:unique:Region 4 already exists."),
            (Country, $"INSERT INTO \"{Country.Table}\" (\"id\", \"name\") VALUES ('FR', 'Competitor')", "FR", "id:unique:Country FR already exists."),
            (Badge, $"INSERT INTO \"{Badge.Table}\" (\"id\", \"name\") VALUES ('{S1}', 'Competitor')", S1, $"id:unique:Badge {S1} already exists."),
        };
        foreach (var (entity, insert, id, message) in cases)
        {
            // What the database reports for a second insert of the key, mapped by the dialect's error mapper.
            Exec(insert);
            var error = Assert.ThrowsAny<DbException>(() => Exec(insert));
            Assert.True("id" == db.Provider.Errors.TryMapUnique(error, entity), $"{entity.Name}: {error.GetType().Name} {error.Message}");
            Assert.Equal(1, Count(entity));

            // The same through the save: the check is blind, the insert hits the primary key, and the transaction rolls back.
            var created = blind.Create(entity, Body(("id", id), ("name", "Late")));
            Assert.Equal(message, Errs(created.Errors));
            Assert.Null(created.Record);
            Assert.Equal(1, Count(entity));
        }

        // The key is not the cause of another entity's unique violation: a unique name is mapped to its own field.
        Created(Carrier, ("name", "Dup"));
        var duplicate = blind.Create(Carrier, Body(("name", "Dup")));
        Assert.Equal("name:unique:Name is already used.", Errs(duplicate.Errors));
    }

    /// <summary>"Update cannot change the key": a body <c>id</c> that differs from the record's key is 422 <c>readOnly</c> and changes
    /// nothing; the same <c>id</c> is accepted and dropped.</summary>
    public void Update_cannot_change_the_key()
    {
        Created(Territory, ("id", "EU/WEST"), ("name", "Western Europe"));
        var key = RecordKey.Of("EU/WEST");

        var changed = records.Update(Territory, key, Body(("id", "EU/EAST"), ("name", "West")));
        Assert.False(changed.IsValid);
        Assert.Equal("id:readOnly:Id cannot be changed.", Errs(changed.Errors));
        Assert.Equal("Western Europe", records.Get(Territory, key)!["name"]);
        Assert.Null(records.Get(Territory, RecordKey.Of("EU/EAST")));
        Assert.Equal("EU/WEST", Stored(Territory));

        // Other kinds and nulls differ from the key too.
        foreach (var other in new object?[] { 5, null, "", "eu/west", "EU/WEST " })
            Assert.Equal("id:readOnly:Id cannot be changed.", Errs(records.Update(Territory, key, Body(("id", other), ("name", "West"))).Errors));

        var same = records.Update(Territory, key, Body(("id", "EU/WEST"), ("name", "West")));
        Assert.True(same.IsValid, Errs(same.Errors));
        Assert.Equal("EU/WEST", IdJson(Territory, same.Record!));
        Assert.Equal("West", same.Record!["name"]);
        Assert.Equal("EU/WEST", Stored(Territory));

        // The key error comes with the other errors, in field order.
        var both = records.Update(Territory, key, Body(("id", "X"), ("name", "")));
        Assert.Equal("id:readOnly:Id cannot be changed. | name:required:Name is required.", Errs(both.Errors));

        // A record that is not there is a missing record, whatever the body says.
        Assert.True(records.Update(Territory, RecordKey.Of("NOPE"), Body(("id", "X"), ("name", "West"))).NotFound);

        // The uuid key and the integer key behave the same way.
        var badge = RecordKey.Of(Guid.Parse(Created(Badge, ("id", S1), ("name", "Front door"))));
        Assert.Equal("id:readOnly:Id cannot be changed.", Errs(records.Update(Badge, badge, Body(("id", UuidLike), ("name", "Back door"))).Errors));
        Assert.True(records.Update(Badge, badge, Body(("id", S1), ("name", "Back door"))).IsValid);
        Assert.Equal("Back door", records.Get(Badge, badge)!["name"]);
    }

    // ---- 9.3 references ----------------------------------------------------------------------------------------------

    /// <summary>"Reference to a uuid key" (write), "Reference that is not a number": a uuid, a string and an integer reference
    /// are accepted in the JSON form of the target's key; another kind is <c>type</c>; an unknown key is <c>reference</c>.</summary>
    public void References_on_write_take_the_targets_key_type()
    {
        var shipper = Created(Shipper, ("name", "Speedy Express"));
        Created(Territory, ("id", "EU/WEST,2"), ("name", "West"));
        Created(Region, ("id", 4), ("name", "Quarter"));

        var created = Create(Depot, ("name", "North Depot"), ("shipper", shipper), ("territory", "EU/WEST,2"), ("region", 4));
        Assert.True(created.IsValid, Errs(created.Errors));
        var json = RecordJson.ToJson(Depot, created.Record!);
        Assert.Equal($"{{\"id\":{shipper},\"display\":\"Speedy Express\"}}".Replace(shipper, "\"" + shipper + "\""), JsonSerializer.Serialize(json["shipper"]));
        Assert.Equal("{\"id\":\"EU/WEST,2\",\"display\":\"West\"}", JsonSerializer.Serialize(json["territory"]));
        Assert.Equal("{\"id\":4,\"display\":\"Quarter\"}", JsonSerializer.Serialize(json["region"]));
        using (var c = db.Open())
        {
            Assert.Equal(shipper, Convert.ToString(c.ExecuteScalar("SELECT shipper_id FROM depots"), Inv));
            Assert.Equal("EU/WEST,2", c.ExecuteScalar<string>("SELECT territory_code FROM depots"));
            Assert.Equal(4L, c.ExecuteScalar<long>("SELECT region_id FROM depots"));
        }

        // Another JSON kind for the key is a type error, never a conversion.
        Assert.Equal("shipper:type:Shipper must be the id of a record (a lowercase uuid as text).", Errs(Create(Depot, ("name", "A"), ("shipper", 5)).Errors));
        Assert.Equal("shipper:type:Shipper must be the id of a record (a lowercase uuid as text).", Errs(Create(Depot, ("name", "A"), ("shipper", shipper.ToUpperInvariant())).Errors));
        Assert.Equal("shipper:type:Shipper must be the id of a record (a lowercase uuid as text).", Errs(Create(Depot, ("name", "A"), ("shipper", "Speedy Express")).Errors));
        Assert.Equal("territory:type:Territory must be the id of a record (text).", Errs(Create(Depot, ("name", "A"), ("territory", 7)).Errors));
        Assert.Equal("region:type:Region must be the id of a record (a whole number).", Errs(Create(Depot, ("name", "A"), ("region", "4")).Errors));
        Assert.Equal("region:type:Region must be the id of a record (a whole number).", Errs(Create(Depot, ("name", "A"), ("region", 4.5)).Errors));

        // An unknown key is a reference error, collected with the other errors in field order.
        var unknown = Create(Depot, ("name", "A"), ("territory", "NOPE"), ("shipper", UuidLike), ("region", 99));
        Assert.Equal($"territory:reference:Territory NOPE does not exist. | shipper:reference:Shipper {UuidLike} does not exist. | region:reference:Region 99 does not exist.",
            Errs(unknown.Errors));
        Assert.Equal(1, Count(Depot));

        // An update changes a reference to another key of each type, and clears it.
        var depot = RecordKey.Of(Convert.ToInt64(IdJson(Depot, created.Record!), Inv));
        Created(Territory, ("id", "NA-EAST"), ("name", "East"));
        var moved = records.Update(Depot, depot, Body(("name", "North Depot"), ("territory", "NA-EAST"), ("shipper", null), ("region", 4)));
        Assert.True(moved.IsValid, Errs(moved.Errors));
        using (var c = db.Open())
        {
            Assert.Equal("NA-EAST", c.ExecuteScalar<string>("SELECT territory_code FROM depots"));
            Assert.Null(c.ExecuteScalar<object>("SELECT shipper_id FROM depots"));
        }
        Assert.Equal("territory:reference:Territory NOPE does not exist.",
            Errs(records.Update(Depot, depot, Body(("name", "North Depot"), ("territory", "NOPE"))).Errors));

        // A reference to a deleted record is no reference.
        Assert.True(records.Delete(Territory, RecordKey.Of("EU/WEST,2")).IsDeleted);
        Assert.Equal("territory:reference:Territory EU/WEST,2 does not exist.", Errs(Create(Depot, ("name", "B"), ("territory", "EU/WEST,2")).Errors));
    }

    /// <summary>A key from the wire is typed by guessing; every key that enters the engine is parsed again as the entity's key type
    /// (the contract's LANDMINE): a string key that looks like a uuid, or like a number, is found, updated and deleted whichever
    /// way it arrives; a key that does not parse as the entity's type is a missing record.</summary>
    public void A_key_is_parsed_as_the_entitys_key_type()
    {
        // The string key looks like a lowercase uuid.
        var created = Create(Tag, ("id", UuidLike), ("name", "Looks like a uuid"));
        Assert.True(created.IsValid, Errs(created.Errors));
        Assert.Equal(UuidLike, IdJson(Tag, created.Record!));
        var guessed = RecordKey.Of(Guid.Parse(UuidLike)); // as the wire types it
        var stringKey = RecordKey.Of(UuidLike);
        Assert.NotEqual(guessed, stringKey);

        foreach (var key in new[] { guessed, stringKey })
        {
            Assert.Equal("Looks like a uuid", records.Get(Tag, key)!["name"]);
            Assert.Equal("Looks like a uuid", records.Get(Tag, key, Caller.Unrestricted)!["name"]);
        }
        var renamed = records.Update(Tag, guessed, Body(("id", UuidLike), ("name", "Renamed")));
        Assert.True(renamed.IsValid, Errs(renamed.Errors));
        Assert.Equal(UuidLike, IdJson(Tag, renamed.Record!));
        Assert.Equal("id:readOnly:Id cannot be changed.", Errs(records.Update(Tag, guessed, Body(("id", UuidLike.ToUpperInvariant()), ("name", "X"))).Errors));

        // A reference to it is its text.
        var depot = Create(Depot, ("name", "Depot"), ("tag", UuidLike));
        Assert.True(depot.IsValid, Errs(depot.Errors));
        Assert.Equal(DeleteStatus.Referenced, records.Delete(Tag, guessed).Status);
        Assert.True(records.Delete(Depot, RecordKey.Of(Convert.ToInt64(IdJson(Depot, depot.Record!), Inv))).IsDeleted);
        Assert.True(records.Delete(Tag, guessed).IsDeleted);
        Assert.Null(records.Get(Tag, stringKey));

        // A string key that looks like a number arrives as an integer key.
        Created(Territory, ("id", "7"), ("name", "Seven"));
        Assert.Equal("Seven", records.Get(Territory, RecordKey.Of(7L))!["name"]);
        Assert.True(records.Update(Territory, RecordKey.Of(7L), Body(("name", "Seven again"))).IsValid);
        Assert.True(records.Delete(Territory, RecordKey.Of(7L)).IsDeleted);

        // A key that does not parse as the entity's key type is a missing record, never an exception.
        Assert.Null(records.Get(Region, guessed));
        Assert.Null(records.Get(Region, stringKey));
        Assert.True(records.Update(Region, guessed, Body(("name", "X"))).NotFound);
        Assert.Equal(DeleteStatus.Missing, records.Delete(Region, stringKey).Status);
        Assert.Null(records.Get(Badge, RecordKey.Of(7L)));
        Assert.Null(records.Get(Badge, RecordKey.Of("not a uuid")));
        Assert.Equal(DeleteStatus.Missing, records.Delete(Badge, RecordKey.Of("EU/WEST")).Status);
        Assert.Null(records.Get(Territory, RecordKey.Of("a,b", RecordKey.Of(1L)))); // composite keys are not single keys
    }

    // ---- 9.4 handler data --------------------------------------------------------------------------------------------

    sealed class BootstrapHandler : CommandHandler
    {
        public Func<EntityRecord, HandlerContext, HandlerResult> Action { get; set; } = (_, _) => HandlerResult.Ok;
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Action(record, context);
    }

    /// <summary>A command handler of a uuid- or string-keyed entity: its record carries the key, and its change is written by key.</summary>
    sealed class ReviewHandler : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) =>
            HandlerResult.Ok.Set("note", "reviewed " + record.Key!.Text);
    }

    CommandResult RunBootstrap(long port) =>
        new CommandService(db.Provider, Model, extensions: invoker).Run(Bootstrap, port, JsonSerializer.SerializeToElement(new { }),
            new Caller("Alice", new HashSet<string>()) { Subject = "dev:Alice" });

    /// <summary>A handler's <c>Create</c> returns the new uuid or string key (typed as the entity's key), and <c>Run</c> on that key
    /// works, also for a key typed as the wire guesses it; integer handler code is unchanged.</summary>
    public void Handler_data_creates_and_runs_with_uuid_string_and_integer_keys()
    {
        var port = Convert.ToInt64(IdJson(Port, Create(Port, ("name", "Anchor")).Record!), Inv);
        RecordKey? carrier = null, country = null, odd = null;
        long created = 0;
        var carriers = new List<RecordKey?>();
        var countries = new List<RecordKey?>();
        var tags = new List<RecordKey?>();
        handler.Action = (_, c) =>
        {
            carrier = c.Data.Create("Carrier", new Dictionary<string, object?> { ["name"] = "Speedy" });
            country = c.Data.Create("Country", new Dictionary<string, object?> { ["id"] = "FR", ["name"] = "France" });
            odd = c.Data.Create("Tag", new Dictionary<string, object?> { ["id"] = UuidLike, ["name"] = "Odd" });
            created = c.Data.Create("Port", new Dictionary<string, object?> { ["name"] = "Pier" });
            c.Data.Run("StampCarrier", carrier);
            c.Data.Run("StampCountry", country);
            c.Data.Run("StampTag", RecordKey.Of(Guid.Parse(UuidLike))); // a string key typed as the wire guesses it
            c.Data.Run("StampPort", created);
            c.Data.Run("ReviewCarrier", carrier);
            c.Data.Run("ReviewCountry", country);
            carriers.AddRange(c.Data.Query("Carriers").Rows.Select(r => r.Key));
            countries.AddRange(c.Data.Query("Countries").Rows.Select(r => r.Key));
            tags.AddRange(c.Data.Query("Tags").Rows.Select(r => r.Key));
            return HandlerResult.Ok;
        };
        var result = RunBootstrap(port);
        Assert.True(result.IsOk, Errs(result.Errors));

        Assert.Equal(RecordKeyPartType.Uuid, carrier!.Types[0]);
        Assert.Matches(UuidText, carrier.Text);
        Assert.Equal(RecordKeyPartType.String, country!.Types[0]);
        Assert.Equal("FR", country.Text);
        Assert.Equal(RecordKeyPartType.String, odd!.Types[0]); // typed by the entity, not by what the text looks like
        Assert.Equal(UuidLike, odd.Text);
        Assert.Equal(carrier, Assert.Single(carriers));
        Assert.Equal("FR", Assert.Single(countries)!.Text);
        Assert.Equal(odd, Assert.Single(tags));

        // Each Run took effect on its record: the command sets the stamp to the caller.
        Assert.Equal("Alice", records.Get(Carrier, carrier)!["stamp"]);
        Assert.Equal("Alice", records.Get(Country, country)!["stamp"]);
        Assert.Equal("Alice", records.Get(Tag, odd)!["stamp"]);
        Assert.Equal("Alice", records.Get(Port, RecordKey.Of(created))!["stamp"]);
        Assert.Equal("reviewed " + carrier.Text, records.Get(Carrier, carrier)!["note"]); // a handler of a uuid-keyed record
        Assert.Equal("reviewed FR", records.Get(Country, country)!["note"]);               // and of a string-keyed one
        Assert.Null(records.Get(Port, RecordKey.Of(port))!["stamp"]);
    }

    /// <summary>A nested create of an assigned key that exists is refused with the unique message, and the root rolls back with it.</summary>
    public void A_nested_duplicate_key_rolls_back_the_command()
    {
        var port = Convert.ToInt64(IdJson(Port, Create(Port, ("name", "Anchor")).Record!), Inv);
        string? message = null;
        handler.Action = (_, c) =>
        {
            c.Data.Create("Country", new Dictionary<string, object?> { ["id"] = "FR", ["name"] = "France" });
            try { c.Data.Create("Country", new Dictionary<string, object?> { ["id"] = "FR", ["name"] = "Again" }); }
            catch (HandlerDataException error) { message = error.Message; }
            return HandlerResult.Ok;
        };
        Assert.False(RunBootstrap(port).IsOk);
        Assert.Equal("Country FR already exists.", message);
        Assert.Equal(0, Count(Country));
    }

    // ---- a provider whose key existence check does not see a competitor's row ------------------------------------------

    sealed class BlindKeyCheck(IDialectProvider inner) : IDialectProvider
    {
        public string Name => inner.Name;
        public DialectLimits Limits => inner.Limits;
        public IConnectionFactory Connections => inner.Connections;
        public IQueryCompiler QueryCompiler => inner.QueryCompiler;
        public IValueConverter Values => inner.Values;
        public ITypeMapper Types => inner.Types;
        public IDdlGenerator Ddl => inner.Ddl;
        public IWriteBuilder Writes { get; } = new BlindWrites(inner.Writes);
        public IDbErrorMapper Errors => inner.Errors;
        public IJournalSql Journal => inner.Journal;
        public IMigrationSessionSql MigrationSession => inner.MigrationSession;
        public IPlatformMigrationProvider PlatformMigrations => inner.PlatformMigrations;
        public IPlatformSql PlatformSql => inner.PlatformSql;
        public DbTransaction BeginWriteTransaction(DbConnection connection, TimeSpan timeout) => inner.BeginWriteTransaction(connection, timeout);
        public DbTransaction BeginReadTransaction(DbConnection connection) => inner.BeginReadTransaction(connection);
        public void RegisterTypeHandlers() => inner.RegisterTypeHandlers();
    }

    sealed class BlindWrites(IWriteBuilder inner) : IWriteBuilder
    {
        public CompiledSql Insert(EntityDef entity, IReadOnlyDictionary<string, object?> values) => inner.Insert(entity, values);
        public CompiledSql Update(EntityDef entity, RecordKey id, IReadOnlyDictionary<string, object?> values, UpdateGuard? guard = null) => inner.Update(entity, id, values, guard);
        public CompiledSql SoftDelete(EntityDef entity, RecordKey id, object deletedAtStored) => inner.SoftDelete(entity, id, deletedAtStored);
        public CompiledSql HardDelete(EntityDef entity, RecordKey id) => inner.HardDelete(entity, id);
        public CompiledSql KeyExists(EntityDef entity, RecordKey id) => new("SELECT 1 WHERE 1 = 0", new Dictionary<string, object?>());
    }
}
