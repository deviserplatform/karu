using System.Data.Common;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>
/// add-record-keys 12.1 and 12.2: aggregates and collection actions whose root or children have uuid, string or integer keys, on
/// one provider. One copy, linked into the SQLite and PostgreSQL test projects; both assert the same literal results. The model
/// is built in code and its tables are created with the group 5 DDL. Roots: <c>Vault</c> (uuid key, int children <c>Slot</c>),
/// <c>Binder</c> (int key, uuid children <c>Sheet</c>), <c>Shelf</c> (assigned string key, int children <c>Book</c> keyed by
/// <c>code</c>, edited by the collection commands <c>AddBook</c>, <c>AddBookOnce</c>, <c>ChangeBook</c>, <c>RemoveBook</c>). Each
/// collection is read-only while its root is <c>Sealed</c> or <c>Closed</c>. The audit model (<c>audit: true</c>) holds an integer
/// <c>Cart</c> with <c>Line</c> children keyed by <c>sku</c> and the runtime platform context, so the audit trail is on.
/// </summary>
internal sealed class RecordKeyAggregateScenarios : IApproverDirectory
{
    /// <param name="Provider">The provider the tables are created on.</param>
    /// <param name="Open">Opens a connection to the database that holds them.</param>
    public sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    const string U1 = "0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d";
    const string RootUuid = "5d2c9a7e-3b41-4f08-8a6d-1c9e7b0a2f34";
    static readonly Regex UuidText = new("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$");

    // ---- model ---------------------------------------------------------------------------------------------------

    static Label L(string entity, string name) => Label.ForField("inv", entity, name);

    static ReferenceTarget To(string entity, KeyType key, int? keyMax = null) =>
        new("Inv." + entity, Naming.Table("inv", entity), KeyType: key, KeyMaxLength: keyMax);

    static KeyDef DeclaredKey(FieldDef id, KeyType type, bool assigned, KeyGeneration generation, int? max) =>
        new([id], KeySource.Declared, type, assigned, generation, max);

    static FieldDef Name(string entity) => new("name", FieldType.String, "name", L(entity, "name"), required: true, max: 50);

    static FieldDef Status(string entity, string closed) =>
        new("status", FieldType.Enum, "status", L(entity, "status"), required: true, enumValues: ["Open", closed], defaultValue: "Open");

    static ChildCollectionDef Collection(string name, string child, string root, string closed, string? key = null) =>
        new(name, "Inv." + child, new Label($"inv.{root}.{name}", char.ToUpperInvariant(name[0]) + name[1..]),
            new CondCompare("status", CondOp.Eq, closed), Key: key);

    static readonly FieldDef VaultId = FieldDef.ForDeclaredId(KeyType.Uuid, false, null);

    static readonly EntityDef Vault = new("inv", "Vault", [Name("Vault"), Status("Vault", "Sealed")], isAggregate: true,
        children: [Collection("slots", "Slot", "Vault", "Sealed")], key: DeclaredKey(VaultId, KeyType.Uuid, false, KeyGeneration.Default, null));

    static readonly EntityDef Slot = new("inv", "Slot",
        [new("label", FieldType.String, "label", L("Slot", "label"), required: true, max: 30),
         new("qty", FieldType.Int, "qty", L("Slot", "qty"), required: true, min: 0, max: 1000)],
        owner: new OwnerDef("Inv.Vault", "slots"), ownerField: FieldDef.ForOwner("inv", "Slot", "Vault", To("Vault", KeyType.Uuid)));

    static readonly EntityDef Binder = new("inv", "Binder", [Name("Binder"), Status("Binder", "Sealed")], isAggregate: true,
        children: [Collection("sheets", "Sheet", "Binder", "Sealed")]);

    static readonly FieldDef SheetId = FieldDef.ForDeclaredId(KeyType.Uuid, false, null);

    static readonly EntityDef Sheet = new("inv", "Sheet", [new("title", FieldType.String, "title", L("Sheet", "title"), required: true, max: 30)],
        owner: new OwnerDef("Inv.Binder", "sheets"), ownerField: FieldDef.ForOwner("inv", "Sheet", "Binder", To("Binder", KeyType.Int)),
        key: DeclaredKey(SheetId, KeyType.Uuid, false, KeyGeneration.Default, null));

    static readonly FieldDef ShelfId = FieldDef.ForDeclaredId(KeyType.String, true, 40);

    static readonly EntityDef Shelf = new("inv", "Shelf", [Name("Shelf"), Status("Shelf", "Closed")], isAggregate: true,
        children: [Collection("books", "Book", "Shelf", "Closed", key: "code")], key: DeclaredKey(ShelfId, KeyType.String, true, KeyGeneration.None, 40));

    static readonly FieldDef BookCode = new("code", FieldType.String, "code", L("Book", "code"), required: true, max: 20);
    static readonly FieldDef BookQty = new("qty", FieldType.Int, "qty", L("Book", "qty"), required: true, min: 1, max: 100000);

