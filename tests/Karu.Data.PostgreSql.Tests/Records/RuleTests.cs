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

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>
/// add-extension-sdk group 8 on PostgreSQL: the port of the SQLite RuleTests, with the same code-built model, data and
/// expectations (RuleShop and RuleScenarios are copied from there; keep the copies in step). Each test runs in a fresh
/// schema. Rejected_create_leaves_no_row is the business-rules scenario "Rejected create on PostgreSQL".
/// </summary>
public class RuleTests : IDisposable
{
    private readonly PgSchema _schema = new();

    /// <summary>xUnit does not construct the class for a skipped [PostgresFact], so the schema needs no guard.</summary>
    public RuleTests() => RuleShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private RuleShop.Db D => new(_schema.Provider, _schema.Open);

    [PostgresFact] public void Entity_rule_on_create() => RuleScenarios.Entity_rule_on_create(D);
    [PostgresFact] public void Entity_rule_on_update() => RuleScenarios.Entity_rule_on_update(D);
    [PostgresFact] public void Field_errors_stop_before_rules() => RuleScenarios.Field_errors_stop_before_rules(D);
    [PostgresFact] public void Errors_of_several_rules() => RuleScenarios.Errors_of_several_rules(D);
    [PostgresFact] public void Record_level_error() => RuleScenarios.Record_level_error(D);
    [PostgresFact] public void Command_rule() => RuleScenarios.Command_rule(D);
    [PostgresFact] public void Entity_rules_run_before_the_command_rules() => RuleScenarios.Entity_rules_run_before_the_command_rules(D);
    [PostgresFact] public void Update_command_rules_run_after_the_entity_rules() => RuleScenarios.Update_command_rules_run_after_the_entity_rules(D);
    [PostgresFact] public void Rule_error_on_an_unknown_field_throws() => RuleScenarios.Rule_error_on_an_unknown_field_throws(D);
    [PostgresFact] public void Rules_without_an_invoker_throw() => RuleScenarios.Rules_without_an_invoker_throw(D);
    [PostgresFact] public void Rejected_create_leaves_no_row() => RuleScenarios.Rejected_create_leaves_no_row(D);
}

/// <summary>Calculations and rules used by the rule tests, bound with <see cref="InProcessInvoker"/>.</summary>
internal static class RuleImpls
{
    public sealed class IsPremium : Calculation<bool?>
    {
        public override bool? Calculate(EntityRecord record) =>
            record.Get<decimal?>("price") is { } price ? price >= 1000m : null;
    }

    public sealed class ProductLabel : Calculation<string>
    {
        public override string Calculate(EntityRecord record) => $"{record.Get<string>("sku")} {record.Get<string>("name")}";
    }

    public sealed class PremiumNeedsWarranty : Rule
    {
        public override RuleResult Check(EntityRecord record) =>
            record.Get<bool?>("premium") == true && (record.Get<int?>("warrantyMonths") ?? 0) < 12
                ? RuleResult.Fail("warrantyMonths", "Premium products need at least 12 warranty months.")
                : RuleResult.Ok;
    }

    public sealed class HasDescription : Rule
    {
        public override RuleResult Check(EntityRecord record) =>
            record.Get<string>("name").Length < 3
                ? RuleResult.Fail("name", "Name must be at least 3 characters long.")
                : RuleResult.Ok;
    }

    /// <summary>Passes, and keeps every record it was given.</summary>
    public sealed class Spy : Rule
    {
        public List<EntityRecord> Seen { get; } = [];

        public override RuleResult Check(EntityRecord record)
        {
            Seen.Add(record);
            return RuleResult.Ok;
        }
    }

    public sealed class NameRule : Rule
    {
        public override RuleResult Check(EntityRecord record) => RuleResult.Fail("name", "The name rule failed.");
    }

    public sealed class CodeRule : Rule
    {
        public override RuleResult Check(EntityRecord record) => RuleResult.Fail("code", "The code rule failed.");
    }

    public sealed class MemosClosed : Rule
    {
        public override RuleResult Check(EntityRecord record) => RuleResult.Fail(null, "Memos are closed.");
    }

