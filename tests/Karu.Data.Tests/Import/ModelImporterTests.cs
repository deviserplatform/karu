using System.Runtime.CompilerServices;
using Karu.Data.Import;
using Karu.Data.Schema;
using Karu.Model;
using Karu.Model.Format;

namespace Karu.Data.Tests.Import;

/// <summary>ModelImporter over hand-built schemas (add-db-import tasks 2.1-2.3). Goldens live in
/// <c>golden/&lt;case&gt;/{app.yaml,storage.yaml,diagnostics.txt}</c>.</summary>
public sealed class ModelImporterTests : IDisposable
{
    private const string Pg = ImportTypes.PostgreSql;
    private const string Lite = ImportTypes.Sqlite;
    private const string Mssql = ImportTypes.SqlServer;
    private readonly List<string> _temp = [];

    public void Dispose()
    {
        foreach (var dir in _temp) if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    // ---- schema builders -------------------------------------------------------------------------------------------

    private static SchemaColumn Int(string name, string native = "integer", bool nullable = false, string? def = null, bool identity = false) =>
        new(name, native, TypeFamily.Integer, null, null, null, nullable, def, identity, null);

    private static SchemaColumn Serial(string name, string native = "integer") =>
        Int(name, native, def: $"nextval('{name}_seq'::regclass)", identity: true);

    private static SchemaColumn Rowid(string name) => Int(name, "INTEGER", identity: true);

    private static SchemaColumn Text(string name, string native, int? length, bool nullable = true, string? def = null) =>
        new(name, native, TypeFamily.Text, length, null, null, nullable, def, false, null);

    private static SchemaColumn Of(string name, string native, TypeFamily family, bool nullable = true, string? def = null,
        int? precision = null, int? scale = null) =>
        new(name, native, family, null, precision, scale, nullable, def, false, null);

    private static SchemaTable Table(string name, SchemaColumn[] columns, string[]? pk = null, SchemaForeignKey[]? fks = null,
        SchemaIndex[]? indexes = null, bool view = false, bool triggers = false, string schema = "public") =>
        new(schema, name, view, columns, pk ?? [], fks ?? [], indexes ?? [], [], triggers);

    private static SchemaForeignKey Fk(string[] columns, string table, string[] targets, string? name = null, string schema = "public") =>
        new(name, columns, schema, table, targets);

    private static SchemaIndex Unique(string name, params string[] columns) => new(name, columns, true, null);

    private static ImportOptions Opts(string dialect, string? schema = null, params string[] globs) => new("f", dialect, schema, globs);

    /// <summary>Every case: a name, a schema and the options. Names are golden folder names.</summary>
    private static readonly Dictionary<string, (DatabaseSchema Schema, ImportOptions Options)> Cases = BuildCases();

    public static IEnumerable<object[]> CaseNames => Cases.Keys.Select(k => new object[] { k });

    private static Dictionary<string, (DatabaseSchema, ImportOptions)> BuildCases()
    {
        var cases = new Dictionary<string, (DatabaseSchema, ImportOptions)>();

        // --- 2.1 keys and views, PostgreSQL
        cases["keys-postgresql"] = (new DatabaseSchema([
            Table("widgets", [Serial("widget_id"), Text("label", "character varying(20)", 20)], ["widget_id"]),
            Table("gadgets", [Int("gadget_id", "bigint", def: "(random() * 1000)::bigint"), Text("label", "text", null)], ["gadget_id"]),
            Table("regions", [Int("region_id"), Text("name", "character varying(40)", 40, nullable: false)], ["region_id"]),
            Table("documents", [Of("doc_id", "uuid", TypeFamily.Uuid, nullable: false, def: "gen_random_uuid()"), Text("title", "text", null)], ["doc_id"]),
            Table("countries", [Text("code", "character(2)", 2, nullable: false), Text("name", "text", null)], ["code"]),
            Table("order_details", [Int("order_id"), Int("product_id"), Int("quantity")], ["order_id", "product_id"]),
            Table("legacy_codes", [Int("code"), Text("note", "text", null)], indexes: [Unique("legacy_codes_code_key", "code")]),
            Table("audit_log", [Int("entry", nullable: true), Text("what", "text", null)]),
            Table("product_sales", [Int("product_id", "bigint", nullable: true), Text("product_name", "text", null), Int("units_sold", "bigint", nullable: true)], view: true),
            Table("names_view", [Text("name", "text", null)], view: true),
            Table("tags", [Serial("tag_id")], ["tag_id"]),
            Table("karu_user", [Serial("user_id")], ["user_id"]),
            Table("stock", [Serial("stock_id"), Int("quantity")], ["stock_id"], triggers: true),
        ]), Opts(Pg));

        // --- 2.1 keys, SQLite
        cases["keys-sqlite"] = (new DatabaseSchema([
            Table("widgets", [Rowid("widget_id"), Text("label", "VARCHAR(20)", 20)], ["widget_id"], schema: "main"),
            Table("regions", [Int("region_id", "INT"), Text("name", "TEXT", null, nullable: false)], ["region_id"], schema: "main"),
            Table("countries", [Text("code", "CHAR(2)", 2, nullable: false)], ["code"], schema: "main"),
            Table("tags", [Rowid("tag_id")], ["tag_id"], schema: "main"),
            Table("sales_view", [Int("sale_id", "INTEGER", nullable: true), Text("label", "TEXT", null)], view: true, triggers: true, schema: "main"),
        ]), Opts(Lite));

        // --- add-record-keys 11.1/11.2: uuid and string keys, references to them
        cases["keys-uuid-string-postgresql"] = (new DatabaseSchema([
            Table("shippers", [Of("shipper_id", "uuid", TypeFamily.Uuid, nullable: false, def: "gen_random_uuid()"),
                Text("company_name", "text", null, nullable: false), Text("phone", "character varying(24)", 24)], ["shipper_id"]),
            Table("territories", [Text("TerritoryCode", "character varying(20)", 20, nullable: false),
                Text("description", "text", null, nullable: false), Of("shipper_id", "uuid", TypeFamily.Uuid)], ["TerritoryCode"],
                fks: [Fk(["shipper_id"], "shippers", ["shipper_id"], "territories_shipper_id_fkey")]),
            Table("tokens", [Of("token", "uuid", TypeFamily.Uuid, nullable: false), Text("label", "text", null)], ["token"]),
            Table("countries", [Text("code", "character(2)", 2, nullable: false), Text("name", "text", null, nullable: false)], ["code"]),
            Table("cities", [Text("city_id", "character varying(12)", 12, nullable: false), Text("country", "character(2)", 2, nullable: false)],
                ["city_id"], fks: [Fk(["country"], "countries", ["code"], "cities_country_fkey")]),
            Table("notes", [Text("note_key", "text", null, nullable: false), Text("body", "text", null)], ["note_key"]),
            Table("regions", [Int("region_id"), Text("name", "text", null)], ["region_id"]),
            Table("codes", [Int("code_id", def: "0"), Text("label", "text", null)], ["code_id"]),
            Table("snapshots", [Of("taken_at", "timestamp without time zone", TypeFamily.DateTime, nullable: false), Text("label", "text", null)], ["taken_at"]),
            Table("order_details", [Int("order_id"), Int("product_id")], ["order_id", "product_id"]),
            Table("vaults", [Of("vault_id", "uuid", TypeFamily.Uuid, nullable: false, def: "gen_random_uuid()"),
                Of("secret", "bytea", TypeFamily.Binary, nullable: false)], ["vault_id"]),
            Table("mixed", [Serial("mixed_id"), Of("shipper_id", "uuid", TypeFamily.Uuid, nullable: true), Int("country", nullable: true)], ["mixed_id"],
                fks: [Fk(["shipper_id"], "shippers", ["shipper_id"], "mixed_shipper_fkey"), Fk(["country"], "countries", ["code"], "mixed_country_fkey")]),
        ]), Opts(Pg));

        cases["keys-uuid-string-sqlite"] = (new DatabaseSchema([
            Table("shippers", [Text("shipper_id", "TEXT", null, nullable: false, def: "(lower(hex(randomblob(16))))"),
                Text("company_name", "TEXT", null, nullable: false), Text("phone", "TEXT", null)], ["shipper_id"], schema: "main"),
            Table("territories", [Text("TerritoryCode", "VARCHAR(20)", 20, nullable: false), Text("description", "TEXT", null, nullable: false),
                Text("shipper_id", "TEXT", null)], ["TerritoryCode"], schema: "main",
                fks: [Fk(["shipper_id"], "shippers", ["shipper_id"], null, "main")]),
            Table("countries", [Text("code", "CHAR(2)", 2, nullable: false)], ["code"], schema: "main"),
            Table("regions", [Int("region_id", "INT"), Text("name", "TEXT", null)], ["region_id"], schema: "main"),
            Table("snapshots", [Of("taken_at", "TIMESTAMP", TypeFamily.DateTime, nullable: false)], ["taken_at"], schema: "main"),
        ]), Opts(Lite));

        // --- add-composite-keys 3.1/3.2: composite primary keys, unreferenced and referenced
        cases["composite-keys-postgresql"] = (new DatabaseSchema([
            Table("orders", [Serial("order_id")], ["order_id"]),
            Table("products", [Serial("product_id")], ["product_id"]),
            Table("order_details", [Int("order_id"), Int("product_id"), Int("quantity")], ["order_id", "product_id"],
                fks: [Fk(["order_id"], "orders", ["order_id"], "order_details_order_fkey"), Fk(["product_id"], "products", ["product_id"], "order_details_product_fkey")]),
            Table("documents", [Of("doc_id", "uuid", TypeFamily.Uuid, nullable: false, def: "gen_random_uuid()")], ["doc_id"]),
            Table("memberships", [Text("region", "character(2)", 2, nullable: false), Of("doc", "uuid", TypeFamily.Uuid, nullable: false),
                Int("line"), Text("note", "text", null)], ["line", "region", "doc"],
                fks: [Fk(["doc"], "documents", ["doc_id"], "memberships_doc_fkey")]),
            Table("tokens", [Of("token", "uuid", TypeFamily.Uuid, nullable: false), Int("line")], ["token", "line"]),
            Table("warehouses", [Serial("warehouse_id")], ["warehouse_id"]),
            Table("stock_levels", [Int("warehouse_id"), Text("sku", "character varying(12)", 12, nullable: false), Int("on_hand")], ["warehouse_id", "sku"],
                fks: [Fk(["warehouse_id"], "warehouses", ["warehouse_id"], "stock_levels_warehouse_fkey")]),
            Table("stock_notes", [Serial("note_id"), Int("warehouse_id"), Text("sku", "character varying(12)", 12, nullable: false), Text("body", "text", null)],
                ["note_id"], fks: [Fk(["warehouse_id", "sku"], "stock_levels", ["warehouse_id", "sku"], "stock_notes_stock_fkey")]),
            Table("flags", [Text("owner", "text", null, nullable: false), Of("on_day", "date", TypeFamily.Date, nullable: false)], ["owner", "on_day"]),
        ]), Opts(Pg));

        cases["composite-keys-sqlite"] = (new DatabaseSchema([
            Table("orders", [Rowid("order_id")], ["order_id"], schema: "main"),
            Table("products", [Rowid("product_id")], ["product_id"], schema: "main"),
            Table("order_details", [Int("order_id", "INTEGER"), Int("product_id", "INTEGER"), Int("quantity", "INTEGER")], ["order_id", "product_id"], schema: "main",
                fks: [Fk(["order_id"], "orders", ["order_id"], null, "main"), Fk(["product_id"], "products", ["product_id"], null, "main")]),
            Table("memberships", [Text("region", "CHAR(2)", 2, nullable: false), Int("line", "INTEGER"), Text("note", "TEXT", null)], ["line", "region"], schema: "main"),
            Table("warehouses", [Rowid("warehouse_id")], ["warehouse_id"], schema: "main"),
            Table("stock_levels", [Int("warehouse_id", "INTEGER"), Text("sku", "VARCHAR(12)", 12, nullable: false), Int("on_hand", "INTEGER")], ["warehouse_id", "sku"], schema: "main",
                fks: [Fk(["warehouse_id"], "warehouses", ["warehouse_id"], null, "main")]),
            Table("stock_notes", [Rowid("note_id"), Int("warehouse_id", "INTEGER"), Text("sku", "VARCHAR(12)", 12, nullable: false)], ["note_id"], schema: "main",
                fks: [Fk(["warehouse_id", "sku"], "stock_levels", ["warehouse_id", "sku"], null, "main")]),
        ]), Opts(Lite));

        // --- 2.2 legacy-orders, both dialects
        cases["legacy-orders-postgresql"] = (LegacyOrders(true), Opts(Pg));
        cases["legacy-orders-sqlite"] = (LegacyOrders(false), Opts(Lite));
        cases["legacy-orders-sqlserver"] = (LegacyOrdersSqlServer(), Opts(Mssql));
        cases["sqlserver-types"] = (SqlServerTypes(), Opts(Mssql));
        cases["legacy-orders-globs"] = (LegacyOrders(true), Opts(Pg, null, "order*", "Orders", "invoice*"));
        cases["legacy-orders-orders-only"] = (LegacyOrders(true), Opts(Pg, null, "Orders"));
        cases["legacy-orders-schema"] = (WithSchema(LegacyOrders(true), "sales"), Opts(Pg, "sales"));

        // --- 2.2 foreign keys, fields, names
        cases["references"] = (new DatabaseSchema([
            Table("parents", [Serial("parent_id"), Text("code", "character varying(10)", 10, nullable: false)], ["parent_id"],
                indexes: [Unique("parents_code_key", "code")]),
            Table("left_out", [Of("code", "timestamp without time zone", TypeFamily.DateTime, nullable: false)], ["code"]),
            Table("children", [
                Serial("child_id"),
                Int("parent_id"),
                Int("code_ref", nullable: true),
                Int("other_ref", nullable: true),
                Int("left_out_id", nullable: true),
                Int("outside_id", nullable: true),
                Int("pair_a", nullable: true),
                Int("pair_b", nullable: true),
                Int("twin_id", nullable: true),
                Int("boss_id", nullable: true),
            ], ["child_id"], fks: [
                Fk(["parent_id"], "parents", ["parent_id"], "children_parent_fk"),
                Fk(["code_ref"], "parents", ["code"], "children_code_fk"),
                Fk(["left_out_id"], "left_out", ["code"], "children_left_out_fk"),
                Fk(["outside_id"], "elsewhere", ["elsewhere_id"], "children_outside_fk"),
                Fk(["pair_a", "pair_b"], "pairs", ["a", "b"], "children_pair_fk"),
                Fk(["twin_id"], "parents", ["parent_id"], "children_twin_a_fk"),
                Fk(["twin_id"], "children", ["child_id"], "children_twin_b_fk"),
                Fk(["boss_id"], "children", ["child_id"], "children_boss_fk"),
                Fk(["child_id"], "parents", ["parent_id"], "children_key_fk"),
            ]),
        ]), Opts(Pg));

        cases["fields"] = (new DatabaseSchema([
            Table("sample_rows", [
                Serial("row_id"),
                Text("title", "character varying(60)", 60, nullable: false),
                Text("code", "character varying(12)", 12, nullable: false),
                Text("fixed", "character(8)", 8),
                Of("stamp", "timestamp without time zone", TypeFamily.DateTime, nullable: false),
                Of("zoned", "timestamp with time zone", TypeFamily.DateTime),
                Of("price", "numeric(10,2)", TypeFamily.Decimal, nullable: false, def: "0", precision: 10, scale: 2),
                Of("payload", "jsonb", TypeFamily.Json),
                Of("secret", "bytea", TypeFamily.Binary, nullable: false),
                Of("open_ended", "numeric", TypeFamily.Decimal),
                Of("born", "date", TypeFamily.Date),
                Of("active", "boolean", TypeFamily.Boolean, nullable: false),
                Text("bad name", "text", null),
                Text("karu_flag", "text", null, nullable: false),
                Int("id", nullable: true),
                Int("deleted_at", nullable: true),
                Text("2020_total", "text", null),
                Text("plain_text", "text", null),
            ], ["row_id"], indexes: [
                Unique("sample_rows_code_key", "code"),
                Unique("sample_rows_pair_key", "title", "code"),
                new SchemaIndex("sample_rows_partial", ["born"], true, "born is not null"),
                Unique("sample_rows_pkey", "row_id"),
            ]),
            Table("order_items", [Serial("item_id"), Int("qty")], ["item_id"]),
            Table("OrderItems", [Serial("item_id")], ["item_id"]),
            Table("2020_sales", [Serial("sale_id")], ["sale_id"]),
            Table("null", [Serial("null_id"), Int("true", nullable: true)], ["null_id"]),
        ]), Opts(Pg));

        cases["fields-sqlite"] = (new DatabaseSchema([
            Table("measures", [
                Rowid("measure_id"),
                Of("amount", "REAL", TypeFamily.Real, nullable: false, def: "0"),
                Of("exact", "DECIMAL(10,2)", TypeFamily.Decimal, precision: 10, scale: 2),
                Of("loose", "NUMERIC", TypeFamily.Decimal),
                Of("guid", "UUID", TypeFamily.Decimal),
                Of("units", "", TypeFamily.Other),
                Of("created", "TIMESTAMP", TypeFamily.DateTime),
                Text("fixed", "CHAR(8)", 8),
            ], ["measure_id"], schema: "main"),
        ]), Opts(Lite));

        return cases;
    }


    // ---- SQL Server (add-sqlserver-existing-databases group 4) ---------------------------------------------------------

    private const string Bin2 = "Latin1_General_100_BIN2";

    private static SchemaColumn Ss(string name, string native, TypeFamily family, int? length = null, int? precision = null, int? scale = null,
        bool nullable = true, string? def = null, bool identity = false, string? collation = null, bool generated = false) =>
        new(name, native, family, length, precision, scale, nullable, def, identity, collation, generated);

    private static SchemaColumn SsInt(string name, string native = "int", bool nullable = false, string? def = null, bool identity = false) =>
        Ss(name, native, TypeFamily.Integer, nullable: nullable, def: def, identity: identity);

    private static SchemaColumn SsVarchar(string name, int? length, bool nullable = true) =>
        Ss(name, length is null ? "varchar(max)" : $"varchar({length})", TypeFamily.Text, length, nullable: nullable, collation: Bin2);

    private static SchemaTable SsTable(string name, SchemaColumn[] columns, string[]? pk = null, SchemaForeignKey[]? fks = null,
        SchemaIndex[]? indexes = null, bool view = false, bool triggers = false) =>
        Table(name, columns, pk, fks, indexes, view, triggers, "dbo");

    /// <summary>The native types and shapes <c>samples/legacy-orders/fixtures/sqlserver.sql</c> reports (default schema dbo).</summary>
    private static DatabaseSchema LegacyOrdersSqlServer()
    {
        SchemaForeignKey F(string col, string table, string target, string name) => Fk([col], table, [target], name, "dbo");
        return new DatabaseSchema([
            SsTable("categories", [SsInt("category_id", "smallint", identity: true), SsVarchar("name", 60, false), SsVarchar("description", null)],
                ["category_id"], indexes: [Unique("UQ__categories__name", "name")]),
            SsTable("Customers", [SsInt("CustomerID", identity: true), SsVarchar("CompanyName", 40, false), SsVarchar("ContactName", 30),
                SsVarchar("City", 30), SsVarchar("Country", 15), SsInt("RowVersion", def: "1"),
                Ss("CustomerCode", "char(8)", TypeFamily.Text, 8, collation: "SQL_Latin1_General_CP1_CI_AS")], ["CustomerID"]),
            SsTable("employees", [SsInt("employee_id", identity: true), SsVarchar("first_name", 30, false), SsVarchar("last_name", 30, false),
                Ss("hired_on", "date", TypeFamily.Date)], ["employee_id"]),
            SsTable("products", [SsInt("product_id", "bigint", identity: true), SsVarchar("product_name", 40, false),
                SsInt("category_id", "smallint", nullable: true),
                Ss("unit_price", "decimal(10,2)", TypeFamily.Decimal, precision: 10, scale: 2, nullable: false, def: "0"),
                Ss("discontinued", "bit", TypeFamily.Boolean, nullable: false, def: "0"),
                Ss("is_deleted", "bit", TypeFamily.Boolean, nullable: false, def: "0")],
                ["product_id"], [F("category_id", "categories", "category_id", "FK__products__category_id")]),
            SsTable("Orders", [SsInt("OrderID", identity: true), SsInt("CustomerID"), SsInt("EmployeeID", nullable: true),
                Ss("OrderDate", "datetime2(3)", TypeFamily.DateTime, nullable: false), SsVarchar("ShipCity", 30),
                Ss("CancelledAt", "datetime2(3)", TypeFamily.DateTime)],
                ["OrderID"], [F("CustomerID", "Customers", "CustomerID", "FK__Orders__CustomerID"),
                    F("EmployeeID", "employees", "employee_id", "FK__Orders__EmployeeID")]),
            SsTable("order_items", [SsInt("order_item_id", identity: true), SsInt("order_id"), SsInt("product_id", "bigint"), SsInt("quantity", "smallint")],
                ["order_item_id"], [F("order_id", "Orders", "OrderID", "FK__order_items__order_id"),
                    F("product_id", "products", "product_id", "FK__order_items__product_id")]),
            SsTable("order_details", [SsInt("order_id"), SsInt("product_id", "bigint"), SsInt("quantity", "smallint"),
                Ss("removed_at", "datetime2(3)", TypeFamily.DateTime)],
                ["order_id", "product_id"], [F("order_id", "Orders", "OrderID", "FK__order_details__order_id"),
                    F("product_id", "products", "product_id", "FK__order_details__product_id")]),
            SsTable("shippers", [Ss("shipper_id", "uniqueidentifier", TypeFamily.Uuid, nullable: false, def: "newid()"),
                SsVarchar("company_name", 40, false), SsVarchar("phone", 24)], ["shipper_id"]),
            SsTable("territories", [SsVarchar("TerritoryCode", 20, false), SsVarchar("description", 60, false),
                Ss("shipper_id", "uniqueidentifier", TypeFamily.Uuid)], ["TerritoryCode"],
                [F("shipper_id", "shippers", "shipper_id", "FK__territories__shipper_id")]),
            SsTable("product_sales", [SsInt("product_id", "bigint"), SsVarchar("product_name", 40, false), SsInt("units_sold")], view: true),
        ]);
    }

    /// <summary>Every SQL Server type of the family table, a rowversion and a computed column, and the key forms.</summary>
    private static DatabaseSchema SqlServerTypes() => new([
        SsTable("type_samples", [
            SsInt("id", identity: true),
            SsInt("a", "tinyint"),
            Ss("b", "money", TypeFamily.Decimal, precision: 19, scale: 4),
            Ss("c", "bit", TypeFamily.Boolean, nullable: false),
            Ss("d", "nvarchar(max)", TypeFamily.Text),
            Ss("e", "nchar(4)", TypeFamily.Text, 4),
            Ss("f", "datetimeoffset(3)", TypeFamily.DateTime),
            Ss("g", "float", TypeFamily.Real),
            Ss("h", "rowversion", TypeFamily.Binary, generated: true),
            Ss("small_price", "smallmoney", TypeFamily.Decimal, precision: 10, scale: 4),
            Ss("ratio", "real", TypeFamily.Real),
            Ss("wide", "decimal(38,10)", TypeFamily.Decimal, precision: 38, scale: 10),
            Ss("exact", "numeric(10,2)", TypeFamily.Decimal, precision: 10, scale: 2, nullable: false),
            SsInt("big", "bigint", nullable: true),
            SsInt("small", "smallint"),
            Ss("note", "nvarchar(40)", TypeFamily.Text, 40),
            Ss("legacy", "text", TypeFamily.Text),
            Ss("legacy_wide", "ntext", TypeFamily.Text),
            Ss("born", "date", TypeFamily.Date),
            Ss("stamp", "datetime", TypeFamily.DateTime, nullable: false),
            Ss("minute", "smalldatetime", TypeFamily.DateTime),
            Ss("at2", "datetime2(7)", TypeFamily.DateTime),
            Ss("clock", "time(3)", TypeFamily.Other),
            Ss("doc", "xml", TypeFamily.Other),
            Ss("blob", "varbinary(max)", TypeFamily.Binary),
            Ss("guid", "uniqueidentifier", TypeFamily.Uuid),
            Ss("total", "money", TypeFamily.Decimal, precision: 19, scale: 4, generated: true),
        ], ["id"]),
        SsTable("stock", [SsInt("stock_id", identity: true), SsInt("qty", "tinyint"),
            Ss("Version", "rowversion", TypeFamily.Binary, nullable: false, generated: true),
            Ss("Total", "money", TypeFamily.Decimal, precision: 19, scale: 4, generated: true)],
            ["stock_id"], triggers: true),
        SsTable("stock_audit", [SsInt("audit_id", identity: true), SsInt("stock_id"), Ss("action", "varchar(10)", TypeFamily.Text, 10, nullable: false)],
            ["audit_id"], [Fk(["stock_id"], "stock", ["stock_id"], "FK__stock_audit__stock_id", "dbo")]),
        SsTable("seq_items", [SsInt("item_id", def: "NEXT VALUE FOR [dbo].[stock_seq]"), Ss("label", "varchar(20)", TypeFamily.Text, 20, nullable: false)],
            ["item_id"]),
        SsTable("levels", [SsInt("level_id", "tinyint"), Ss("label", "varchar(20)", TypeFamily.Text, 20)], ["level_id"]),
        SsTable("level_notes", [SsInt("note_id", "bigint", identity: true), SsInt("level_id", "tinyint")], ["note_id"],
            [Fk(["level_id"], "levels", ["level_id"], "FK__level_notes__level_id", "dbo")]),
        SsTable("cities", [Ss("code", "char(3)", TypeFamily.Text, 3, nullable: false, collation: "SQL_Latin1_General_CP1_CI_AS"),
            Ss("name", "varchar(40)", TypeFamily.Text, 40, nullable: false, collation: "SQL_Latin1_General_CP1_CI_AS")],
            ["code"], indexes: [Unique("UQ__cities__name", "name")]),
        SsTable("codes", [Ss("code", "nvarchar(12)", TypeFamily.Text, 12, nullable: false), Ss("label", "nvarchar(max)", TypeFamily.Text)], ["code"]),
        SsTable("badges", [Ss("badge_id", "uniqueidentifier", TypeFamily.Uuid, nullable: false, def: "newsequentialid()")], ["badge_id"]),
        SsTable("tokens", [Ss("token", "uniqueidentifier", TypeFamily.Uuid, nullable: false)], ["token"]),
    ]);

    private static DatabaseSchema WithSchema(DatabaseSchema schema, string name) => new(schema.Tables.Select(t => t with
    {
        Schema = name,
        ForeignKeys = t.ForeignKeys.Select(f => f with { TargetSchema = name }).ToList(),
    }).ToList());

    private static DatabaseSchema LegacyOrders(bool pg)
    {
        var s = pg ? "public" : "main";
        SchemaColumn Key(string name, string pgNative, string liteNative = "INTEGER") =>
            pg ? Serial(name, pgNative) : Rowid(name);
        SchemaColumn Varchar(string name, int n, bool nullable = true) =>
            pg ? Text(name, $"character varying({n})", n, nullable) : Text(name, $"VARCHAR({n})", n, nullable);
        SchemaColumn Ref(string name, string pgNative, string liteNative, bool nullable) =>
            Int(name, pg ? pgNative : liteNative, nullable);
        SchemaForeignKey F(string col, string table, string target, string name) =>
            Fk([col], table, [target], pg ? name : null, s);
        return new DatabaseSchema([
            Table("categories", [Key("category_id", "smallint"), Varchar("name", 60, false),
                pg ? Text("description", "text", null) : Text("description", "TEXT", null)],
                ["category_id"], indexes: [Unique("categories_name_key", "name")], schema: s),
            Table("Customers", [Key("CustomerID", "integer"), Varchar("CompanyName", 40, false), Varchar("ContactName", 30),
                Varchar("City", 30), Varchar("Country", 15), Int("RowVersion", pg ? "integer" : "INTEGER", false, "1"),
                pg ? Text("CustomerCode", "character(8)", 8) : Text("CustomerCode", "CHAR(8)", 8)],
                ["CustomerID"], schema: s),
            Table("employees", [Key("employee_id", "integer"), Varchar("first_name", 30, false), Varchar("last_name", 30, false),
                Of("hired_on", pg ? "date" : "DATE", TypeFamily.Date)], ["employee_id"], schema: s),
            Table("products", [Key("product_id", "bigint"), Varchar("product_name", 40, false),
                Ref("category_id", "smallint", "SMALLINT", true),
                pg ? Of("unit_price", "numeric(10,2)", TypeFamily.Decimal, false, "0", 10, 2) : Of("unit_price", "REAL", TypeFamily.Real, false, "0"),
                Of("discontinued", pg ? "boolean" : "BOOLEAN", TypeFamily.Boolean, false, pg ? "false" : "0"),
                Of("is_deleted", pg ? "boolean" : "BOOLEAN", TypeFamily.Boolean, false, pg ? "false" : "0")],
                ["product_id"], [F("category_id", "categories", "category_id", "products_category_id_fkey")], schema: s),
            Table("Orders", [Key("OrderID", "integer"), Ref("CustomerID", "integer", "INTEGER", false), Ref("EmployeeID", "integer", "INTEGER", true),
                Of("OrderDate", pg ? "timestamp without time zone" : "TIMESTAMP", TypeFamily.DateTime, false),
                Varchar("ShipCity", 30), Of("CancelledAt", pg ? "timestamp without time zone" : "TIMESTAMP", TypeFamily.DateTime)],
                ["OrderID"], [F("CustomerID", "Customers", "CustomerID", "Orders_CustomerID_fkey"),
                    F("EmployeeID", "employees", "employee_id", "Orders_EmployeeID_fkey")], schema: s),
            Table("order_items", [Key("order_item_id", "integer"), Ref("order_id", "integer", "INTEGER", false),
                Ref("product_id", "bigint", "BIGINT", false), Ref("quantity", "smallint", "SMALLINT", false)],
                ["order_item_id"], [F("order_id", "Orders", "OrderID", "order_items_order_id_fkey"),
                    F("product_id", "products", "product_id", "order_items_product_id_fkey")], schema: s),
            Table("product_sales", [Ref("product_id", "bigint", "INTEGER", true), Varchar("product_name", 40),
                pg ? Int("units_sold", "bigint", true) : Of("units_sold", "", TypeFamily.Other)], view: true, schema: s),
        ]);
    }

    // ---- goldens and output properties (2.3) ------------------------------------------------------------------------

    private static string GoldenDir([CallerFilePath] string path = "") => Path.Combine(Path.GetDirectoryName(path)!, "golden");

    private static string DiagnosticsText(ImportResult r) => string.Concat(r.Diagnostics.Select(d => d + "\n"));

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Output_equals_the_golden_files(string name)
    {
        var (schema, options) = Cases[name];
        var result = ModelImporter.Import(schema, options);
        var dir = Path.Combine(GoldenDir(), name);
        Assert.Equal(File.ReadAllText(Path.Combine(dir, "app.yaml")), result.AppText);
        Assert.Equal(File.ReadAllText(Path.Combine(dir, "storage.yaml")), result.StorageText);
        Assert.Equal(File.ReadAllText(Path.Combine(dir, "diagnostics.txt")), DiagnosticsText(result));
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void The_formatter_leaves_the_output_unchanged(string name)
    {
        var (schema, options) = Cases[name];
        var result = ModelImporter.Import(schema, options);
        Assert.Equal(result.AppText, ModelFormatter.Format(result.AppText, ModelFileKind.Application));
        Assert.Equal(result.StorageText, ModelFormatter.Format(result.StorageText, ModelFileKind.Storage));
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void The_output_builds_without_errors(string name)
    {
        var (schema, options) = Cases[name];
        var result = ModelImporter.Import(schema, options);
        var root = Path.Combine(Path.GetTempPath(), "karu-import-test-" + Guid.NewGuid().ToString("N"));
        _temp.Add(root);
        Directory.CreateDirectory(Path.Combine(root, "features", "f"));
        Directory.CreateDirectory(Path.Combine(root, "infra", "storage"));
        File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: imported\nlabel: Imported\nfeatures: [f]\n");
        File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), options.Dialect switch
        {
            Pg => "default: { dialect: postgresql, connectionEnv: KARU_TEST_IMPORT, platformSchema: karu_platform }\n",
            Mssql => "default: { dialect: sqlserver, connectionEnv: KARU_TEST_IMPORT, platformSchema: karu_platform }\n",
            _ => "default: { dialect: sqlite, file: data/imported.db }\n",
        });
        File.WriteAllText(Path.Combine(root, "features", "f", "f.app.yaml"), result.AppText);
        File.WriteAllText(Path.Combine(root, "infra", "storage", "f.yaml"), result.StorageText);
        var build = MetamodelBuilder.Build(root, DialectLimits.Known);
        Assert.False(build.HasErrors, string.Join(Environment.NewLine, build.Diagnostics));
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Tables_in_another_order_give_identical_output(string name)
    {
        var (schema, options) = Cases[name];
        var expected = ModelImporter.Import(schema, options);
        // Tables, foreign keys and indexes are unordered in the database; columns are not (their order is the field order).
        var shuffled = new DatabaseSchema(schema.Tables.Reverse().Select(t => t with
        {
            ForeignKeys = t.ForeignKeys.Reverse().ToList(),
            Indexes = t.Indexes.Reverse().ToList(),
        }).ToList());
        var actual = ModelImporter.Import(shuffled, options);
        Assert.Equal(expected.AppText, actual.AppText);
        Assert.Equal(expected.StorageText, actual.StorageText);
        Assert.Equal(expected.Entities, actual.Entities);
        Assert.Equal(expected.Diagnostics, actual.Diagnostics);
    }

    // ---- explicit assertions ---------------------------------------------------------------------------------------

    private static ImportResult Run(string caseName) => ModelImporter.Import(Cases[caseName].Schema, Cases[caseName].Options);

    private static IEnumerable<string> Lines(ImportResult r) => r.Diagnostics.Select(d => d.ToString());

    [Fact]
    public void Identity_default_and_assigned_keys()
    {
        var r = Run("keys-postgresql");
        Assert.Contains("    id: { column: widget_id, generate: identity, type: integer }\n", r.StorageText);
        Assert.Contains("    id: { column: gadget_id, generate: default, type: bigint }\n", r.StorageText);
        var regions = Section(r.StorageText, "Regions");
        Assert.Contains("id: { column: region_id, type: integer }", regions);
        Assert.DoesNotContain("generate", regions);
        Assert.DoesNotContain("readOnly", regions);
        Assert.Contains("  Regions:\n    id: { type: int, assigned: true }\n    fields:\n", r.AppText);
        Assert.DoesNotContain(Lines(r), l => l.StartsWith("warning: regions.region_id:"));
    }

    // Review finding 4: a constant default gives every created row the same key, so the key counts as assigned.
    [Theory]
    [InlineData("0")]
    [InlineData("'7'::integer")]
    [InlineData("(-1)")]
    public void A_key_with_a_constant_default_is_assigned_and_writable(string def)
    {
        var schema = new DatabaseSchema([Table("codes", [Int("code_id", def: def), Text("label", "text", null)], ["code_id"])]);
        var r = ModelImporter.Import(schema, Opts("postgresql"));
        Assert.Contains("    id: { column: code_id, type: integer }\n", r.StorageText);
        Assert.DoesNotContain("readOnly", r.StorageText);
        Assert.DoesNotContain("generate", r.StorageText);
        Assert.Contains("  Codes:\n    id: { type: int, assigned: true }\n    fields:\n", r.AppText);
        Assert.Empty(r.Diagnostics);
    }

    [Theory]
    [InlineData("nextval('codes_code_id_seq'::regclass)")]
    [InlineData("(random() * 1000)::bigint")]
    [InlineData("(abs(random()))")]
    public void A_key_whose_default_calls_a_function_is_generated_by_default(string def)
    {
        var schema = new DatabaseSchema([Table("codes", [Int("code_id", def: def), Text("label", "text", null)], ["code_id"])]);
        var r = ModelImporter.Import(schema, Opts("postgresql"));
        Assert.Contains("    id: { column: code_id, generate: default, type: integer }\n", r.StorageText);
        Assert.DoesNotContain("readOnly", r.StorageText);
    }

    // Review finding 1 at the key: a SQLite POINT column has INTEGER affinity but holds text.
    [Fact]
    public void A_sqlite_key_or_view_column_that_holds_text_is_not_an_integer_key()
    {
        var schema = new DatabaseSchema([
            Table("places", [Int("place", "POINT"), Text("label", "TEXT", null)], ["place"], schema: "main"),
            Table("place_view", [Int("spot", "POINT", nullable: true), Int("place_id", "INTEGER", nullable: true)], view: true, schema: "main"),
        ]);
        var r = ModelImporter.Import(schema, Opts("sqlite"));
        Assert.Equal(["PlaceView"], r.Entities);
        Assert.Contains("    id: { column: place_id }\n", r.StorageText);
        Assert.Contains("    ignore: [spot]\n", r.StorageText);
        Assert.Contains("warning: places.place: key 'place' has type 'POINT', which is not supported; the table is left out", Lines(r));
    }

    [Fact]
    public void Sqlite_keys_carry_no_physical_type()
    {
        var r = Run("keys-sqlite");
        Assert.Contains("    id: { column: widget_id, generate: identity }\n", r.StorageText);
        Assert.Contains("    id: { column: region_id }\n", r.StorageText);
        Assert.DoesNotContain("type: INT", r.StorageText);
    }

    [Fact]
    public void Uuid_and_string_keys_are_imported_and_keyless_tables_are_left_out()
    {
        var r = Run("keys-postgresql");
        Assert.Contains("Documents", r.Entities);
        Assert.Contains("Countries", r.Entities);
        Assert.DoesNotContain("AuditLog", r.Entities);
        var lines = Lines(r).ToList();
        Assert.DoesNotContain(lines, l => l.Contains("add-record-keys"));
        Assert.DoesNotContain(lines, l => l.Contains("add-composite-keys"));
        Assert.Contains(lines, l => l.StartsWith("warning: audit_log:") && l.Contains("no column identifies one row"));
    }

    // Scenario "Composite key with no referencing table".
    [Theory]
    [InlineData("composite-keys-postgresql")]
    [InlineData("composite-keys-sqlite")]
    public void An_unreferenced_composite_key_is_written_as_key_in_key_column_order(string name)
    {
        var r = Run(name);
        var details = AppSection(r, "OrderDetails");
        Assert.Contains("    key: [order, product]\n", details);
        Assert.Contains("      order: Orders\n", details);
        Assert.Contains("      product: Products\n", details);
        Assert.DoesNotContain("    id:", details);
        Assert.DoesNotContain("readOnly", Section(r.StorageText, "OrderDetails"));
        Assert.DoesNotContain("    id:", Section(r.StorageText, "OrderDetails"));
        Assert.Contains("    key: [line, region", AppSection(r, "Memberships"));
        Assert.DoesNotContain(Lines(r), l => l.StartsWith("warning: order_details:") || l.StartsWith("warning: memberships:"));
    }

    [Fact]
    public void Composite_key_parts_are_required_references_or_plain_int_and_string_fields()
    {
        var r = Run("composite-keys-postgresql");
        var m = AppSection(r, "Memberships");
        Assert.Contains("    key: [line, region, doc]\n", m);
        Assert.Contains("      region: { type: string, required: true, max: 2 }\n", m);
        Assert.Contains("      doc: Documents\n", m);
        Assert.Contains("      line: int\n", m);
        Assert.Contains("      note: string?\n", m);
        // a date column cannot be a key part: left out with a warning
        Assert.DoesNotContain("Flags", r.Entities);
        Assert.DoesNotContain("Tokens", r.Entities);
        Assert.Contains(Lines(r), l => l.StartsWith("warning: tokens.token:") && l.Contains("uuid"));
        Assert.Contains(Lines(r), l => l.StartsWith("warning: flags.on_day:") && l.Contains("cannot be a key part"));
    }

    // Scenarios "Composite key that is itself referenced" and "Reference to a composite-keyed table".
    [Theory]
    [InlineData("composite-keys-postgresql")]
    [InlineData("composite-keys-sqlite")]
    public void A_referenced_composite_key_stays_read_only_and_the_foreign_key_becomes_plain_fields(string name)
    {
        var r = Run(name);
        Assert.Contains("    readOnly: true", Section(r.StorageText, "StockLevels"));
        var notes = AppSection(r, "StockNotes");
        Assert.Contains("      warehouseId: int\n", notes);
        Assert.Contains("      sku: { type: string, required: true, max: 12 }\n", notes);
        Assert.DoesNotContain("StockLevels", notes);
        var lines = Lines(r).ToList();
        Assert.Contains(lines, l => l.StartsWith("warning: stock_levels:") && l.Contains("cannot be referenced") && l.Contains("stock_notes"));
        Assert.Contains(lines, l => l.StartsWith("warning: stock_notes.warehouse_id:") && l.Contains("stock_levels") && l.Contains("composite key"));
        Assert.Contains(lines, l => l.StartsWith("warning: stock_notes.sku:") && l.Contains("stock_levels") && l.Contains("composite key"));
    }


    // ---- SQL Server (add-sqlserver-existing-databases 4.3, 4.4) ----------------------------------------------------

    [Fact]
    public void Sqlserver_storage_is_written_with_declared_key_types_and_datetime2_with_its_size()
    {
        var r = Run("legacy-orders-sqlserver");
        Assert.StartsWith("dialect: sqlserver\n", r.StorageText);
        var orders = Section(r.StorageText, "Orders");
        Assert.Contains("    id: { column: OrderID, generate: identity, type: int }\n", orders);
        Assert.Contains("      orderDate: { column: OrderDate, type: datetime2(3) }\n", orders);
        Assert.Contains("      customer: { column: CustomerID, type: int }\n", orders);
        Assert.Contains("      customerCode: { column: CustomerCode, type: char(8) }", Section(r.StorageText, "Customers"));
        Assert.Contains("    id: { column: product_id, generate: identity, type: bigint }\n", Section(r.StorageText, "Products"));
        Assert.Contains("    id: { column: shipper_id, generate: default }\n", Section(r.StorageText, "Shippers"));
        Assert.Contains("    id: { column: category_id, generate: identity, type: smallint }\n", Section(r.StorageText, "Categories"));
    }

    [Fact]
    public void Generated_columns_are_ignored_with_a_note_and_never_make_the_entity_read_only()
    {
        var r = Run("sqlserver-types");
        var stock = Section(r.StorageText, "Stock");
        Assert.Contains("    ignore: [Version, Total]", stock);
        Assert.DoesNotContain("readOnly", stock);
        Assert.Contains("  Stock:\n    fields:\n      qty: int\n", r.AppText);
        var lines = Lines(r).ToList();
        Assert.Contains("note: stock.Version: column 'Version' is generated by the database; it is ignored", lines);
        Assert.Contains("note: stock.Total: column 'Total' is generated by the database; it is ignored", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("warning: stock."));
    }

    [Fact]
    public void A_generated_column_that_is_not_null_is_not_required_and_a_float_column_is_ignored_with_a_warning()
    {
        var schema = new DatabaseSchema([SsTable("stock", [SsInt("stock_id", identity: true),
            Ss("Version", "rowversion", TypeFamily.Binary, nullable: false, generated: true)], ["stock_id"])]);
        var r = ModelImporter.Import(schema, Opts(Mssql));
        Assert.DoesNotContain("readOnly", r.StorageText);
        Assert.Equal(["note: stock.Version: column 'Version' is generated by the database; it is ignored"], Lines(r));
        var floats = Run("sqlserver-types");
        Assert.Contains("warning: type_samples.g: column 'g' has floating-point type 'float'; it is ignored", Lines(floats));
    }

    [Theory]
    [InlineData("NEXT VALUE FOR [dbo].[stock_seq]")]
    [InlineData("next value for dbo.stock_seq")]
    [InlineData("newid()")]
    [InlineData("newsequentialid()")]
    public void A_sqlserver_key_default_that_generates_a_value_is_generate_default(string def)
    {
        var schema = new DatabaseSchema([SsTable("t", [SsInt("t_id", def: def), Ss("v", "varchar(5)", TypeFamily.Text, 5)], ["t_id"])]);
        var r = ModelImporter.Import(schema, Opts(Mssql));
        Assert.Contains("    id: { column: t_id, generate: default, type: int }\n", r.StorageText);
        Assert.DoesNotContain("readOnly", r.StorageText);
        Assert.DoesNotContain("sequence", r.StorageText);
    }

    [Fact]
    public void Only_an_identity_key_is_identity_and_a_constant_default_is_assigned_on_sqlserver()
    {
        var schema = new DatabaseSchema([
            SsTable("a", [SsInt("a_id", identity: true)], ["a_id"]),
            SsTable("b", [SsInt("b_id", def: "0")], ["b_id"]),
        ]);
        var r = ModelImporter.Import(schema, Opts(Mssql));
        Assert.Contains("    id: { column: a_id, generate: identity, type: int }\n", r.StorageText);
        Assert.Contains("    id: { column: b_id, type: int }\n", r.StorageText);
        Assert.Contains("  B:\n    id: { type: int, assigned: true }\n", r.AppText);
    }

    [Fact]
    public void A_sqlserver_schema_option_is_written_to_every_entry()
    {
        var r = ModelImporter.Import(LegacyOrdersSqlServer(), Opts(Mssql, "dbo"));
        Assert.Contains("    schema: dbo\n    table: Orders\n", r.StorageText);
        Assert.Equal(10, r.Entities.Count);
    }


    private static string AppSection(ImportResult r, string entity) => Section(r.AppText, entity);

    // Scenarios "Uuid key with a default" and the uuid key without one.
    [Fact]
    public void A_uuid_key_with_a_function_default_is_generated_by_default_and_one_without_is_assigned()
    {
        var r = Run("keys-uuid-string-postgresql");
        Assert.StartsWith("  Shippers:\n    id: uuid\n    fields:", AppSection(r, "Shippers"));
        Assert.Contains("    id: { column: shipper_id, generate: default }\n", Section(r.StorageText, "Shippers"));
        Assert.StartsWith("  Tokens:\n    id: { type: uuid, assigned: true }\n    fields:", AppSection(r, "Tokens"));
        var tokens = Section(r.StorageText, "Tokens");
        Assert.Contains("    id: { column: token }\n", tokens);
        Assert.DoesNotContain("readOnly", tokens);
        Assert.DoesNotContain("generate", tokens);
    }

    // Scenario "String key": char(2), varchar(20), text (max 255 plus the warning).
    [Fact]
    public void String_keys_carry_their_length_and_text_keys_get_max_255_and_a_warning()
    {
        var r = Run("keys-uuid-string-postgresql");
        Assert.StartsWith("  Countries:\n    id: { type: string, assigned: true, max: 2 }\n", AppSection(r, "Countries"));
        Assert.Contains("    id: { column: code, type: character(2) }\n", Section(r.StorageText, "Countries"));
        Assert.StartsWith("  Territories:\n    id: { type: string, assigned: true, max: 20 }\n", AppSection(r, "Territories"));
        Assert.Contains("    id: { column: TerritoryCode }\n", Section(r.StorageText, "Territories"));
        Assert.StartsWith("  Notes:\n    id: { type: string, assigned: true, max: 255 }\n", AppSection(r, "Notes"));
        Assert.Contains("warning: notes.note_key: review max of the string key note_key", Lines(r));
        Assert.DoesNotContain(Lines(r), l => l.StartsWith("warning: countries.") || l.StartsWith("warning: territories.") || l.StartsWith("warning: cities."));

        var lite = Run("keys-uuid-string-sqlite");
        Assert.StartsWith("  Countries:\n    id: { type: string, assigned: true, max: 2 }\n", AppSection(lite, "Countries"));
        Assert.Contains("    id: { column: code, type: CHAR(2) }", Section(lite.StorageText, "Countries"));
        Assert.StartsWith("  Territories:\n    id: { type: string, assigned: true, max: 20 }\n", AppSection(lite, "Territories"));
        Assert.Contains("    id: { column: TerritoryCode }\n", Section(lite.StorageText, "Territories"));
        Assert.StartsWith("  Shippers:\n    id: { type: string, assigned: true, max: 255 }\n", AppSection(lite, "Shippers"));
        Assert.Contains("warning: shippers.shipper_id: review max of the string key shipper_id", Lines(lite));
    }

    // Scenario "Key of an unsupported type".
    [Fact]
    public void A_timestamp_key_is_left_out_with_a_warning_on_both_dialects()
    {
        var r = Run("keys-uuid-string-postgresql");
        Assert.DoesNotContain("Snapshots", r.Entities);
        Assert.Contains("warning: snapshots.taken_at: timestamp key 'taken_at' (type 'timestamp without time zone') cannot be mapped; the table is left out", Lines(r));
        var lite = Run("keys-uuid-string-sqlite");
        Assert.DoesNotContain("Snapshots", lite.Entities);
        Assert.Contains("warning: snapshots.taken_at: timestamp key 'taken_at' (type 'TIMESTAMP') cannot be mapped; the table is left out", Lines(lite));
    }

    // Scenario "Territory references a shipper", and a reference to a string key; a column of another type is not one.
    [Fact]
    public void A_foreign_key_to_a_uuid_or_string_keyed_table_becomes_a_reference()
    {
        var r = Run("keys-uuid-string-postgresql");
        Assert.Contains("      shipper: Shippers?\n", AppSection(r, "Territories"));
        Assert.Contains("      shipper: shipper_id", Section(r.StorageText, "Territories"));
        Assert.Contains("      country: Countries\n", AppSection(r, "Cities"));
        Assert.Contains("      country: { column: country, type: character(2) }", Section(r.StorageText, "Cities"));
        Assert.Contains("      shipper: Shippers?\n", AppSection(r, "Mixed"));
        Assert.Contains("      country: int?\n", AppSection(r, "Mixed"));
        Assert.Contains("warning: mixed.country: foreign key is not a reference: column 'country' is not a string", Lines(r));

        var lite = Run("keys-uuid-string-sqlite");
        Assert.Contains("      shipper: Shippers?\n", AppSection(lite, "Territories"));
        Assert.Contains("      shipper: shipper_id", Section(lite.StorageText, "Territories"));
    }

    // The uuid key of a read-only entity still reads as a uuid.
    [Fact]
    public void A_read_only_entity_keeps_its_uuid_key()
    {
        var r = Run("keys-uuid-string-postgresql");
        Assert.StartsWith("  Vaults:\n    id: uuid\n", AppSection(r, "Vaults"));
        var vaults = Section(r.StorageText, "Vaults");
        Assert.Contains("    id: { column: vault_id }\n", vaults);
        Assert.Contains("readOnly: true", vaults);
    }

    [Fact]
    public void A_table_without_a_primary_key_uses_a_single_integer_unique_index_read_only()
    {
        var r = Run("keys-postgresql");
        var s = Section(r.StorageText, "LegacyCodes");
        Assert.Contains("id: { column: code, type: integer }", s);
        Assert.Contains("readOnly: true", s);
        Assert.Contains(Lines(r), l => l.StartsWith("warning: legacy_codes.code:") && l.Contains("legacy_codes_code_key"));
    }

    [Fact]
    public void Views_are_read_only_and_keyed_by_the_first_integer_column()
    {
        var r = Run("keys-postgresql");
        var s = Section(r.StorageText, "ProductSales");
        Assert.Contains("id: { column: product_id, type: bigint }", s);
        Assert.Contains("readOnly: true", s);
        Assert.Contains("      name: product_name\n", s.Replace("productName", "name"));
        Assert.Contains(Lines(r), l => l.StartsWith("warning: product_sales.product_id:") && l.Contains("identifies one row"));
        Assert.DoesNotContain("NamesView", r.Entities);
        Assert.Contains(Lines(r), l => l.StartsWith("warning: names_view:") && l.Contains("no integer column"));
    }

    [Fact]
    public void A_key_only_table_is_an_entity_with_empty_fields_and_no_columns_block()
    {
        var r = Run("keys-postgresql");
        Assert.Contains("  Tags:\n    fields: {}\n", r.AppText);
        Assert.DoesNotContain("columns", Section(r.StorageText, "Tags"));
    }

    [Fact]
    public void Platform_tables_are_left_out_with_a_note_and_triggers_get_a_note()
    {
        var r = Run("keys-postgresql");
        Assert.DoesNotContain("KaruUser", r.Entities);
        Assert.Contains("note: karu_user: table is a platform table; it is not imported", Lines(r));
        Assert.Contains("note: stock: table has triggers; Karu does not see what the triggers change", Lines(r));
        Assert.Contains("note: sales_view: view has triggers; Karu does not see what the triggers change", Lines(Run("keys-sqlite")));
    }

    [Fact]
    public void Legacy_orders_references_and_types_on_postgresql()
    {
        var r = Run("legacy-orders-postgresql");
        Assert.Contains("      customer: Customers\n", r.AppText);
        Assert.Contains("      employee: Employees?\n", r.AppText);
        Assert.Contains("      category: Categories?\n", r.AppText);
        Assert.Contains("      unitPrice: { type: decimal, precision: 10, scale: 2 }\n", r.AppText);
        Assert.Contains("      discontinued: bool?\n", r.AppText);
        Assert.Contains("      orderDate: datetime\n", r.AppText);
        Assert.Contains("      rowVersion: int?\n", r.AppText);
        Assert.Contains("      name: { type: string, required: true, unique: true, max: 60 }\n", r.AppText);
        Assert.Contains("      category: { column: category_id, type: smallint }\n", r.StorageText);
        Assert.Contains("      customerCode: { column: CustomerCode, type: character(8) }\n", r.StorageText);
        Assert.Contains("      orderDate: { column: OrderDate, type: timestamp }\n", r.StorageText);
        Assert.Contains("    id: { column: OrderID, generate: identity, type: integer }\n", r.StorageText);
        Assert.Contains("    id: { column: product_id, type: bigint }\n", Section(r.StorageText, "ProductSales"));
        Assert.Contains("      unitsSold: int?\n", r.AppText);
        Assert.Equal(["Categories", "Customers", "Employees", "OrderItems", "Orders", "ProductSales", "Products"], r.Entities.OrderBy(e => e, StringComparer.Ordinal));
    }

    [Fact]
    public void Legacy_orders_on_sqlite_has_no_key_types_and_default_decimal()
    {
        var r = Run("legacy-orders-sqlite");
        Assert.Contains("      customer: Customers\n", r.AppText);
        Assert.Contains("      category: Categories?\n", r.AppText);
        Assert.Contains("      category: category_id\n", r.StorageText);
        Assert.DoesNotContain("type: smallint", r.StorageText);
        Assert.Contains("      customerCode: { column: CustomerCode, type: CHAR(8) }\n", r.StorageText);
        Assert.DoesNotContain("type: timestamp", r.StorageText);
        Assert.Contains("      unitPrice: { type: decimal, precision: 15, scale: 2 }\n", r.AppText);
        Assert.Contains(Lines(r), l => l.StartsWith("warning: products.unit_price:") && l.Contains("floating-point"));
        Assert.Contains("    ignore: [units_sold]\n", Section(r.StorageText, "ProductSales"));
    }

    [Fact]
    public void Globs_select_by_name_and_a_glob_matching_nothing_is_a_warning()
    {
        var r = Run("legacy-orders-globs");
        Assert.Equal(["Orders", "OrderItems"], r.Entities);
        Assert.Equal("warning: invoice*: no table or view matches this pattern", r.Diagnostics[0].ToString());
        Assert.Equal(ImportSeverity.Warning, r.Diagnostics[0].Severity);
        Assert.Equal("invoice*", r.Diagnostics[0].Table);
        Assert.Null(r.Diagnostics[0].Column);
    }

    [Fact]
    public void A_foreign_key_to_a_table_outside_the_globs_leaves_a_plain_field()
    {
        var r = Run("legacy-orders-orders-only");
        Assert.Equal(["Orders"], r.Entities);
        Assert.Contains("      customerId: int\n", r.AppText);
        Assert.Contains("      employeeId: int?\n", r.AppText);
        Assert.Contains("warning: Orders.CustomerID: foreign key is not a reference: target `Customers` is not imported", Lines(r));
    }

    [Fact]
    public void Nothing_selected_gives_no_entities()
    {
        var r = ModelImporter.Import(Cases["legacy-orders-postgresql"].Schema, Opts(Pg, null, "invoice*"));
        Assert.Empty(r.Entities);
        Assert.Equal("entities: {}\n", r.AppText);
        Assert.Equal("dialect: postgresql\nentities: {}\n", r.StorageText);
        Assert.Single(r.Diagnostics);
    }

    [Fact]
    public void The_schema_option_writes_schema_on_every_entry()
    {
        var r = Run("legacy-orders-schema");
        Assert.Equal(7, r.Entities.Count);
        Assert.Equal(7, r.StorageText.Split('\n').Count(l => l == "    schema: sales"));
    }

    [Fact]
    public void References_that_cannot_be_made_stay_plain_fields_with_warnings()
    {
        var r = Run("references");
        var lines = Lines(r).ToList();
        Assert.Contains("      parent: Parents\n", r.AppText);
        Assert.Contains("      codeRef: int?\n", r.AppText);
        Assert.Contains("warning: children.code_ref: foreign key is not a reference: it targets column `code`, not the key of `parents`", lines);
        Assert.Contains("warning: children.left_out_id: foreign key is not a reference: target `left_out` is not imported", lines);
        Assert.Contains("warning: children.outside_id: foreign key is not a reference: target `elsewhere` is not imported", lines);
        Assert.Contains("warning: children.pair_a: foreign key is not a reference: it has 2 columns", lines);
        Assert.Contains("warning: children.pair_b: foreign key is not a reference: it has 2 columns", lines);
        Assert.Contains("      pairA: int?\n", r.AppText);
        Assert.Contains("      pairB: int?\n", r.AppText);
        Assert.Contains("      boss: Children?\n", r.AppText);
        Assert.Contains("      twin: Children?\n", r.AppText);
        Assert.Contains("warning: children.twin_id: foreign key is not a reference: column 'twin_id' is already a reference to `children`", lines);
        Assert.Contains("warning: children.child_id: foreign key is not a reference: the column is the key of this entity", lines);
    }

    [Fact]
    public void Fields_unique_ignored_and_unusable_columns()
    {
        var r = Run("fields");
        var lines = Lines(r).ToList();
        Assert.Contains("      code: { type: string, required: true, unique: true, max: 12 }\n", r.AppText);
        Assert.Contains("      title: { type: string, required: true, max: 60 }\n", r.AppText);
        Assert.Contains("      born: date?\n", r.AppText);
        Assert.Contains("      price: { type: decimal, precision: 10, scale: 2 }\n", r.AppText);
        Assert.Contains("      fixed: { type: string, max: 8 }\n", r.AppText);
        Assert.Contains("      fixed: { column: fixed, type: character(8) }\n", r.StorageText);
        Assert.Contains("      stamp: { column: stamp, type: timestamp }\n", r.StorageText);
        Assert.Contains("      id2: int?\n", r.AppText);
        Assert.Contains("      deletedAt2: int?\n", r.AppText);
        Assert.DoesNotContain("2020", r.AppText + r.StorageText.Replace("2020_sales", ""));
        Assert.Contains("    ignore: [payload, secret, open_ended]\n", r.StorageText);
        Assert.DoesNotContain("bad name", r.StorageText);
        Assert.DoesNotContain("karu_flag", r.StorageText);
        Assert.Contains(lines, l => l.StartsWith("warning: sample_rows.payload:") && l.Contains("jsonb"));
        Assert.Contains(lines, l => l.StartsWith("warning: sample_rows.bad name:"));
        Assert.Contains(lines, l => l.StartsWith("warning: sample_rows.karu_flag:") && l.Contains("karu_"));
        Assert.Contains(lines, l => l.StartsWith("warning: sample_rows.secret:") && l.Contains("read-only"));
        Assert.Contains("readOnly: true", Section(r.StorageText, "SampleRows"));
        Assert.Contains("warning: sample_rows.id: name 'id' is reserved; named 'id2'", lines);
        Assert.Contains("warning: order_items: name 'OrderItems' is already used by 'OrderItems'; named 'OrderItems2'", lines);
        Assert.Contains(lines, l => l.StartsWith("warning: 2020_sales: table is left out:"));
        Assert.Contains(lines, l => l.StartsWith("warning: sample_rows.2020_total:") && l.Contains("left unlisted"));
    }

    [Fact]
    public void Names_that_would_read_as_yaml_scalars_are_quoted()
    {
        var r = Run("fields");
        Assert.Contains("  'Null':\n", r.AppText);
        Assert.Contains("      'true': int?\n", r.AppText);
        Assert.Contains("    table: 'null'\n", r.StorageText);
    }

    [Fact]
    public void Sqlite_floating_and_unsupported_columns()
    {
        var r = Run("fields-sqlite");
        Assert.Contains("      amount: { type: decimal, precision: 15, scale: 2 }\n", r.AppText);
        Assert.Contains("      exact: { type: decimal, precision: 10, scale: 2 }\n", r.AppText);
        Assert.Contains("    ignore: [guid, units]\n", r.StorageText);
        Assert.Contains("      fixed: { column: fixed, type: CHAR(8) }\n", r.StorageText);
    }

    [Fact]
    public void An_unknown_dialect_is_an_argument_exception()
    {
        Assert.Throws<ArgumentException>(() => ModelImporter.Import(new DatabaseSchema([]), Opts("oracle")));
    }

    /// <summary>The storage lines of one entity.</summary>
    private static string Section(string storage, string entity)
    {
        var lines = storage.Split('\n').ToList();
        var start = lines.IndexOf($"  {entity}:");
        Assert.True(start >= 0, $"no entry {entity}");
        var end = lines.FindIndex(start + 1, l => l.Length > 2 && l[2] != ' ');
        return string.Join('\n', lines.Skip(start).Take((end < 0 ? lines.Count : end) - start));
    }
}