    static readonly EntityDef Book = new("inv", "Book", [BookCode, BookQty],
        owner: new OwnerDef("Inv.Shelf", "books"), ownerField: FieldDef.ForOwner("inv", "Book", "Shelf", To("Shelf", KeyType.String, 40)));

    static CommandDef BookCommand(string name, CollectionAction action, bool merge)
    {
        var fields = action == CollectionAction.Remove ? Array.Empty<string>() : ["qty"];
        var def = new CollectionActionDef("books", action, "code", fields, merge ? ["qty"] : []);
        IReadOnlyList<FieldDef> input = action switch
        {
            CollectionAction.Remove => [BookCode],
            CollectionAction.Add => [BookCode, BookQty],
            _ => [BookCode, BookQty, new("newCode", FieldType.String, "new_code", new Label($"inv.commands.{name}.newCode", "New code"), max: 20)],
        };
        return new(name, "inv", "Inv.Shelf", CommandKind.Custom, null, null, input, [], [], collection: def);
    }

    static readonly CommandDef AddBook = BookCommand("AddBook", CollectionAction.Add, merge: true);
    static readonly CommandDef AddBookOnce = BookCommand("AddBookOnce", CollectionAction.Add, merge: false);
    static readonly CommandDef ChangeBook = BookCommand("ChangeBook", CollectionAction.Change, merge: true);
    static readonly CommandDef RemoveBook = BookCommand("RemoveBook", CollectionAction.Remove, merge: false);

    static readonly AppModel Model = new("inv", "Inv",
        [new FeatureDef("inv", "Inv", [Vault, Slot, Binder, Sheet, Shelf, Book], []) { Commands = [AddBook, AddBookOnce, ChangeBook, RemoveBook] }],
        [new DataSourceDef("default", "sqlite", null)]);

    static readonly EntityDef Cart = new("inv", "Cart", [Name("Cart")], isAggregate: true,
        children: [new ChildCollectionDef("lines", "Inv.Line", new Label("inv.Cart.lines", "Lines"), Key: "sku")]);

    static readonly FieldDef LineSku = new("sku", FieldType.String, "sku", L("Line", "sku"), required: true, max: 20);
    static readonly FieldDef LineQty = new("qty", FieldType.Int, "qty", L("Line", "qty"), required: true, min: 1, max: 1000);

    static readonly EntityDef Line = new("inv", "Line", [LineSku, LineQty],
        owner: new OwnerDef("Inv.Cart", "lines"), ownerField: FieldDef.ForOwner("inv", "Line", "Cart", To("Cart", KeyType.Int)));

    static CommandDef LineCommand(string name, CollectionAction action)
    {
        var def = new CollectionActionDef("lines", action, "sku", action == CollectionAction.Remove ? [] : ["qty"], action == CollectionAction.Add ? ["qty"] : []);
        IReadOnlyList<FieldDef> input = action == CollectionAction.Remove ? [LineSku] : [LineSku, LineQty];
        return new(name, "inv", "Inv.Cart", CommandKind.Custom, null, null, input, [], [], collection: def);
    }

    static readonly CommandDef AddLine = LineCommand("AddLine", CollectionAction.Add);
    static readonly CommandDef RemoveLine = LineCommand("RemoveLine", CollectionAction.Remove);

    // An assigned string root with int children keyed by sku and an add command, for the audit of a string-keyed record.
    static readonly FieldDef CrateId = FieldDef.ForDeclaredId(KeyType.String, true, 40);

    static readonly EntityDef Crate = new("inv", "Crate", [Name("Crate")], isAggregate: true,
        children: [new ChildCollectionDef("items", "Inv.Item", new Label("inv.Crate.items", "Items"), Key: "sku")],
        key: DeclaredKey(CrateId, KeyType.String, true, KeyGeneration.None, 40));

    static readonly FieldDef ItemSku = new("sku", FieldType.String, "sku", L("Item", "sku"), required: true, max: 20);
    static readonly FieldDef ItemQty = new("qty", FieldType.Int, "qty", L("Item", "qty"), required: true, min: 1, max: 1000);

    static readonly EntityDef Item = new("inv", "Item", [ItemSku, ItemQty],
        owner: new OwnerDef("Inv.Crate", "items"), ownerField: FieldDef.ForOwner("inv", "Item", "Crate", To("Crate", KeyType.String, 40)));

    static readonly CommandDef AddItem = new("AddItem", "inv", "Inv.Crate", CommandKind.Custom, null, null, [ItemSku, ItemQty], [], [],
        collection: new CollectionActionDef("items", CollectionAction.Add, "sku", ["qty"], ["qty"]));

    static readonly AppModel AuditModel = new("inv", "Inv",
        [new FeatureDef("inv", "Inv", [Cart, Line, Crate, Item], []) { Commands = [AddLine, RemoveLine, AddItem] }], [new DataSourceDef("default", "sqlite", null)]);

    // ---- fixture ---------------------------------------------------------------------------------------------------