    public sealed class BadField : Rule
    {
        public override RuleResult Check(EntityRecord record) => RuleResult.Fail("nosuch", "never shown");
    }

    public sealed class NoteOk : Rule
    {
        public override RuleResult Check(EntityRecord record) => RuleResult.Ok;
    }
}

/// <summary>The rule fixture: Product (stored premium, label not stored, a lifecycle; rules PremiumNeedsWarranty and
/// Spy; the custom PublishProduct and the kind: update UpdateProduct, both with HasDescription), Gizmo (two failing
/// rules), Memo (a record-level rule), Widget (a rule erring on an unknown field) and Note (no entity rules; the
/// custom StampNote has a rule).</summary>
internal static class RuleShop
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null, bool readOnly = false, string? defaultValue = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: required, unique: unique,
            enumValues: values, readOnly: readOnly, defaultValue: defaultValue, precision: 12, scale: 2);

    private static FieldDef C(string entity, string name, FieldType type, string contract, bool stored) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), readOnly: true,
            precision: 12, scale: 2, computed: "Catalogue." + contract, stored: stored);

    public static EntityDef Product { get; } = new("catalogue", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        F("Product", "name", FieldType.String, required: true),
        F("Product", "price", FieldType.Decimal),
        F("Product", "warrantyMonths", FieldType.Int),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"], readOnly: true, defaultValue: "Draft"),
        C("Product", "label", FieldType.String, "ProductLabel", stored: false),
        C("Product", "premium", FieldType.Bool, "IsPremium", stored: true),
    ])
    {
        StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Active"]), new StateMoves("Active", ["Discontinued"])])],
        Rules = ["Catalogue.PremiumNeedsWarranty", "Catalogue.Spy"],
    };

    /// <summary>Field order code, name; rule order NameRule, CodeRule.</summary>
    public static EntityDef Gizmo { get; } = new("catalogue", "Gizmo",
        [F("Gizmo", "code", FieldType.String), F("Gizmo", "name", FieldType.String)])
    {
        Rules = ["Catalogue.NameRule", "Catalogue.CodeRule"],
    };

    public static EntityDef Memo { get; } = new("catalogue", "Memo", [F("Memo", "title", FieldType.String, required: true)])
    {
        Rules = ["Catalogue.MemosClosed"],
    };

    public static EntityDef Widget { get; } = new("catalogue", "Widget", [F("Widget", "name", FieldType.String, required: true)])
    {
        Rules = ["Catalogue.BadField"],
    };

    public static EntityDef Note { get; } = new("catalogue", "Note",
        [F("Note", "title", FieldType.String, required: true), F("Note", "stampedAt", FieldType.DateTime)]);

    public static IReadOnlyList<EntityDef> Entities { get; } = [Product, Gizmo, Memo, Widget, Note];

    public static readonly CommandDef PublishProduct = new("PublishProduct", "catalogue", "Catalogue.Product", CommandKind.Custom,
        new TransitionDef("status", ["Draft"], "Active"), null, [], [], [])
    {
        Rules = ["Catalogue.HasDescription"],
    };

    public static readonly CommandDef UpdateProduct = new("UpdateProduct", "catalogue", "Catalogue.Product", CommandKind.Update,
        null, null, [], [], [])
    {
        Rules = ["Catalogue.HasDescription"],
    };

    public static readonly CommandDef StampNote = new("StampNote", "catalogue", "Catalogue.Note", CommandKind.Custom,
        null, null, [], [new SetDef("stampedAt", SetToken.Now)], [])
    {
        Rules = ["Catalogue.NoteOk"],
    };

    private static ContractDef Calc(string name, string input, FieldType output) =>
        new(name, "catalogue", MetaKind.Calculation, "Catalogue." + input, output, []);

    private static ContractDef Rule(string name, string input) =>
        new(name, "catalogue", MetaKind.Rule, "Catalogue." + input, null, []);

    public static AppModel Model { get; } = new("backoffice", "Back office",
        [new FeatureDef("catalogue", "Catalogue", Entities, [])
        {
            Commands = [PublishProduct, UpdateProduct, StampNote],
            Contracts =
            [
                Calc("IsPremium", "Product", FieldType.Bool),
                Calc("ProductLabel", "Product", FieldType.String),
                Rule("PremiumNeedsWarranty", "Product"),
                Rule("HasDescription", "Product"),
                Rule("Spy", "Product"),
                Rule("NameRule", "Gizmo"),
                Rule("CodeRule", "Gizmo"),
                Rule("MemosClosed", "Memo"),
                Rule("BadField", "Widget"),
                Rule("NoteOk", "Note"),
            ],
        }],
        new DataSourceDef("default", "postgresql", null));

    /// <summary>Every contract of <see cref="Model"/> bound to its in-test implementation, behind a counter;
    /// <paramref name="spy"/> is the bound Spy rule.</summary>
    public static CountingInvoker Invoker(out RuleImpls.Spy spy)
    {
        spy = new RuleImpls.Spy();
        var implementations = new Dictionary<string, object>
        {
            ["Catalogue.IsPremium"] = new RuleImpls.IsPremium(),
            ["Catalogue.ProductLabel"] = new RuleImpls.ProductLabel(),
            ["Catalogue.PremiumNeedsWarranty"] = new RuleImpls.PremiumNeedsWarranty(),
            ["Catalogue.HasDescription"] = new RuleImpls.HasDescription(),
            ["Catalogue.Spy"] = spy,
            ["Catalogue.NameRule"] = new RuleImpls.NameRule(),
            ["Catalogue.CodeRule"] = new RuleImpls.CodeRule(),
            ["Catalogue.MemosClosed"] = new RuleImpls.MemosClosed(),
            ["Catalogue.BadField"] = new RuleImpls.BadField(),
            ["Catalogue.NoteOk"] = new RuleImpls.NoteOk(),
        };
        return new CountingInvoker(new InProcessInvoker(
            Model.Contracts.Select(c => new BoundContract(SchemaMap.Contract(c, Model), implementations[c.QualifiedName]))));
    }

    public static CountingInvoker Invoker() => Invoker(out _);

    /// <summary>The schema from the provider's DDL.</summary>
    public static void CreateTables(IDialectProvider provider, Func<DbConnection> open)
    {
        using var c = open();
        foreach (var e in Entities)
            TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(provider.Ddl.Render)));
    }

    /// <summary>The stored value of one column, typed through the provider's value converter.</summary>
    public static object? Column(Db db, EntityDef entity, long id, string field)
    {
        var f = entity.Field(field)!;
        using var c = db.Open();
        var raw = c.ExecuteScalar($"SELECT \"{f.Column}\" FROM \"{entity.Table}\" WHERE \"id\" = {id}");
        return db.Provider.Values.FromDb(f, raw is DBNull ? null : raw);
    }

    public static long Count(Db db, EntityDef entity)
    {
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar($"SELECT COUNT(*) FROM \"{entity.Table}\""), CultureInfo.InvariantCulture);
    }

    /// <summary>A row inserted with IWriteBuilder.Insert only (no service, no calculation, no rule).</summary>
    public static long Insert(Db db, EntityDef entity, params (string Field, object? Value)[] values)
    {
        var stored = values.ToDictionary(v => v.Field, v => db.Provider.Values.ToDb(entity.Field(v.Field)!, v.Value));
        var insert = db.Provider.Writes.Insert(entity, stored);
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(insert.Sql, new DynamicParameters(insert.Parameters)), CultureInfo.InvariantCulture);
    }

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}

