using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Storage rules of add-storage-mapping group 4 (design D4 and D6): binding, names, completeness, columns, tables,
/// dialect, key generation, managed overrides and delete strategies. Each fixture storage-rule-* is the same valid base
/// model with one change; the fixture's expected.txt (checked by ModelLoaderTests) pins the full set of diagnostics.</summary>
public class StorageRuleTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    // 4.1 binding, names, completeness
    [Theory]
    [InlineData("storage-rule-managed-override", "infra/storage/sales.yaml", 44, 5, Codes.ManagedOverride, "a managed entity keeps its derived names; 'table' needs 'mode: mapped'")]
    [InlineData("storage-rule-unknown-entity", "infra/storage/sales.yaml", 42, 3, Codes.StorageBinding, "the 'sales' feature declares no entity 'Invoice'")]
    [InlineData("storage-rule-unknown-field", "infra/storage/sales.yaml", 25, 7, Codes.StorageBinding, "'Order' has no field 'shipDate'")]
    [InlineData("storage-rule-computed-field", "infra/storage/sales.yaml", 41, 7, Codes.StorageBinding, "field 'total' is computed and has no column")]
    [InlineData("storage-rule-field-missing", "infra/storage/sales.yaml", 3, 3, Codes.StorageIncomplete, "mapped entity 'Customer': field 'city' has no column")]
    [InlineData("storage-rule-part-missing", "infra/storage/sales.yaml", 3, 3, Codes.StorageIncomplete, "mapped entity 'Customer': part 'billing.city' has no column")]
    [InlineData("storage-rule-table-and-id-missing", "infra/storage/sales.yaml", 42, 3, Codes.StorageIncomplete, "mapped entity 'Product': 'table' is missing")]
    [InlineData("storage-rule-table-and-id-missing", "infra/storage/sales.yaml", 42, 3, Codes.StorageIncomplete, "mapped entity 'Product': 'id' is missing")]
    [InlineData("storage-rule-child-without-owner", "infra/storage/sales.yaml", 26, 3, Codes.StorageIncomplete, "mapped entity 'OrderNote': the owner column is missing")]
    [InlineData("storage-rule-reserved-prefix", "infra/storage/sales.yaml", 5, 12, Codes.MappedName, "the 'karu_' prefix is reserved for the platform")]
    [InlineData("storage-rule-name-with-dot", "infra/storage/sales.yaml", 5, 12, Codes.MappedName, "a dot is not allowed; the schema goes in 'schema'")]
    // 4.2 columns, tables, dialect, keys, delete
    [InlineData("storage-rule-column-twice", "infra/storage/sales.yaml", 24, 17, Codes.ColumnTwice, "column 'CustomerID' is already mapped to 'customer'")]
    [InlineData("storage-rule-ignored-also-mapped", "infra/storage/sales.yaml", 11, 14, Codes.ColumnTwice, "column 'CompanyName' is already mapped to 'companyName'")]
    [InlineData("storage-rule-table-twice", "infra/storage/sales.yaml", 36, 12, Codes.TableTwice, "table 'Orders' is already mapped by 'Order'")]
    [InlineData("storage-rule-table-of-managed", "infra/storage/sales.yaml", 13, 12, Codes.TableTwice, "table 'sales_product' is the table of managed entity 'Sales.Product'")]
    [InlineData("storage-rule-schema-with-sqlite", "infra/storage/sales.yaml", 5, 13, Codes.StorageDialect, "SQLite has no schemas; 'schema' needs PostgreSQL or SQL Server data sources only")]
    [InlineData("storage-rule-type-without-dialect", "infra/storage/sales.yaml", 24, 63, Codes.StorageDialect, "physical types need the file's 'dialect'")]
    [InlineData("storage-rule-sequence-with-sqlite", "infra/storage/sales.yaml", 6, 53, Codes.StorageDialect, "sequences need PostgreSQL or SQL Server; a SQLite data source is declared")]
    [InlineData("storage-rule-undeclared-dialect", "infra/storage/sales.yaml", 1, 10, Codes.StorageDialect, "'oracle' is not a dialect that infra/datasources.yaml declares")]
    [InlineData("storage-rule-assigned-id", "infra/storage/sales.yaml", 6, 41, Codes.KeyGeneration, "generate: none means the application assigns the key; declare id: { type: int, assigned: true } on Customer.")]
    [InlineData("storage-rule-hard-with-soft-delete", "infra/storage/sales.yaml", 26, 13, Codes.DeleteStrategy, "hard delete needs soft delete none")]
    [InlineData("storage-rule-hard-root-soft-child", "infra/storage/sales.yaml", 26, 3, Codes.DeleteStrategy, "the members of the 'Order' aggregate must share one delete behaviour")]
    [InlineData("storage-rule-mixed-managed-child", "infra/storage/sales.yaml", 18, 3, Codes.DeleteStrategy, "an aggregate must be all managed or all mapped")]
    [InlineData("storage-rule-mixed-managed-root", "infra/storage/sales.yaml", 18, 3, Codes.DeleteStrategy, "an aggregate must be all managed or all mapped")]
    [InlineData("storage-rule-readonly-child", "infra/storage/sales.yaml", 34, 5, Codes.DeleteStrategy, "'readOnly' is set on the aggregate root only")]
    public void Fixture_reports_the_diagnostic(string fixture, string file, int line, int col, string code, string messageStart)
    {
        var diags = ModelLoader.Load(Fixture(fixture)).Diagnostics;
        var d = Assert.Single(diags, x => x.Code == code && x.Line == line && x.Col == col && x.Message.StartsWith(messageStart, StringComparison.Ordinal));
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(file, d.File);
    }

    /// <summary>Valid under every rule: the base model (a read-only entity with <c>generate: none</c>, a soft-delete aggregate and
    /// a hard-delete entity), a schema with PostgreSQL data sources only, and a sequence with PostgreSQL data sources only.</summary>
    [Theory]
    [InlineData("storage-rule-valid")]
    [InlineData("storage-rule-schema-postgresql-only")]
    [InlineData("storage-rule-sequence-postgresql-only")]
    public void Valid_fixture_loads_with_no_diagnostics(string fixture) =>
        PlatformSchemaTestSupport.AssertOnlyPlatformSchemaWarning(ModelLoader.Load(Fixture(fixture)).Diagnostics);

    [Fact]
    public void Missing_table_and_id_are_two_errors_at_the_entity_key()
    {
        var found = ModelLoader.Load(Fixture("storage-rule-table-and-id-missing")).Diagnostics.WithoutPlatformSchemaWarning();
        Assert.Equal(2, found.Count(d => d.Code == Codes.StorageIncomplete && d.Line == 42 && d.Col == 3));
        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void Each_rule_fixture_reports_only_its_own_code()
    {
        foreach (var dir in Directory.GetDirectories(TestPaths.Fixtures, "storage-rule-*"))
        {
            // KARU205 (the schema's name pattern) accompanies KARU717 for a name with a dot.
            var codes = ModelLoader.Load(dir).Diagnostics.Select(d => d.Code).Where(c => c != Codes.BadPattern && c != Codes.PlatformSchemaMissing).Distinct().ToList();
            Assert.True(codes.Count <= 1, $"{Path.GetFileName(dir)} reports {string.Join(", ", codes)}");
        }
    }

    [Fact]
    public void A_storage_file_with_structural_errors_gets_no_storage_rules()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-storage-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var file in Directory.GetFiles(Fixture("storage-rule-valid"), "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(dir, Path.GetRelativePath(Fixture("storage-rule-valid"), file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            // An unknown key is a schema error; the incomplete Customer below must not add rule errors.
            var storage = Path.Combine(dir, "infra", "storage", "sales.yaml");
            File.WriteAllText(storage, File.ReadAllText(storage).Replace("    table: Customers\n", "    tableName: Customers\n"));
            var diags = ModelLoader.Load(dir).Diagnostics.WithoutPlatformSchemaWarning();
            Assert.Equal(Codes.UnknownKey, Assert.Single(diags).Code);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
