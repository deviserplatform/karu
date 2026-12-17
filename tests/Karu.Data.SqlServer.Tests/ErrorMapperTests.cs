using System.Data.Common;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "SQL Server unique and foreign key violations mapped" and "Trailing spaces in SQL Server comparisons"
/// (design D8). The parser tests use the messages of a real server (SQL Server 2022), word for word, and need none.</summary>
public class ErrorMapperTests
{
    // Captured from the test server; only the schema name is shortened.
    private const string UniqueIndex =
        "Cannot insert duplicate key row in object 't_0c2abb9943594c8780f30d9abb316206.tt' with unique index 'ux_tt_sku'. The duplicate key value is (A ).\nThe statement has been terminated.";
    private const string PrimaryKey =
        "Violation of PRIMARY KEY constraint 'pk_tt'. Cannot insert duplicate key in object 't_0c2abb9943594c8780f30d9abb316206.tt'. The duplicate key value is (1).\nThe statement has been terminated.";
    private const string UniqueConstraint =
        "Violation of UNIQUE KEY constraint 'uq_tt_u'. Cannot insert duplicate key in object 't_0c2abb9943594c8780f30d9abb316206.tt'. The duplicate key value is (u1).\nThe statement has been terminated.";
    private const string ForeignKeyInsert =
        "The INSERT statement conflicted with the FOREIGN KEY SAME TABLE constraint \"fk_tt_ref\". The conflict occurred in database \"karu\", table \"t_0c2abb9943594c8780f30d9abb316206.tt\", column 'id'.\nThe statement has been terminated.";
    private const string ReferenceDelete =
        "The DELETE statement conflicted with the SAME TABLE REFERENCE constraint \"fk_tt_ref\". The conflict occurred in database \"karu\", table \"t_0c2abb9943594c8780f30d9abb316206.tt\", column 'ref'.\nThe statement has been terminated.";
    private const string CheckInsert =
        "The INSERT statement conflicted with the CHECK constraint \"ck_tt_n\". The conflict occurred in database \"karu\", table \"t_0c2abb9943594c8780f30d9abb316206.tt\", column 'n'.\nThe statement has been terminated.";

    [Theory]
    [InlineData(UniqueIndex, "ux_tt_sku", "tt")]
    [InlineData(PrimaryKey, "pk_tt", "tt")]
    [InlineData(UniqueConstraint, "uq_tt_u", "tt")]
    public void The_parser_reads_the_constraint_and_the_table_of_a_duplicate_key_message(string message, string constraint, string table)
    {
        Assert.Equal(constraint, SqlServerErrorMapper.ParseConstraint(message));
        Assert.Equal(table, SqlServerErrorMapper.ParseTable(message));
    }

    [Theory]
    [InlineData(ForeignKeyInsert, true)]
    [InlineData(ReferenceDelete, true)]
    [InlineData("The DELETE statement conflicted with the REFERENCE constraint \"fk_a_b\". The conflict occurred in database \"karu\", table \"dbo.a\", column 'b'.", true)]
    [InlineData("The UPDATE statement conflicted with the COLUMN FOREIGN KEY constraint \"fk_a_b\". The conflict occurred in database \"karu\", table \"dbo.a\", column 'b'.", true)]
    [InlineData(CheckInsert, false)]
    [InlineData("The INSERT statement conflicted with the COLUMN CHECK constraint \"ck_a_b\". The conflict occurred in database \"karu\", table \"dbo.a\", column 'b'.", false)]
    [InlineData("Something else entirely, with a FOREIGN KEY in the text.", false)]
    public void The_parser_tells_a_foreign_key_conflict_from_a_check(string message, bool foreignKey) =>
        Assert.Equal(foreignKey, SqlServerErrorMapper.IsForeignKeyConflict(message));

    [Fact]
    public void The_parser_returns_null_for_text_without_a_constraint_or_object()
    {
        Assert.Null(SqlServerErrorMapper.ParseConstraint("Incorrect syntax near 'x'."));
        Assert.Null(SqlServerErrorMapper.ParseTable("Incorrect syntax near 'x'."));
    }

    private sealed class OtherDbException(string message) : DbException(message);

    [Fact]
    public void An_exception_of_another_driver_is_not_mapped()
    {
        var mapper = new SqlServerErrorMapper();
        Assert.Null(mapper.TryMapUnique(new OtherDbException("duplicate key"), G5Models.Product()));
        Assert.False(mapper.TryMapForeignKey(new OtherDbException("FOREIGN KEY")));
    }

    private static readonly EntityDef Brand = G5Models.Brand();
    private static readonly EntityDef Product = G5Models.Product();

    private static RecordService Setup(TestDb db, params EntityDef[] more)
    {
        using (var c = db.Open()) G5Models.CreateTables(db.Provider, c, [Brand, Product, .. more]);
        return new RecordService(db.Provider, G5Models.Model([Brand, Product, .. more]));
    }

    private static long NewBrand(RecordService service) =>
        Assert.IsType<long>(service.Create(Brand, G5Models.Body(("name", "Acme"))).Record!["id"]);