internal static class RuleScenarios
{
    private static readonly FieldError Warranty = new("warrantyMonths", "rule", "Premium products need at least 12 warranty months.");
    private static readonly FieldError ShortName = new("name", "rule", "Name must be at least 3 characters long.");

    private static RecordService Records(RuleShop.Db db, IExtensionInvoker? invoker) => new(db.Provider, RuleShop.Model, invoker);

    private static CommandService Commands(RuleShop.Db db, IExtensionInvoker? invoker) => new(db.Provider, RuleShop.Model, extensions: invoker);

    private static JsonElement ProductBody(string sku, string name, string price, int warranty) =>
        RuleShop.Json($$"""{"sku": "{{sku}}", "name": "{{name}}", "price": "{{price}}", "warrantyMonths": {{warranty}}}""");

    private static long NewProduct(RecordService records, string sku, string price, int warranty, string name = "OLED")
    {
        var r = records.Create(RuleShop.Product, ProductBody(sku, name, price, warranty));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    public static void Entity_rule_on_create(RuleShop.Db db)
    {
        var invoker = RuleShop.Invoker(out var spy);
        var records = Records(db, invoker);

        var r = records.Create(RuleShop.Product, ProductBody("TV-55", "OLED", "1500.00", 6));

        Assert.False(r.IsValid);
        Assert.Null(r.Record);
        Assert.Equal([Warranty], r.Errors);
        Assert.Equal(0L, RuleShop.Count(db, RuleShop.Product));

        // The rules see every field: premium freshly calculated, label calculated, id null, the default state.
        var seen = Assert.Single(spy.Seen);
        Assert.False(seen.ForCalculation);
        Assert.Null(seen.Id);
        Assert.True(seen.Get<bool>("premium"));
        Assert.Equal("TV-55 OLED", seen.Get<string>("label"));
        Assert.Equal("Draft", seen.Get<string>("status"));
        // Calculations, then the entity's rules in declaration order.
        Assert.Equal(["Catalogue.IsPremium", "Catalogue.ProductLabel", "Catalogue.PremiumNeedsWarranty", "Catalogue.Spy"],
            invoker.Calls.Select(c => c.Contract));

        var ok = records.Create(RuleShop.Product, ProductBody("TV-55", "OLED", "1500.00", 24));
        Assert.True(ok.IsValid, string.Join("; ", ok.Errors));
        Assert.Equal(true, RuleShop.Column(db, RuleShop.Product, (long)ok.Record!["id"]!, "premium"));
    }

    public static void Entity_rule_on_update(RuleShop.Db db)
    {
        var records = Records(db, RuleShop.Invoker());
        var id = NewProduct(records, "TV-55", "1500.00", 24);

        var r = records.Update(RuleShop.Product, id, ProductBody("TV-55", "OLED", "1500.00", 6));

        Assert.False(r.IsValid);
        Assert.Equal([Warranty], r.Errors);
        Assert.Equal(24, RuleShop.Column(db, RuleShop.Product, id, "warrantyMonths"));

        // The rule sees premium as the update would store it, not the stored value.
        var cheap = NewProduct(records, "TV-32", "99.00", 6);
        Assert.Equal(false, RuleShop.Column(db, RuleShop.Product, cheap, "premium"));
        var invoker = RuleShop.Invoker(out var spy);
        var raised = Records(db, invoker).Update(RuleShop.Product, cheap, ProductBody("TV-32", "OLED", "1500.00", 6));
        Assert.Equal([Warranty], raised.Errors);
        var seen = Assert.Single(spy.Seen);
        Assert.Equal(cheap, seen.Id);
        Assert.True(seen.Get<bool>("premium"));
        Assert.Equal(99.00m, RuleShop.Column(db, RuleShop.Product, cheap, "price"));
        Assert.Equal(false, RuleShop.Column(db, RuleShop.Product, cheap, "premium"));
    }

    public static void Field_errors_stop_before_rules(RuleShop.Db db)
    {
        var invoker = RuleShop.Invoker();
        var records = Records(db, invoker);

        var r = records.Create(RuleShop.Product, RuleShop.Json("""{"sku": "TV-55", "price": "1500.00", "warrantyMonths": 6}"""));

        Assert.Equal(new FieldError("name", "required", "Name is required."), Assert.Single(r.Errors));
        Assert.Empty(invoker.Calls);
        Assert.Equal(0L, RuleShop.Count(db, RuleShop.Product));

        var id = RuleShop.Insert(db, RuleShop.Product, ("sku", "TV-56"), ("name", "OLED"), ("status", "Draft"));
        var u = records.Update(RuleShop.Product, id, RuleShop.Json("""{"sku": "TV-56", "price": "1500.00", "warrantyMonths": 6}"""));
        Assert.Equal(new FieldError("name", "required", "Name is required."), Assert.Single(u.Errors));
        Assert.Empty(invoker.Calls);
    }

    public static void Errors_of_several_rules(RuleShop.Db db)
    {
        var invoker = RuleShop.Invoker();
        var r = Records(db, invoker).Create(RuleShop.Gizmo, RuleShop.Json("""{"code": "G1", "name": "Gizmo"}"""));

        // Rule order (NameRule, CodeRule), not field order (code, name).
        Assert.Equal([new FieldError("name", "rule", "The name rule failed."), new FieldError("code", "rule", "The code rule failed.")],
            r.Errors);
        Assert.Equal(["Catalogue.NameRule", "Catalogue.CodeRule"], invoker.Calls.Select(c => c.Contract));
        Assert.Equal(0L, RuleShop.Count(db, RuleShop.Gizmo));
    }

    public static void Record_level_error(RuleShop.Db db)
    {
        var records = Records(db, RuleShop.Invoker());

        var r = records.Create(RuleShop.Memo, RuleShop.Json("""{"title": "hello"}"""));
        Assert.Equal(new FieldError(null, "rule", "Memos are closed."), Assert.Single(r.Errors));
        Assert.Equal(0L, RuleShop.Count(db, RuleShop.Memo));

        var id = RuleShop.Insert(db, RuleShop.Memo, ("title", "old"));
        var u = records.Update(RuleShop.Memo, id, RuleShop.Json("""{"title": "new"}"""));
        Assert.False(u.NotFound);
        Assert.Equal(new FieldError(null, "rule", "Memos are closed."), Assert.Single(u.Errors));
        Assert.Equal("old", RuleShop.Column(db, RuleShop.Memo, id, "title"));
    }

    public static void Command_rule(RuleShop.Db db)
    {
        var id = RuleShop.Insert(db, RuleShop.Product, ("sku", "TV-32"), ("name", "TV"), ("price", 99.00m), ("status", "Draft"));

        var r = Commands(db, RuleShop.Invoker()).Run(RuleShop.PublishProduct, id, default, Caller.Unrestricted);

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Null(r.Record);
        Assert.Equal([ShortName], r.Errors);
        Assert.Equal("Draft", RuleShop.Column(db, RuleShop.Product, id, "status"));

        // A passing command: the rules see the record as the command would store it.
        var good = RuleShop.Insert(db, RuleShop.Product, ("sku", "TV-55"), ("name", "OLED"), ("price", 99.00m), ("status", "Draft"));
        var invoker = RuleShop.Invoker(out var spy);
        var ok = Commands(db, invoker).Run(RuleShop.PublishProduct, good, default, Caller.Unrestricted);
        Assert.Equal(CommandStatus.Ok, ok.Status);
        Assert.Equal("Active", RuleShop.Column(db, RuleShop.Product, good, "status"));
        var seen = Assert.Single(spy.Seen);
        Assert.Equal(good, seen.Id);
        Assert.Equal("Active", seen.Get<string>("status"));
        Assert.Equal("TV-55 OLED", seen.Get<string>("label"));
    }

    public static void Entity_rules_run_before_the_command_rules(RuleShop.Db db)
    {
        // Stored premium is null (inserted without the service); the rules see it freshly calculated as true.
        var id = RuleShop.Insert(db, RuleShop.Product, ("sku", "TV-32"), ("name", "TV"), ("price", 1500.00m), ("warrantyMonths", 6), ("status", "Draft"));
        var invoker = RuleShop.Invoker();

        var r = Commands(db, invoker).Run(RuleShop.PublishProduct, id, default, Caller.Unrestricted);

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal([Warranty, ShortName], r.Errors);
        Assert.Equal(["Catalogue.PremiumNeedsWarranty", "Catalogue.Spy", "Catalogue.HasDescription"],
            invoker.Calls.Select(c => c.Contract).Where(c => c is not ("Catalogue.IsPremium" or "Catalogue.ProductLabel")));
        Assert.Equal("Draft", RuleShop.Column(db, RuleShop.Product, id, "status"));
        Assert.Null(RuleShop.Column(db, RuleShop.Product, id, "premium"));
    }

    public static void Update_command_rules_run_after_the_entity_rules(RuleShop.Db db)
    {
        var records = Records(db, RuleShop.Invoker());
        // No kind: create command, so HasDescription does not run on create.
        var id = NewProduct(records, "TV-32", "99.00", 6, name: "TV");

        var invoker = RuleShop.Invoker();
        var r = Records(db, invoker).Update(RuleShop.Product, id, ProductBody("TV-32", "TV", "1500.00", 6));

        // Rule order: the entity's (warrantyMonths), then UpdateProduct's (name), although name comes first in field order.
        Assert.Equal([Warranty, ShortName], r.Errors);
        Assert.Equal(["Catalogue.PremiumNeedsWarranty", "Catalogue.Spy", "Catalogue.HasDescription"],
            invoker.Calls.Select(c => c.Contract).Where(c => c is not ("Catalogue.IsPremium" or "Catalogue.ProductLabel")));
        Assert.Equal(99.00m, RuleShop.Column(db, RuleShop.Product, id, "price"));

        var ok = records.Update(RuleShop.Product, id, ProductBody("TV-32", "Television", "99.00", 6));
        Assert.True(ok.IsValid, string.Join("; ", ok.Errors));
        Assert.Equal("Television", RuleShop.Column(db, RuleShop.Product, id, "name"));
    }

    public static void Rule_error_on_an_unknown_field_throws(RuleShop.Db db)
    {
        var records = Records(db, RuleShop.Invoker());

        var e = Assert.Throws<ExtensionFailedException>(() => records.Create(RuleShop.Widget, RuleShop.Json("""{"name": "w"}""")));
        Assert.Equal("Catalogue.BadField", e.Contract);
        Assert.Equal("Contract 'Catalogue.BadField' failed: the rule reported an error on 'nosuch', which 'Catalogue.Widget' does not have.",
            e.Failure);
        Assert.Equal("Catalogue.BadField failed.", e.PublicMessage);
        Assert.Equal(0L, RuleShop.Count(db, RuleShop.Widget));

        var id = RuleShop.Insert(db, RuleShop.Widget, ("name", "old"));
        Assert.Throws<ExtensionFailedException>(() => records.Update(RuleShop.Widget, id, RuleShop.Json("""{"name": "new"}""")));
        Assert.Equal("old", RuleShop.Column(db, RuleShop.Widget, id, "name"));
    }

    public static void Rules_without_an_invoker_throw(RuleShop.Db db)
    {
        var records = Records(db, null);

        var create = Assert.Throws<InvalidOperationException>(() => records.Create(RuleShop.Memo, RuleShop.Json("""{"title": "hello"}""")));
        Assert.Contains("Catalogue.Memo has rules", create.Message);
        Assert.Equal(0L, RuleShop.Count(db, RuleShop.Memo));

        // Note has no entity rules: its create needs no invoker, its rule-bearing command does.
        var note = records.Create(RuleShop.Note, RuleShop.Json("""{"title": "hello"}"""));
        Assert.True(note.IsValid, string.Join("; ", note.Errors));
        var id = (long)note.Record!["id"]!;
        var run = Assert.Throws<InvalidOperationException>(() => Commands(db, null).Run(RuleShop.StampNote, id, default, Caller.Unrestricted));
        Assert.Contains("Catalogue.Note has rules", run.Message);
        Assert.Null(RuleShop.Column(db, RuleShop.Note, id, "stampedAt"));

        var invoker = RuleShop.Invoker();
        Assert.Equal(CommandStatus.Ok, Commands(db, invoker).Run(RuleShop.StampNote, id, default, Caller.Unrestricted).Status);
        Assert.Equal(["Catalogue.NoteOk"], invoker.Calls.Select(c => c.Contract));
        Assert.NotNull(RuleShop.Column(db, RuleShop.Note, id, "stampedAt"));
    }

    /// <summary>business-rules "Rejected create on PostgreSQL": the same error list on every provider, no new row.</summary>
    public static void Rejected_create_leaves_no_row(RuleShop.Db db)
    {
        var records = Records(db, RuleShop.Invoker());
        NewProduct(records, "TV-55", "1500.00", 24);

        var r = records.Create(RuleShop.Product, ProductBody("TV-65", "OLED", "1500.00", 6));

        Assert.Equal([new FieldError("warrantyMonths", "rule", "Premium products need at least 12 warranty months.")], r.Errors);
        Assert.Equal(1L, RuleShop.Count(db, RuleShop.Product));
    }
}
