using System.Data.Common;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>
/// add-record-keys 6.1 and 6.2: reads of uuid- and string-keyed mapped entities on one provider, with the tables created
/// by the test. One copy, linked into the SQLite and PostgreSQL test projects; both assert the same literal results, so
/// a difference between the providers fails one of them. Entities (all mapped, built in code): <c>Shipper</c> (uuid key
/// with a database default, display <c>name</c>), <c>Tag</c> (uuid key, the key is its display text), <c>Territory</c>
/// (string key, display <c>name</c>, references <c>Shipper</c> and itself), <c>Zone</c> (string key, the key is its
/// display text) and <c>Depot</c> (integer key, references <c>Territory</c> and <c>Shipper</c>, copies the shipper's name).
/// </summary>
internal sealed class RecordKeyReadScenarios
{
    /// <param name="Provider">The provider the tables are created on.</param>
    /// <param name="Open">Opens a connection to the database that holds them.</param>
    /// <param name="Postgres">True for PostgreSQL. The column types come from <c>Dialect.MappedTypes</c>; the flag is not read.</param>
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open, bool Postgres);

    const string S1 = "0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d";
    const string S2 = "c6a1f0d4-5b2e-4f7a-9d3c-8e1b2a4c6d70";
    const string Upper = "aabbccdd-0000-4000-8000-000000000001";
    const string T1 = "aaaaaaaa-1111-4111-8111-11111111111a";
    const string T2 = "bbbbbbbb-2222-4222-8222-22222222222b";

    static readonly Regex UuidText = new("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$");

    static EntityStorage Storage(KeyGeneration generation) =>
        new(StorageMode.Mapped, null, generation, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null);

    static FieldDef F(string entity, string name, FieldType type, string column, bool required = false, ReferenceTarget? target = null) =>
        new(name, type, column, Label.ForField("sales", entity, name), required: required, target: target, mapped: true);

    static readonly ReferenceTarget ShipperTarget = new("Sales.Shipper", "shippers", null, "shipper_id", Mapped: true, KeyType: KeyType.Uuid);
    static readonly ReferenceTarget TerritoryTarget = new("Sales.Territory", "territories", null, "TerritoryCode", Mapped: true, KeyType: KeyType.String);

    static readonly FieldDef ShipperName = F("Shipper", "name", FieldType.String, "name", true);

    static readonly EntityDef Shipper = new("sales", "Shipper", [ShipperName], storage: Storage(KeyGeneration.Default), table: "shippers",
        id: FieldDef.ForMappedId("shipper_id", "uuid", KeyType.Uuid));

    static readonly EntityDef Tag = new("sales", "Tag", [F("Tag", "weight", FieldType.Int, "weight", true)],
        storage: Storage(KeyGeneration.Default), table: "tags", id: FieldDef.ForMappedId("tag_id", "uuid", KeyType.Uuid));

    static readonly EntityDef Territory = new("sales", "Territory",
        [
            F("Territory", "name", FieldType.String, "name", true),
            F("Territory", "shipper", FieldType.Ref, "shipper_id", target: ShipperTarget),
            F("Territory", "parent", FieldType.Ref, "ParentCode", target: TerritoryTarget),
        ],
        storage: Storage(KeyGeneration.None), table: "territories", id: FieldDef.ForMappedId("TerritoryCode", "varchar(20)", KeyType.String));

    static readonly EntityDef Zone = new("sales", "Zone", [F("Zone", "capacity", FieldType.Int, "capacity", true)],
        storage: Storage(KeyGeneration.None), table: "zones", id: FieldDef.ForMappedId("ZoneCode", "varchar(20)", KeyType.String));

    static readonly EntityDef Depot = new("sales", "Depot",
        [
            F("Depot", "name", FieldType.String, "name", true),
            F("Depot", "territory", FieldType.Ref, "territory_code", target: TerritoryTarget),
            F("Depot", "shipper", FieldType.Ref, "shipper_id", target: ShipperTarget),
            F("Depot", "shipperName", FieldType.String, "shipper_name") with { Snapshot = new SnapshotDef("shipper.name", "shipper", ShipperName) },
        ],
        storage: Storage(KeyGeneration.Identity), table: "depots", id: FieldDef.ForMappedId("depot_id"));

    static readonly QueryDef TerritoriesOf = new("TerritoriesOf", "sales", "Sales.Territory", ["name", "shipper"],
        new CondCompare("shipper", CondOp.Eq, new ParamRef("shipper")), [new OrderDef("name")])
    {
        Params = [new QueryParamDef("shipper", new FieldDef("shipper", FieldType.Ref, "shipper_id",
            new Label("sales.queries.TerritoriesOf.params.shipper", "Shipper"), target: ShipperTarget, mapped: true), true)],
    };

    static readonly QueryDef AllTerritories = new("AllTerritories", "sales", "Sales.Territory", ["name", "shipper", "parent"], null, [new OrderDef("name")]);

    static readonly AppModel Model = new("sales", "Sales",
        [new FeatureDef("sales", "Sales", [Shipper, Tag, Territory, Zone, Depot], [TerritoriesOf, AllTerritories])],
        new DataSourceDef("default", "sqlite", null));

    readonly Db db;
    readonly AppModel model = Model;
    readonly RecordService records;

    /// <summary>The golden cases of 6.2: the SQL that reads of uuid, string and integer keys compile to.</summary>
    public static readonly IReadOnlyList<string> GoldenNames =
    [
        "key_zone_list", "key_zone_list_desc", "key_zone_get", "key_zone_lookup", "key_shipper_list", "key_shipper_get",
        "key_shipper_lookup", "key_tag_lookup", "key_depot_list", "key_territory_by_shipper", "key_territory_filtered",
    ];

    /// <summary>The golden text of <paramref name="name"/> for a dialect's compiler and converter: the data statement and
    /// the count statement.</summary>
    public static string GoldenSql(string name, IQueryCompiler compiler, IValueConverter values)
    {
        var query = name switch
        {
            "key_zone_list" => QueryResolver.ListQuery(Model, Zone, new ListRequest()).Query!,
            "key_zone_list_desc" => QueryResolver.ListQuery(Model, Zone, new ListRequest(Sort: "id", Dir: "desc")).Query!,
            "key_zone_get" => QueryResolver.ByKey(Model, Zone, RecordKey.Of("a/1"), null, values),
            "key_zone_lookup" => QueryResolver.Lookup(Model, Zone, "a/1", "10", null, values).Query!,
            "key_shipper_list" => QueryResolver.ListQuery(Model, Shipper, new ListRequest()).Query!,
            "key_shipper_get" => QueryResolver.ByKey(Model, Shipper, RecordKey.Of(Guid.Parse(S1)), null, values),
            "key_shipper_lookup" => QueryResolver.Lookup(Model, Shipper, S1, "10", null, values).Query!,
            "key_tag_lookup" => QueryResolver.Lookup(Model, Tag, T1, "10", null, values).Query!,
            "key_depot_list" => QueryResolver.ListQuery(Model, Depot, new ListRequest(Sort: "territory")).Query!,
            "key_territory_by_shipper" => QueryResolver.NamedQuery(Model, TerritoriesOf,
                new ListRequest { Params = new Dictionary<string, IReadOnlyList<string>> { ["shipper"] = [S1] } }, values).Query!,
            "key_territory_filtered" => QueryResolver.NamedQuery(Model, AllTerritories,
                new ListRequest { Filters = ["parent:eq:EU/WEST"], AllowedFilters = ["parent"] }, values).Query!,
            _ => throw new ArgumentException(name),
        };
        var compiled = compiler.Compile(query);
        return $"-- data\n{compiled.Data.Sql}\n\n-- count\n{compiled.Count.Sql}\n";
    }

    public RecordKeyReadScenarios(Db db)
    {
        this.db = db;
        records = new RecordService(db.Provider, model);
        CreateTables();
        Seed();
    }

    // ---- fixture ---------------------------------------------------------------------------------------------

    static string UuidDefault => Dialect.MappedTypes.UuidDefault;

    void CreateTables()
    {
        var t = Dialect.MappedTypes;
        var (uuid, text, id, @int, key) = (t.Uuid, t.Text, t.Identity, t.Int, t.Key);
        Exec($"CREATE TABLE shippers (shipper_id {uuid} PRIMARY KEY NOT NULL {UuidDefault}, name {text} NOT NULL)");
        Exec($"CREATE TABLE tags (tag_id {uuid} PRIMARY KEY NOT NULL {UuidDefault}, weight {@int} NOT NULL)");
        Exec($"CREATE TABLE territories (\"TerritoryCode\" {key} PRIMARY KEY NOT NULL, name {text} NOT NULL, " +
             $"shipper_id {uuid} NULL REFERENCES shippers (shipper_id), \"ParentCode\" {key} NULL REFERENCES territories (\"TerritoryCode\"))");
        Exec($"CREATE TABLE zones (\"ZoneCode\" {key} PRIMARY KEY NOT NULL, capacity {@int} NOT NULL)");
        Exec($"CREATE TABLE depots (depot_id {id} PRIMARY KEY, name {text} NOT NULL, territory_code {key} NULL REFERENCES territories (\"TerritoryCode\"), " +
             $"shipper_id {uuid} NULL REFERENCES shippers (shipper_id), shipper_name {text} NULL)");
    }

    void Seed()
    {
        Exec($"INSERT INTO shippers (shipper_id, name) VALUES ('{S1}', 'Speedy Express'), ('{S2}', 'Federal Shipping'), ('{Upper.ToUpperInvariant()}', 'Upper Case Ltd')");
        Exec($"INSERT INTO tags (tag_id, weight) VALUES ('{T1}', 1), ('{T2}', 2)");
        Exec("INSERT INTO territories (\"TerritoryCode\", name, shipper_id, \"ParentCode\") VALUES " +
             $"('EU/WEST', 'Western Europe', '{S1}', NULL), ('EU/WEST,2', 'Western Europe 2', '{S1}', 'EU/WEST'), " +
             $"('A/B', 'Area slash', '{S2}', NULL), ('A%2FB', 'Area escaped slash', NULL, NULL), ('A+B', 'Area plus', NULL, NULL), " +
             "('A B', 'Area space', NULL, NULL), ('A,B', 'Area comma', NULL, NULL), ('Zürich', 'Zurich', NULL, NULL)");
        Exec("INSERT INTO zones (\"ZoneCode\", capacity) VALUES ('b', 2), ('B', 1), ('a/1', 3), ('Ä', 4)");
        Exec($"INSERT INTO depots (name, territory_code, shipper_id, shipper_name) VALUES ('North Depot', 'EU/WEST', '{S1}', 'Speedy Express'), ('South Depot', NULL, '{S2}', NULL)");
    }

    void Exec(string sql)
    {
        using var c = db.Open();
        c.Execute(sql);
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static string Dump(object? value) => JsonSerializer.Serialize(value, Plain);

    string Row(EntityDef entity, RecordKey key) => records.Get(entity, key) is { } r ? Dump(RecordJson.ToJson(entity, r)) : "missing";

    ListResult Page(EntityDef entity, ListRequest? request = null)
    {
        var result = records.List(entity, request ?? new ListRequest(Size: "100"));
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}:{e.Code}")));
        return result;
    }

    IEnumerable<string> Ids(EntityDef entity, ListResult result) => result.Items.Select(r => Convert.ToString(RecordJson.ToJson(entity, r)["id"])!);

    string Items(LookupResult lookup) => Dump(lookup.Items.Select(RecordJson.ToJson).ToList());

    long Scalar(CompiledSql sql)
    {
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(sql.Sql, new DynamicParameters(sql.Parameters)));
    }

    long Count(ResolvedQuery query) => Scalar(db.Provider.QueryCompiler.Compile(query).Count);

    // ---- scenarios -------------------------------------------------------------------------------------------

    /// <summary>"Integer id stays a number", "String id" and "Uuid id as string": the ids of a list as JSON.</summary>
    /// <param name="sqlServerGuidOrder">True on SQL Server, where a <c>uniqueidentifier</c> sorts in its own byte order (the last six
    /// bytes first; storage-mapping "Same key behaviour on every provider"): the shippers then list with the upper-case-looking key
    /// <c>aabbccdd-...</c> first.</param>
    public void Lists_write_ids_by_key_type(bool sqlServerGuidOrder = false)
    {
        var shippers = Page(Shipper);
        Assert.Equal(3, shippers.Total);
        var s1 = $$$"""{"id":"{{{S1}}}","name":"Speedy Express"}""";
        var upper = $$$"""{"id":"{{{Upper}}}","name":"Upper Case Ltd"}""";
        var s2 = $$$"""{"id":"{{{S2}}}","name":"Federal Shipping"}""";
        // Byte order of the lowercase text, which is also the byte order of a PostgreSQL uuid.
        Assert.Equal("[" + string.Join(",", sqlServerGuidOrder ? [upper, s1, s2] : [s1, upper, s2]) + "]",
            Dump(shippers.Items.Select(r => RecordJson.ToJson(Shipper, r)).ToList()));

        var depots = Page(Depot);
        Assert.Equal($$$"""[{"id":1,"name":"North Depot","territory":{"id":"EU/WEST","display":"Western Europe"},"shipper":{"id":"{{{S1}}}","display":"Speedy Express"},"shipperName":"Speedy Express"},{"id":2,"name":"South Depot","territory":null,"shipper":{"id":"{{{S2}}}","display":"Federal Shipping"},"shipperName":null}]""",
            Dump(depots.Items.Select(r => RecordJson.ToJson(Depot, r)).ToList()));
        Assert.Equal(JsonValueKind.Number, JsonSerializer.SerializeToElement(RecordJson.ToJson(Depot, depots.Items[0])["id"]).ValueKind);
        Assert.Equal(JsonValueKind.String, JsonSerializer.SerializeToElement(RecordJson.ToJson(Shipper, shippers.Items[0])["id"]).ValueKind);
        Assert.Equal(JsonValueKind.String, JsonSerializer.SerializeToElement(RecordJson.ToJson(Territory, Page(Territory).Items[0])["id"]).ValueKind);
    }

    /// <summary>Reads of a uuid column come back lowercase on both providers (SQLite keeps what was written; the read
    /// lowercases it), and a database default fills a key the insert leaves out.</summary>
    public void Uuids_read_lowercase_and_defaults_fill_the_key()
    {
        Assert.Contains(Upper, Ids(Shipper, Page(Shipper)));
        Assert.DoesNotContain(Upper.ToUpperInvariant(), Ids(Shipper, Page(Shipper)));
        Exec("INSERT INTO shippers (name) VALUES ('Generated Freight')");
        var generated = Ids(Shipper, Page(Shipper)).Single(id => id is not (S1 or S2 or Upper));
        Assert.Matches(UuidText, generated);
        Assert.Equal("Generated Freight", records.Get(Shipper, RecordKey.Of(Guid.Parse(generated)))!["name"]);
    }

    /// <summary>"Territory with a uuid shipper" and "Reference display": <c>{ id: "&lt;u&gt;", display }</c>; a string
    /// reference and a null one.</summary>
    public void References_show_the_target_key_and_display()
    {
        Assert.Equal($$$"""{"id":"EU/WEST,2","name":"Western Europe 2","shipper":{"id":"{{{S1}}}","display":"Speedy Express"},"parent":{"id":"EU/WEST","display":"Western Europe"}}""",
            Row(Territory, RecordKey.Of("EU/WEST,2")));
        Assert.Equal("""{"id":"A+B","name":"Area plus","shipper":null,"parent":null}""", Row(Territory, RecordKey.Of("A+B")));
        var territory = records.Get(Territory, RecordKey.Of("EU/WEST,2"))!;
        var shipper = Assert.IsType<RefValue>(territory["shipper"]);
        Assert.Equal(RecordKey.Of(Guid.Parse(S1)), shipper.Id);
        Assert.Equal(Guid.Parse(S1), shipper.Id.AsGuid());
        Assert.Equal("EU/WEST", Assert.IsType<RefValue>(territory["parent"]).Id.AsString());
    }

    /// <summary>"Read by a string key with a slash" (engine part) and "String key with a slash and a comma" (read part):
    /// each key reaches its own record, case and escapes are exact.</summary>
    /// <param name="trailingSpacesCount">False on SQL Server, where trailing spaces never count in equality (ADR-0047, ADR-0048):
    /// <c>EU/WEST </c> then finds <c>EU/WEST</c>.</param>
    public void Get_by_key_is_exact(bool trailingSpacesCount = true)
    {
        foreach (var (key, name) in new[]
        {
            ("EU/WEST,2", "Western Europe 2"), ("A/B", "Area slash"), ("A%2FB", "Area escaped slash"), ("A+B", "Area plus"),
            ("A B", "Area space"), ("A,B", "Area comma"), ("Zürich", "Zurich"),
        })
            Assert.Equal(name, records.Get(Territory, RecordKey.Of(key))!["name"]);
        Assert.Null(records.Get(Territory, RecordKey.Of("eu/west")));
        if (trailingSpacesCount) Assert.Null(records.Get(Territory, RecordKey.Of("EU/WEST ")));
        else Assert.Equal("Western Europe", records.Get(Territory, RecordKey.Of("EU/WEST "))!["name"]);
        Assert.Null(records.Get(Territory, RecordKey.Of("A%2fB")));

        Assert.Equal("Speedy Express", records.Get(Shipper, RecordKey.Of(Guid.Parse(S1)))!["name"]);
        Assert.Null(records.Get(Shipper, RecordKey.Of(Guid.NewGuid())));
        Assert.Equal("North Depot", records.Get(Depot, 1L)!["name"]);
        Assert.Null(records.Get(Depot, 99L));
        Assert.Equal(3, records.Get(Zone, RecordKey.Of("a/1"))!["capacity"]);
    }

    /// <summary>Exists: the live-row count by key for each key type.</summary>
    public void Exists_counts_by_key()
    {
        Assert.Equal(1, Count(QueryResolver.ExistsKey(Shipper, RecordKey.Of(Guid.Parse(S2)), db.Provider.Values)));
        Assert.Equal(0, Count(QueryResolver.ExistsKey(Shipper, RecordKey.Of(Guid.NewGuid()), db.Provider.Values)));
        Assert.Equal(1, Count(QueryResolver.ExistsKey(Territory, RecordKey.Of("A,B"), db.Provider.Values)));
        Assert.Equal(0, Count(QueryResolver.ExistsKey(Territory, RecordKey.Of("a,b"), db.Provider.Values)));
        Assert.Equal(1, Count(QueryResolver.ExistsKey(Depot, 2L, db.Provider.Values)));
        Assert.Equal(0, Count(QueryResolver.ExistsKey(Depot, 3L, db.Provider.Values)));
        Assert.Equal(1, Count(QueryResolver.Exists(Depot, 2L)));
    }

    /// <summary>"Sort by string key": byte order on both providers, <c>COLLATE "C"</c> on PostgreSQL.</summary>
    public void Sorting_by_the_string_key_is_byte_order()
    {
        Assert.Equal(["B", "a/1", "b", "Ä"], Ids(Zone, Page(Zone)));
        Assert.Equal(["Ä", "b", "a/1", "B"], Ids(Zone, Page(Zone, new ListRequest(Sort: "id", Dir: "desc"))));
        Assert.Equal(["B", "a/1"], Ids(Zone, Page(Zone, new ListRequest(Size: "2"))));
        Assert.Equal(["A B", "A%2FB", "A+B", "A,B", "A/B", "EU/WEST", "EU/WEST,2", "Zürich"], Ids(Territory, Page(Territory)));
    }

    /// <summary>Lookup: display order, and <c>q</c> equal to a key (uuid canonical, string exact).</summary>
    public void Lookup_orders_by_display_and_matches_a_key()
    {
        Assert.Equal($$$"""[{"id":"{{{S2}}}","display":"Federal Shipping"},{"id":"{{{S1}}}","display":"Speedy Express"},{"id":"{{{Upper}}}","display":"Upper Case Ltd"}]""",
            Items(records.Lookup(Shipper, null, null)));
        // q equal to the key text finds the record though its display text does not contain it.
        Assert.Equal($$$"""[{"id":"{{{S2}}}","display":"Federal Shipping"}]""", Items(records.Lookup(Shipper, S2, null)));
        Assert.Equal($$$"""[{"id":"{{{S1}}}","display":"Speedy Express"}]""", Items(records.Lookup(Shipper, "speedy", null)));
        Assert.Empty(records.Lookup(Shipper, S2.ToUpperInvariant(), null).Items);
        Assert.Equal("""[{"id":"A/B","display":"Area slash"}]""", Items(records.Lookup(Territory, "A/B", null)));
        Assert.Equal("""[{"id":"EU/WEST","display":"Western Europe"},{"id":"EU/WEST,2","display":"Western Europe 2"}]""",
            Items(records.Lookup(Territory, "western", null)));

        // The key is the display text (an entity without a name field).
        Assert.Equal("""[{"id":"B","display":"B"},{"id":"a/1","display":"a/1"},{"id":"b","display":"b"},{"id":"Ä","display":"Ä"}]""",
            Items(records.Lookup(Zone, null, null)));
        Assert.Equal("""[{"id":"a/1","display":"a/1"}]""", Items(records.Lookup(Zone, "a/1", null)));
        Assert.Equal("""[{"id":"B","display":"B"}]""", Items(records.Lookup(Zone, "B", null)));
        Assert.Empty(records.Lookup(Zone, "a", null).Items);
        Assert.Equal($$$"""[{"id":"{{{T1}}}","display":"{{{T1}}}"}]""", Items(records.Lookup(Tag, T1, null)));
        Assert.Empty(records.Lookup(Tag, "not-a-uuid", null).Items);
        Assert.Empty(records.Lookup(Tag, T1.ToUpperInvariant(), null).Items);
        Assert.Equal(2, records.Lookup(Tag, null, null).Total);
        Assert.Equal("""[{"id":1,"display":"North Depot"}]""", Items(records.Lookup(Depot, "north", null)));
    }

    /// <summary><c>p.</c> reference parameters and user filters on a uuid reference; a bad value gives the existing
    /// parameter error (a 400 in the API).</summary>
    public void Parameters_and_filters_take_a_uuid_reference()
    {
        var request = new ListRequest { Params = new Dictionary<string, IReadOnlyList<string>> { ["shipper"] = [S1] } };
        var result = records.Query(TerritoriesOf, request);
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}:{e.Code}")));
        Assert.Equal($$$"""[{"id":"EU/WEST","name":"Western Europe","shipper":{"id":"{{{S1}}}","display":"Speedy Express"}},{"id":"EU/WEST,2","name":"Western Europe 2","shipper":{"id":"{{{S1}}}","display":"Speedy Express"}}]""",
            Dump(result.Items.Select(RecordJson.ToJson).ToList()));

        foreach (var bad in new[] { "7", S1.ToUpperInvariant(), "not-a-uuid" })
        {
            var refused = records.Query(TerritoriesOf, new ListRequest { Params = new Dictionary<string, IReadOnlyList<string>> { ["shipper"] = [bad] } });
            var error = Assert.Single(refused.Errors);
            Assert.Equal(new FieldError("p.shipper", "paramInvalid", "Shipper needs the id of a shipper."), error);
            Assert.Empty(refused.Items);
        }

        var filtered = records.Query(AllTerritories, new ListRequest { Filters = [$"shipper:eq:{S2}"], AllowedFilters = ["shipper", "parent"] });
        Assert.True(filtered.IsValid, string.Join("; ", filtered.Errors.Select(e => $"{e.Field}:{e.Code}")));
        Assert.Equal(["Area slash"], filtered.Items.Select(r => (string)r["name"]!));

        var byParent = records.Query(AllTerritories, new ListRequest { Filters = ["parent:eq:EU/WEST"], AllowedFilters = ["shipper", "parent"] });
        Assert.Equal(["Western Europe 2"], byParent.Items.Select(r => (string)r["name"]!));

        var badFilter = records.Query(AllTerritories, new ListRequest { Filters = ["shipper:eq:5"], AllowedFilters = ["shipper"] });
        var filterError = Assert.Single(badFilter.Errors);
        Assert.Equal(("f", UserFilters.ValueCode), (filterError.Field, filterError.Code));
    }

    /// <summary>"Conditions": a row filter with a string value on a uuid or string reference narrows the list; the same
    /// value as a number is refused by <see cref="ConditionJson"/>.</summary>
    public void Row_filters_take_string_values_for_key_references()
    {
        var values = db.Provider.Values;
        var bySpeedy = QueryResolver.ListQuery(model, Territory, new ListRequest(Size: "100"), new CondCompare("shipper", CondOp.Eq, S1), values);
        Assert.True(bySpeedy.IsValid);
        Assert.Equal(2, Count(bySpeedy.Query!));
        var inEither = QueryResolver.ListQuery(model, Depot, new ListRequest(), new CondCompare("shipper", CondOp.In, new object[] { S2, Guid.Empty.ToString() }), values);
        Assert.Equal(1, Count(inEither.Query!));
        var byTerritory = QueryResolver.ListQuery(model, Depot, new ListRequest(), new CondCompare("territory", CondOp.Eq, "EU/WEST"), values);
        Assert.Equal(1, Count(byTerritory.Query!));
        var joined = QueryResolver.ListQuery(model, Depot, new ListRequest(), new CondCompare("territory.shipper.name", CondOp.StartsWith, "speedy"), values);
        Assert.Equal(1, Count(joined.Query!));
        var byKey = QueryResolver.ListQuery(model, Shipper, new ListRequest(), new CondCompare("id", CondOp.Eq, S2), values);
        Assert.Equal(1, Count(byKey.Query!));
        Assert.Equal(2, Count(QueryResolver.ListQuery(model, Shipper, new ListRequest(), new CondCompare("id", CondOp.Ne, S2), values).Query!));

        var parsed = ConditionJson.Parse($$$"""{"field":"shipper","op":"eq","value":"{{{S1}}}"}""", p => Territory.Field(p));
        Assert.True(parsed.Ok, string.Join("; ", parsed.Errors));
        Assert.Equal(2, Count(QueryResolver.ListQuery(model, Territory, new ListRequest(), parsed.Condition, values).Query!));
        Assert.False(ConditionJson.Parse("""{"field":"shipper","op":"eq","value":5}""", p => Territory.Field(p)).Ok);
        Assert.False(ConditionJson.Parse("""{"field":"territory","op":"eq","value":5}""", p => Depot.Field(p)).Ok);
    }

    /// <summary>Matching (approval and command conditions) and unique-count pre-checks by key.</summary>
    public void Matching_and_unique_checks_bind_keys()
    {
        var values = db.Provider.Values;
        var matching = QueryResolver.MatchingKeys(model, Shipper, [RecordKey.Of(Guid.Parse(S1)), RecordKey.Of(Guid.Parse(S2))],
            new CondCompare("name", CondOp.StartsWith, "fed"), values);
        Assert.Equal(1, Count(matching));
        Assert.Equal(1, Count(QueryResolver.MatchingKeys(model, Territory, [RecordKey.Of("A,B"), RecordKey.Of("zzz")], null, values)));
        Assert.Equal(1, Count(QueryResolver.UniqueCountKey(Territory, Territory.Field("name")!, "Area comma", null, values)));
        Assert.Equal(0, Count(QueryResolver.UniqueCountKey(Territory, Territory.Field("name")!, "Area comma", RecordKey.Of("A,B"), values)));
    }

    /// <summary>"Snapshots and referenced-by": the snapshot read by uuid target key, and the referenced-by counts for a
    /// uuid and a string target (a self reference does not count itself).</summary>
    public void Snapshots_and_referenced_by_read_keys()
    {
        var reader = new SnapshotReader(db.Provider, model);
        using (var connection = db.Open())
        using (var tx = connection.BeginTransaction())
        {
            var read = reader.Read(connection, tx, Depot, Depot.Field("shipper")!, [RecordKey.Of(Guid.Parse(S1)), RecordKey.Of(Guid.Parse(S2)), RecordKey.Of(Guid.NewGuid())]);
            Assert.Equal([RecordKey.Of(Guid.Parse(S1)), RecordKey.Of(Guid.Parse(S2))], read.Keys.Order(Comparer<RecordKey>.Create((a, b) => string.CompareOrdinal(a.Text, b.Text))));
            Assert.Equal("Speedy Express", read[RecordKey.Of(Guid.Parse(S1))]["shipperName"]);
            Assert.Equal("Federal Shipping", read[RecordKey.Of(Guid.Parse(S2))]["shipperName"]);
        }

        var values = db.Provider.Values;
        Assert.Equal(1, Count(QueryResolver.ReferencedByKey(Depot, Depot.Field("shipper")!, RecordKey.Of(Guid.Parse(S1)), values)));
        Assert.Equal(2, Count(QueryResolver.ReferencedByKey(Territory, Territory.Field("shipper")!, RecordKey.Of(Guid.Parse(S1)), values)));
        Assert.Equal(0, Count(QueryResolver.ReferencedByKey(Territory, Territory.Field("shipper")!, RecordKey.Of(Guid.NewGuid()), values)));
        Assert.Equal(1, Count(QueryResolver.ReferencedByKey(Depot, Depot.Field("territory")!, RecordKey.Of("EU/WEST"), values)));
        Assert.Equal(1, Count(QueryResolver.ReferencedByKey(Territory, Territory.Field("parent")!, RecordKey.Of("EU/WEST"), values)));
        Assert.Equal(0, Count(QueryResolver.ReferencedByKey(Territory, Territory.Field("parent")!, RecordKey.Of("EU/WEST,2"), values)));
    }
}