    private static CreateResult NewProduct(RecordService service, long brand, string sku) =>
        service.Create(Product, G5Models.Body(("sku", sku), ("name", "TV"), ("brand", brand), ("price", "10.00")));

    private static string Errors(IEnumerable<FieldError> errors) => string.Join("; ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));

    [DbFact]
    public void Duplicate_sku_is_a_unique_violation_on_sku()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var brand = NewBrand(service);
        Assert.True(NewProduct(service, brand, "TV-55-OLED").IsValid);
        var duplicate = NewProduct(service, brand, "TV-55-OLED");
        Assert.Equal("sku:unique:Sku is already used.", Errors(duplicate.Errors));

        // The provider maps the raw error itself.
        using var c = db.Open();
        var raw = Assert.ThrowsAny<DbException>(() => Exec(c, $"INSERT INTO catalogue_product (sku, name, brand_id, price) VALUES (N'TV-55-OLED', N'x', {brand}, 1)"));
        Assert.Equal("sku", db.Provider.Errors.TryMapUnique(raw, Product));
        Assert.False(db.Provider.Errors.TryMapForeignKey(raw));
        // Rows of another table are not this entity's.
        Assert.Null(db.Provider.Errors.TryMapUnique(raw, Brand));
    }

    [DbFact]
    public void A_soft_deleted_sku_can_be_used_again()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var brand = NewBrand(service);
        var first = NewProduct(service, brand, "TV-55-OLED");
        Assert.True(service.Delete(Product, (long)first.Record!["id"]!).IsDeleted);
        var again = NewProduct(service, brand, "TV-55-OLED");
        Assert.True(again.IsValid, Errors(again.Errors));
        Assert.NotEqual(first.Record["id"], again.Record!["id"]);
        Assert.Equal("sku:unique:Sku is already used.", Errors(NewProduct(service, brand, "TV-55-OLED").Errors));
    }

    [DbFact]
    public void A_duplicate_assigned_string_id_is_a_unique_violation_on_id()
    {
        using var db = new TestDb();
        var territory = G5Models.Territory();
        var service = Setup(db, territory);
        Assert.True(service.Create(territory, G5Models.Body(("id", "A-1"), ("name", "First"))).IsValid);
        // The service checks the key first; the database says the same when a concurrent insert gets past that check.
        var duplicate = service.Create(territory, G5Models.Body(("id", "A-1"), ("name", "Second")));
        Assert.Equal("id", Assert.Single(duplicate.Errors).Field);
        Assert.Equal("unique", duplicate.Errors[0].Code);

        using var c = db.Open();
        var raw = Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (id, name) VALUES (N'A-1', N'x')"));
        Assert.Equal("id", db.Provider.Errors.TryMapUnique(raw, territory));
        Assert.False(db.Provider.Errors.TryMapForeignKey(raw));
    }

    [DbFact]
    public void A_foreign_key_violation_is_mapped_for_a_write_of_an_unknown_reference_and_a_delete_of_a_referenced_row()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var brand = NewBrand(service);
        Assert.True(NewProduct(service, brand, "A").IsValid);
        using var c = db.Open();

        var insert = Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO catalogue_product (sku, name, brand_id, price) VALUES (N'B', N'x', 999, 1)"));
        Assert.True(db.Provider.Errors.TryMapForeignKey(insert));
        Assert.Null(db.Provider.Errors.TryMapUnique(insert, Product));

        var delete = Assert.ThrowsAny<DbException>(() => Exec(c, "DELETE FROM catalogue_brand"));
        Assert.True(db.Provider.Errors.TryMapForeignKey(delete));
        Assert.Null(db.Provider.Errors.TryMapUnique(delete, Brand));
    }

    [DbFact]
    public void A_check_violation_is_not_mapped()
    {
        using var db = new TestDb();
        var territory = G5Models.Territory();
        Setup(db, territory);
        using var c = db.Open();
        // The string id carries CHECK (DATALENGTH("id") > 0).
        var raw = Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (id, name) VALUES (N'', N'x')"));
        Assert.Contains("CHECK constraint", raw.Message);
        Assert.False(db.Provider.Errors.TryMapForeignKey(raw));
        Assert.Null(db.Provider.Errors.TryMapUnique(raw, territory));
    }

    [DbFact]
    public void A_unique_value_differing_by_a_trailing_space_is_a_duplicate_and_stored_values_keep_their_spaces()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var brand = NewBrand(service);
        var first = NewProduct(service, brand, "A");
        Assert.True(first.IsValid);
        var second = NewProduct(service, brand, "A ");
        Assert.Equal("sku:unique:Sku is already used.", Errors(second.Errors));
        Assert.Equal("A", service.Get(Product, (long)first.Record!["id"]!)!["sku"]);

        // A value that carries a trailing space is stored as given, and 'contains' still sees the space.
        var spaced = NewProduct(service, brand, "B ");
        Assert.True(spaced.IsValid, Errors(spaced.Errors));
        Assert.Equal("B ", service.Get(Product, (long)spaced.Record!["id"]!)!["sku"]);
        using var c = db.Open();
        Assert.Equal(2, Scalar(c, "SELECT DATALENGTH(sku) / 2 FROM catalogue_product WHERE sku = N'B '"));
    }
}