    readonly Db db;
    readonly AppModel model;
    readonly RecordService records;
    readonly SavePipeline pipeline;
    readonly CommandService? commands;
    readonly Caller ann = new("ann", new HashSet<string>()) { Subject = "dev:ann" };

    public RecordKeyAggregateScenarios(Db db, bool audit = false)
    {
        this.db = db;
        model = audit ? AuditModel : Model;
        db.Provider.RegisterTypeHandlers();
        using (var c = db.Open())
            foreach (var entity in model.Features.SelectMany(f => f.Entities))
                c.Execute(string.Join("\n", SchemaOperation.ForNewEntity(entity).Select(db.Provider.Ddl.Render)));
        if (audit)
        {
            new PlatformMigrationRunner(db.Provider.PlatformMigrations).Initialize((c, t) => new PlatformRegistrySynchronizer(db.Provider).Synchronize(model, c, t));
            var users = new PlatformUserStore(db.Provider);
            users.Upsert("dev:ann", "ann", null);
            var runtime = new ApprovalRuntimeContext(users, this, "aggregate-commit", name => "dev:" + name);
            records = new RecordService(db.Provider, model, null, runtime);
            commands = new CommandService(db.Provider, model, approvals: runtime);
        }
        else records = new RecordService(db.Provider, model);
        pipeline = new SavePipeline(db.Provider, model);
    }

    public ApproverIdentity? Find(string subject) => subject == "dev:ann" ? new(subject, subject, []) : null;
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => [];
    public bool HasRole(string subject, string role) => false;

