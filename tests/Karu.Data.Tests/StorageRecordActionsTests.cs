using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>Add-storage-mapping 8.2: <c>_actions</c> of mapped entities. No custom command has a condition, so no query
/// runs and the dialect provider is never touched.</summary>
public class StorageRecordActionsTests
{
    private static EntityDef Mapped(string name, bool readOnly = false, DeleteMode delete = DeleteMode.Soft) =>
        new("sales", name, [new FieldDef("name", FieldType.String, "name_col", new Label($"sales.{name}.name", "Name"), required: true, max: 40)],
            storage: new EntityStorage(StorageMode.Mapped, null, KeyGeneration.Identity, null,
                delete == DeleteMode.Soft ? new SoftDeleteDef(SoftDeleteKind.Flag, "is_deleted", null) : SoftDeleteDef.None,
                delete, readOnly, [], null),
            table: name.ToLowerInvariant(), id: FieldDef.ForMappedId(name.ToLowerInvariant() + "_id"));

    private static string[] Actions(EntityDef entity, params CommandDef[] commands)
    {
        var model = new AppModel("test", "Test", [new FeatureDef("sales", "Sales", [entity]) { Commands = commands }],
            new DataSourceDef("default", "sqlite", "unused.db"));
        return [.. new RecordActions(new NoDatabase(), model).For(entity, [7], Caller.Unrestricted)[7]];
    }

    private static CommandDef Custom(string entity) => new("Rename", "sales", $"Sales.{entity}", CommandKind.Custom, null, null,
        [], [new SetDef("name", SetToken.User)], []);

    [Fact]
    public void A_read_only_employee_has_neither_update_nor_delete()
    {
        var employee = Mapped("Employee", readOnly: true, delete: DeleteMode.Disabled);
        Assert.Empty(Actions(employee));
        Assert.Equal(["Rename"], Actions(employee, Custom("Employee")));
    }

    [Fact]
    public void A_customer_without_deletes_keeps_update_only()
    {
        Assert.Equal(["update"], Actions(Mapped("Customer", delete: DeleteMode.Disabled)));
    }

    [Fact]
    public void Soft_and_hard_deletable_mapped_entities_keep_both()
    {
        Assert.Equal(["update", "delete"], Actions(Mapped("Product")));
        Assert.Equal(["update", "delete"], Actions(Mapped("OrderItem", delete: DeleteMode.Hard)));
    }

    [Fact]
    public void A_managed_entity_is_unchanged()
    {
        var entity = new EntityDef("sales", "Note", [new FieldDef("name", FieldType.String, "name", new Label("name", "Name"))]);
        Assert.Equal(["update", "delete"], Actions(entity));
    }

    private sealed class NoDatabase : IDialectProvider
    {
        private static Exception Unexpected() => new InvalidOperationException("No condition, so no query.");
        public string Name => throw Unexpected();
        public DialectLimits Limits => throw Unexpected();
        public IConnectionFactory Connections => throw Unexpected();
        public IQueryCompiler QueryCompiler => throw Unexpected();
        public IValueConverter Values => throw Unexpected();
        public ITypeMapper Types => throw Unexpected();
        public IDdlGenerator Ddl => throw Unexpected();
        public IWriteBuilder Writes => throw Unexpected();
        public IDbErrorMapper Errors => throw Unexpected();
        public IJournalSql Journal => throw Unexpected();
        public IMigrationSessionSql MigrationSession => throw Unexpected();
        public IPlatformMigrationProvider PlatformMigrations => throw Unexpected();
        public IPlatformSql PlatformSql => throw Unexpected();
        public void RegisterTypeHandlers() => throw Unexpected();
    }
}