    // ---- helpers ---------------------------------------------------------------------------------------------------

    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    static string Errs(IReadOnlyList<FieldError> errors) => string.Join(" | ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    RecordKey Created(EntityDef entity, object body)
    {
        var created = records.Create(entity, Json(body));
        Assert.True(created.IsValid, Errs(created.Errors));
        return KeyValues.KeyOf(entity.Key, created.Record![entity.Id.Name]!);
    }

    /// <summary>An update is a full replace of the root's own fields: the fields the body leaves out keep their stored value.</summary>
    UpdateResult Update(EntityDef entity, RecordKey key, object body)
    {
        var stored = records.Get(entity, key);
        var values = JsonSerializer.SerializeToElement(body).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
        foreach (var name in new[] { "name", "status" })
            if (stored is not null && !values.ContainsKey(name)) values[name] = stored[name];
        return records.Update(entity, key, Json(values));
    }

    /// <summary>The live children of an owner as "id|column|column" in the order of <paramref name="order"/> (a column name).</summary>
    List<string> Live(EntityDef child, RecordKey owner, string order, params string[] columns) => Rows(child, owner, order, columns, deleted: false);

    /// <summary>The soft-deleted children of an owner, as <see cref="Live"/>.</summary>
    List<string> Gone(EntityDef child, RecordKey owner, string order, params string[] columns) => Rows(child, owner, order, columns, deleted: true);

    List<string> Rows(EntityDef child, RecordKey owner, string order, string[] columns, bool deleted)
    {
        static string AsText(string column, KeyType? type) => type == KeyType.Uuid ? Dialect.UuidText(column) : $"CAST({column} AS text)";
        var cells = string.Join(" || '|' || ", new[] { AsText("\"id\"", child.Id.KeyType) }.Concat(columns.Select(c => AsText($"\"{c}\"", null))));
        using var c = db.Open();
        return c.Query<string>($"SELECT {cells} FROM \"{child.Table}\" WHERE {AsText($"\"{child.OwnerField!.Column}\"", child.OwnerField.Target?.KeyType)} = @owner " +
            $"AND \"deleted_at\" IS {(deleted ? "NOT " : "")}NULL ORDER BY \"{order}\"", new { owner = owner.Text }).ToList();
    }

    static string IdOf(string row) => row.Split('|')[0];

    // ---- 12.1 a uuid-keyed root with int children ------------------------------------------------------------------------

    /// <summary>"Create with children", "update (keep, change, remove items by key)", "delete with cascade" on a uuid root whose
    /// children have integer ids: items are kept and changed by their integer id, an omitted item is soft-deleted, a new item gets
    /// the next id, and a root delete takes the live children with it.</summary>
    public void A_uuid_root_with_int_children_is_created_updated_and_deleted()
    {
        var vault = Created(Vault, new { name = "V1", slots = new[] { new { label = "a", qty = 1 }, new { label = "b", qty = 2 } } });
        Assert.Matches(UuidText, vault.Text);
        Assert.Equal(["1|a|1", "2|b|2"], Live(Slot, vault, "id", "label", "qty"));
        using (var c = db.Open())
            Assert.Equal(2, c.ExecuteScalar<long>($"SELECT COUNT(*) FROM \"inv_slot\" WHERE {Dialect.UuidText("\"vault_id\"")} = @k", new { k = vault.Text }));

        // keep 1 with a changed value, omit 2, add one
        var updated = Update(Vault, vault, new { name = "V1", slots = new object[] { new { id = 1, label = "a", qty = 5 }, new { label = "c", qty = 3 } } });
        Assert.True(updated.IsValid, Errs(updated.Errors));
        Assert.Equal(["1|a|5", "3|c|3"], Live(Slot, vault, "id", "label", "qty"));
        Assert.Equal(["2|b|2"], Gone(Slot, vault, "id", "label", "qty"));

        // an update without the collection leaves the children alone
        Assert.True(Update(Vault, vault, new { name = "V2" }).IsValid);
        Assert.Equal(["1|a|5", "3|c|3"], Live(Slot, vault, "id", "label", "qty"));

        // an empty array removes them all
        Assert.True(Update(Vault, vault, new { slots = Array.Empty<object>() }).IsValid);
        Assert.Empty(Live(Slot, vault, "id", "label", "qty"));
        Assert.Equal(3, Gone(Slot, vault, "id", "label", "qty").Count);
    }

    /// <summary>A root delete soft-deletes the live children of a uuid root with the root's own deleted time.</summary>
    public void Deleting_a_uuid_root_cascades_to_its_children()
    {
        var vault = Created(Vault, new { name = "V1", slots = new[] { new { label = "a", qty = 1 }, new { label = "b", qty = 2 } } });
        var other = Created(Vault, new { name = "V2", slots = new[] { new { label = "x", qty = 9 } } });
        Assert.True(Update(Vault, vault, new { slots = new object[] { new { id = 1, label = "a", qty = 1 } } }).IsValid); // 2 is gone before

        Assert.True(records.Delete(Vault, vault).IsDeleted);

        Assert.Null(records.Get(Vault, vault));
        Assert.Empty(Live(Slot, vault, "id", "label"));
        Assert.Equal(["1|a", "2|b"], Gone(Slot, vault, "id", "label"));
        Assert.Equal(["3|x"], Live(Slot, other, "id", "label"));
        Assert.Equal(DeleteStatus.Missing, records.Delete(Vault, vault).Status);
    }

    /// <summary>An item id is read by the child's key type: on integer children a string, a uuid, zero or a fraction is 422 type;
    /// a whole number that is not one of the root's live items is notFound; one id twice is duplicateChild.</summary>
    public void Item_ids_of_the_wrong_kind_on_int_children_are_type_errors()
    {
        var vault = Created(Vault, new { name = "V1", slots = new[] { new { label = "a", qty = 1 } } });
        var other = Created(Vault, new { name = "V2", slots = new[] { new { label = "x", qty = 9 } } });
        const string wrong = "slots[0].id:type:Id must be the id of a record (a whole number).";

        foreach (object id in new object[] { "1", U1, 0, -1, 1.5 })
        {
            var result = Update(Vault, vault, new { slots = new[] { new { id, label = "a", qty = 1 } } });
            Assert.Equal(wrong, Errs(result.Errors));
        }
        Assert.Equal("slots[0].id:notFound:Slot 2 is not one of this Vault's Slots.",
            Errs(Update(Vault, vault, new { slots = new[] { new { id = 2, label = "a", qty = 1 } } }).Errors)); // 2 is the other root's
        Assert.Equal("slots[1].id:duplicateChild:Slot 1 is listed twice.",
            Errs(Update(Vault, vault, new { slots = new[] { new { id = 1, label = "a", qty = 1 }, new { id = 1, label = "a", qty = 2 } } }).Errors));
        Assert.Equal(["1|a|1"], Live(Slot, vault, "id", "label", "qty"));
        Assert.Equal(["2|x|9"], Live(Slot, other, "id", "label", "qty"));

        // a null id on update is a new item, as on integer roots
        Assert.True(Update(Vault, vault, new { slots = new object[] { new { id = 1, label = "a", qty = 1 }, new { id = (object?)null, label = "n", qty = 2 } } }).IsValid);
        Assert.Equal(["1|a|1", "3|n|2"], Live(Slot, vault, "id", "label", "qty"));
    }

    // ---- 12.1 an int root with uuid children ------------------------------------------------------------------------------

    /// <summary>An int root whose children have generated uuid ids: the items are kept and changed by their uuid, an omitted item
    /// is soft-deleted, a new item gets a generated lowercase uuid, and a root delete takes the live children with it.</summary>
    public void An_int_root_with_uuid_children_is_created_updated_and_deleted()
    {
        var binder = Created(Binder, new { name = "B1", sheets = new[] { new { title = "x" }, new { title = "y" } } });
        Assert.Equal("1", binder.Text);
        var rows = Live(Sheet, binder, "title", "title");
        Assert.Equal(["x", "y"], rows.Select(r => r.Split('|')[1]));
        var (x, y) = (IdOf(rows[0]), IdOf(rows[1]));
        Assert.Matches(UuidText, x);
        Assert.Matches(UuidText, y);
        Assert.NotEqual(x, y);

        // keep x with a changed title, omit y, add z
        var updated = Update(Binder, binder, new { sheets = new object[] { new { id = x, title = "x2" }, new { title = "z" } } });
        Assert.True(updated.IsValid, Errs(updated.Errors));
        var live = Live(Sheet, binder, "title", "title");
        Assert.Equal([$"{x}|x2", live[1]], live);
        Assert.Equal("z", live[1].Split('|')[1]);
        var z = IdOf(live[1]);
        Assert.Matches(UuidText, z);
        Assert.DoesNotContain(z, new[] { x, y });
        Assert.Equal([$"{y}|y"], Gone(Sheet, binder, "title", "title"));

        // the children come back with their uuid as text
        var children = Assert.IsType<ChildRecords>(records.Get(Binder, binder)!["sheets"]);
        Assert.Equal(new[] { x, z }.Order(), children.Items.Select(i => (string)i[Sheet.Id.Name]!).Order());

        Assert.True(records.Delete(Binder, binder).IsDeleted);
        Assert.Empty(Live(Sheet, binder, "title", "title"));
        Assert.Equal(3, Gone(Sheet, binder, "title", "title").Count);
    }

    /// <summary>An item id on uuid children is a lowercase uuid as text: a number, text that is no uuid and an uppercase uuid are
    /// 422 type; a canonical uuid that is not one of the root's live items (another root's, a removed one) is notFound; one id
    /// twice is duplicateChild.</summary>
    public void Item_ids_of_the_wrong_kind_on_uuid_children_are_type_errors()
    {
        var binder = Created(Binder, new { name = "B1", sheets = new[] { new { title = "x" }, new { title = "y" } } });
        var other = Created(Binder, new { name = "B2", sheets = new[] { new { title = "o" } } });
        var rows = Live(Sheet, binder, "title", "title");
        var (x, y) = (IdOf(rows[0]), IdOf(rows[1]));
        var foreign = IdOf(Live(Sheet, other, "title", "title")[0]);
        const string wrong = "sheets[0].id:type:Id must be the id of a record (a lowercase uuid as text).";

        foreach (object id in new object[] { 1, "1", "not-a-uuid", x.ToUpperInvariant(), x.Replace("-", "") })
            Assert.Equal(wrong, Errs(Update(Binder, binder, new { sheets = new[] { new { id, title = "x" } } }).Errors));

        Assert.Equal($"sheets[0].id:notFound:Sheet {foreign} is not one of this Binder's Sheets.",
            Errs(Update(Binder, binder, new { sheets = new[] { new { id = foreign, title = "x" } } }).Errors));
        Assert.Equal($"sheets[0].id:notFound:Sheet {U1} is not one of this Binder's Sheets.",
            Errs(Update(Binder, binder, new { sheets = new[] { new { id = U1, title = "x" } } }).Errors));
        Assert.Equal($"sheets[1].id:duplicateChild:Sheet {x} is listed twice.",
            Errs(Update(Binder, binder, new { sheets = new[] { new { id = x, title = "x" }, new { id = x, title = "x2" } } }).Errors));

        // an omitted item is gone: its id is not one of the live items any more
        Assert.True(Update(Binder, binder, new { sheets = new[] { new { id = x, title = "x" } } }).IsValid);
        Assert.Equal($"sheets[0].id:notFound:Sheet {y} is not one of this Binder's Sheets.",
            Errs(Update(Binder, binder, new { sheets = new[] { new { id = y, title = "y" } } }).Errors));
        Assert.Equal([$"{x}|x"], Live(Sheet, binder, "title", "title"));
        Assert.Equal(["o"], Live(Sheet, other, "title", "title").Select(r => r.Split('|')[1]));
    }

    /// <summary>A uuid-keyed child on a create: a send of its <c>id</c> is readOnly (a create has no stored items).</summary>
    public void A_create_refuses_an_item_id()
    {
        var created = records.Create(Binder, Json(new { name = "B1", sheets = new[] { new { id = U1, title = "x" } } }));
        Assert.Equal("sheets[0].id:readOnly:Id is generated and cannot be set.", Errs(created.Errors));
        var vault = records.Create(Vault, Json(new { name = "V1", slots = new[] { new { id = 1, label = "a", qty = 1 } } }));
        Assert.Equal("slots[0].id:readOnly:Id is generated and cannot be set.", Errs(vault.Errors));
    }

    // ---- 12.1 read-only collections --------------------------------------------------------------------------------------

    /// <summary>While <c>status</c> is Sealed the <c>slots</c> of a uuid root, and the <c>sheets</c> of an int root with uuid
    /// children, refuse a changed array with notAvailable at the collection; the array as stored (the same ids and values) and a
    /// request without the collection pass; open again, the change is written.</summary>
    public void A_read_only_collection_refuses_a_change_on_uuid_roots_and_uuid_children()
    {
        var vault = Created(Vault, new { name = "V1", slots = new[] { new { label = "a", qty = 1 } } });
        Assert.True(Update(Vault, vault, new { status = "Sealed" }).IsValid);
        var stored = new object[] { new { id = 1, label = "a", qty = 1 } };

        Assert.True(Update(Vault, vault, new { slots = stored }).IsValid);
        Assert.True(Update(Vault, vault, new { name = "V1b" }).IsValid);
        foreach (var changed in new object[]
        {
            new object[] { new { id = 1, label = "a", qty = 2 } },
            new object[] { new { id = 1, label = "a", qty = 1 }, new { label = "n", qty = 1 } },
            Array.Empty<object>(),
        })
        {
            var refused = Update(Vault, vault, new { slots = changed });
            Assert.True(refused.NotAvailable);
            Assert.Equal("slots:notAvailable:Slots of Vault V1b cannot be changed now.", Errs(refused.Errors));
        }
        Assert.Equal(["1|a|1"], Live(Slot, vault, "id", "label", "qty"));
        // the condition holds on the stored root: opening and changing in one request is still refused
        Assert.True(Update(Vault, vault, new { status = "Open", slots = new[] { new { id = 1, label = "a", qty = 2 } } }).NotAvailable);
        Assert.True(Update(Vault, vault, new { status = "Open" }).IsValid);
        Assert.True(Update(Vault, vault, new { slots = new[] { new { id = 1, label = "a", qty = 2 } } }).IsValid);
        Assert.Equal(["1|a|2"], Live(Slot, vault, "id", "label", "qty"));

        var binder = Created(Binder, new { name = "B1", sheets = new[] { new { title = "x" } } });
        var x = IdOf(Live(Sheet, binder, "title", "title")[0]);
        Assert.True(Update(Binder, binder, new { status = "Sealed" }).IsValid);
        Assert.True(Update(Binder, binder, new { sheets = new[] { new { id = x, title = "x" } } }).IsValid);
        var sealedUpdate = Update(Binder, binder, new { sheets = new[] { new { id = x, title = "changed" } } });
        Assert.True(sealedUpdate.NotAvailable);
        Assert.Equal("sheets:notAvailable:Sheets of Binder B1 cannot be changed now.", Errs(sealedUpdate.Errors));
        Assert.True(Update(Binder, binder, new { sheets = new[] { new { title = "added" } } }).NotAvailable);
        Assert.Equal([$"{x}|x"], Live(Sheet, binder, "title", "title"));
    }

    // ---- 12.2 collection actions on a string-keyed root --------------------------------------------------------------------

    CommandResult RunOn(CommandDef command, RecordKey key, object input) =>
        RootSave.Execute(db.Provider, pipeline, null, ann, scope => pipeline.Run(scope, command, key, Json(input)),
            (_, outcome) => outcome.IsOk
                ? new CommandResult(CommandStatus.Ok, null, [])
                : new CommandResult(outcome.Status switch
                {
                    WriteStatus.NotFound => CommandStatus.NotFound,
                    WriteStatus.NotAvailable => CommandStatus.NotAvailable,
                    _ => CommandStatus.Invalid,
                }, null, outcome.Errors));

    /// <summary>Add, merge, change, swap and remove on the <c>books</c> of a string-keyed root (audit off): the lines are found and
    /// written under the root's text key, a merge keeps the item's id and a swap soft-deletes the old item.</summary>
    public void Collection_actions_run_on_a_string_keyed_root()
    {
        var shelf = Created(Shelf, new { id = "EU/WEST", name = "Western", books = new[] { new { code = "B1", qty = 2 } } });
        Assert.Equal("EU/WEST", shelf.Text);
        Assert.Equal(["1|B1|2"], Live(Book, shelf, "id", "code", "qty"));

        Assert.True(RunOn(AddBook, shelf, new { code = "B2", qty = 1 }).IsOk);
        Assert.Equal(["1|B1|2", "2|B2|1"], Live(Book, shelf, "id", "code", "qty"));

        Assert.True(RunOn(AddBook, shelf, new { code = "B1", qty = 3 }).IsOk); // merged into the item, which keeps its id
        Assert.Equal(["1|B1|5", "2|B2|1"], Live(Book, shelf, "id", "code", "qty"));

        Assert.True(RunOn(ChangeBook, shelf, new { code = "B2", qty = 7 }).IsOk);
        Assert.Equal(["1|B1|5", "2|B2|7"], Live(Book, shelf, "id", "code", "qty"));

        var swapped = RunOn(ChangeBook, shelf, new { code = "B2", qty = 4, newCode = "B3" }); // not there: a new item, the old one goes
        Assert.True(swapped.IsOk, Errs(swapped.Errors));
        Assert.Equal(["1|B1|5", "3|B3|4"], Live(Book, shelf, "id", "code", "qty"));
        Assert.Equal(["2|B2|7"], Gone(Book, shelf, "id", "code", "qty"));

        var merged = RunOn(ChangeBook, shelf, new { code = "B3", qty = 1, newCode = "B1" }); // there: summed into it
        Assert.True(merged.IsOk, Errs(merged.Errors));
        Assert.Equal(["1|B1|6"], Live(Book, shelf, "id", "code", "qty"));

        Assert.True(RunOn(RemoveBook, shelf, new { code = "B1" }).IsOk);
        Assert.Empty(Live(Book, shelf, "id", "code", "qty"));
        Assert.Equal(3, Gone(Book, shelf, "id", "code", "qty").Count);
    }

    /// <summary>The refusals of a collection action on a string-keyed root: duplicateKey without merge, notFound for a change or
    /// remove of a missing key, the checks of the item, and a closed root answers notAvailable before any of them.</summary>
    public void Collection_action_refusals_on_a_string_keyed_root()
    {
        var shelf = Created(Shelf, new { id = "EU/WEST", name = "Western", books = new[] { new { code = "B1", qty = 2 } } });
        var before = Live(Book, shelf, "id", "code", "qty");

        var duplicate = RunOn(AddBookOnce, shelf, new { code = "B1", qty = 1 });
        Assert.Equal(CommandStatus.Invalid, duplicate.Status);
        Assert.Equal("code:duplicateKey:Code B1 is already in Books.", Errs(duplicate.Errors));

        var missing = RunOn(RemoveBook, shelf, new { code = "B9" });
        Assert.Equal("code:notFound:Books has no Book with Code B9.", Errs(missing.Errors));
        Assert.Equal(CommandStatus.Invalid, RunOn(ChangeBook, shelf, new { code = "B9", qty = 1 }).Status);

        var over = RunOn(AddBook, shelf, new { code = "B1", qty = 100000 });
        Assert.Equal("qty:max:Qty must be at most 100000.", Errs(over.Errors));
        Assert.Equal(before, Live(Book, shelf, "id", "code", "qty"));

        Assert.True(Update(Shelf, shelf, new { status = "Closed" }).IsValid);
        var closed = RunOn(AddBook, shelf, new { code = "B2", qty = 1 });
        Assert.Equal(CommandStatus.NotAvailable, closed.Status);
        Assert.Equal("books:notAvailable:Books of Shelf Western cannot be changed now.", Errs(closed.Errors));
        Assert.Equal(before, Live(Book, shelf, "id", "code", "qty"));

        Assert.Equal(CommandStatus.NotFound, RunOn(AddBook, RecordKey.Of("EU/NONE"), new { code = "B2", qty = 1 }).Status);
    }

    /// <summary>A string key that looks like a uuid arrives from the wire typed as a uuid: the command still finds the root by
    /// its text and writes the children under it (the LANDMINE of the record-keys contract).</summary>
    public void A_string_root_whose_key_looks_like_a_uuid_runs_collection_actions()
    {
        var shelf = Created(Shelf, new { id = RootUuid, name = "Looks like a uuid", books = new[] { new { code = "B1", qty = 2 } } });
        Assert.Equal(RootUuid, shelf.Text);
        var wire = RecordKey.Of(Guid.Parse(RootUuid));

        Assert.True(RunOn(AddBook, wire, new { code = "B2", qty = 1 }).IsOk);
        Assert.True(RunOn(AddBook, wire, new { code = "B1", qty = 1 }).IsOk);

        Assert.Equal(["1|B1|3", "2|B2|1"], Live(Book, shelf, "id", "code", "qty"));
        Assert.True(RunOn(RemoveBook, wire, new { code = "B2" }).IsOk);
        Assert.Equal(["1|B1|3"], Live(Book, shelf, "id", "code", "qty"));
    }

    /// <summary>A string-keyed root is updated with its children by integer item ids, and a delete cascades.</summary>
    public void A_string_root_updates_and_deletes_with_children()
    {
        var shelf = Created(Shelf, new { id = "EU/WEST", name = "Western", books = new[] { new { code = "B1", qty = 2 }, new { code = "B2", qty = 3 } } });

        var updated = Update(Shelf, shelf, new { books = new object[] { new { id = 2, code = "B2", qty = 9 }, new { code = "B4", qty = 1 } } });
        Assert.True(updated.IsValid, Errs(updated.Errors));
        Assert.Equal(["2|B2|9", "3|B4|1"], Live(Book, shelf, "id", "code", "qty"));
        Assert.Equal(["1|B1|2"], Gone(Book, shelf, "id", "code", "qty"));
        var duplicateKey = Update(Shelf, shelf, new { books = new[] { new { code = "B7", qty = 1 }, new { code = "B7", qty = 2 } } });
        Assert.Equal("books[1].code:duplicateKey:Code B7 is listed twice in Books; books[0] has it already.", Errs(duplicateKey.Errors));

        Assert.True(records.Delete(Shelf, shelf).IsDeleted);
        Assert.Empty(Live(Book, shelf, "id", "code", "qty"));
        Assert.Equal(3, Gone(Book, shelf, "id", "code", "qty").Count);
    }

    // ---- 12.2 audit entries hold the canonical keys ------------------------------------------------------------------------

    /// <summary>The audit entries after <paramref name="after"/> as "Entity#key Action Command", oldest first; the key is the
    /// stored <c>record_key</c> text.</summary>
    List<string> Audit(long after = 0)
    {
        using var c = db.Open();
        return c.Query("SELECT CAST(e.record_key AS text) AS k, e.action, e.command_name, t.qualified_name FROM karu_audit_entry e " +
                $"JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE e.id > {after} ORDER BY e.id")
            .Select(r => $"{r.qualified_name}#{r.k} {r.action} {r.command_name ?? "-"}").ToList();
    }

    long LastAudit()
    {
        using var c = db.Open();
        return c.ExecuteScalar<long?>("SELECT MAX(id) FROM karu_audit_entry") ?? 0;
    }

    /// <summary>With audit on, the root and child entries of a create, an update, a collection command and a delete hold the
    /// canonical key text (integer keys here; <see cref="Audit_entries_of_a_string_keyed_root_hold_its_key"/> has a string key).</summary>
    public void Audit_entries_of_the_root_and_the_children_hold_the_canonical_keys()
    {
        var after = LastAudit();
        var cart = Created(Cart, new { name = "C1", lines = new[] { new { sku = "A", qty = 2 } } });
        Assert.Equal(["Inv.Cart#1 Created -", "Inv.Line#1 Created -"], Audit(after));

        after = LastAudit();
        var result = commands!.Run(AddLine, 1, Json(new { sku = "B", qty = 1 }), ann);
        Assert.True(result.IsOk, Errs(result.Errors));
        Assert.Equal(["Inv.Cart#1 Command Inv.AddLine", "Inv.Line#2 Created -"], Audit(after));

        after = LastAudit();
        Assert.True(commands.Run(AddLine, 1, Json(new { sku = "A", qty = 1 }), ann).IsOk);
        Assert.Equal(["Inv.Cart#1 Command Inv.AddLine", "Inv.Line#1 Updated -"], Audit(after));

        after = LastAudit();
        Assert.True(commands.Run(RemoveLine, 1, Json(new { sku = "B" }), ann).IsOk);
        Assert.Equal(["Inv.Cart#1 Command Inv.RemoveLine", "Inv.Line#2 Deleted -"], Audit(after));

        after = LastAudit();
        Assert.True(records.Delete(Cart, cart).IsDeleted);
        Assert.Equal(["Inv.Cart#1 Deleted -", "Inv.Line#1 Deleted -"], Audit(after));

        using var c = db.Open();
        Assert.Equal(["1", "1", "1", "1", "1", "1", "1", "1", "2", "2"],
            c.Query<string>("SELECT CAST(record_key AS text) FROM karu_audit_entry").Order());
    }
    /// <summary>With audit on, a string-keyed root <c>EU/WEST</c> (key with a slash) and its children: every entry of a create, an
    /// update, a collection command and a delete holds the key text, and the trail reads back by that key with its changes
    /// (audit-trail "Audit of a string-keyed record").</summary>
    public void Audit_entries_of_a_string_keyed_root_hold_its_key()
    {
        var after = LastAudit();
        var crate = Created(Crate, new { id = "EU/WEST", name = "West", items = new[] { new { sku = "A", qty = 2 } } });
        Assert.Equal("EU/WEST", crate.Text);
        Assert.Equal(["Inv.Crate#EU/WEST Created -", "Inv.Item#1 Created -"], Audit(after));

        after = LastAudit();
        var result = commands!.Run(AddItem, crate, Json(new { sku = "B", qty = 1 }), ann);
        Assert.True(result.IsOk, Errs(result.Errors));
        Assert.Equal(["Inv.Crate#EU/WEST Command Inv.AddItem", "Inv.Item#2 Created -"], Audit(after));

        after = LastAudit();
        var update = records.Update(Crate, crate, Json(new { id = "EU/WEST", name = "Western Europe" }));
        Assert.True(update.IsValid, Errs(update.Errors));
        Assert.Equal(["Inv.Crate#EU/WEST Updated -"], Audit(after));

        var trail = new Karu.Data.Audit.AuditTrailWriter(db.Provider);
        using (var c = db.Open())
        {
            var entries = trail.ReadForRecord(c, null, "Inv.Crate", crate);
            Assert.Equal(["Created", "Command", "Updated"], entries.Select(e => e.Entry.Action));
            Assert.All(entries, e => Assert.Equal(crate, e.Entry.RecordId));
            var change = Assert.Single(entries[2].Changes);
            Assert.Equal(("name", "\"West\"", "\"Western Europe\""), (change.Field, change.OldValue, change.NewValue));
            Assert.Empty(trail.ReadForRecord(c, null, "Inv.Crate", RecordKey.Of("EU/EAST")));
        }

        after = LastAudit();
        Assert.True(records.Delete(Crate, crate).IsDeleted);
        Assert.Equal(["Inv.Crate#EU/WEST Deleted -", "Inv.Item#1 Deleted -", "Inv.Item#2 Deleted -"], Audit(after));
    }
}
