using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Metamodel;

namespace Karu.Data.Tests;

public class SystemRecordActionsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void System_actions_are_filtered_before_condition_queries_for_every_external_caller(bool accessChecks)
    {
        var entity = new EntityDef("tests", "Item", [new FieldDef("name", FieldType.String, "name", new Label("name", "Name"))])
            { Permissions = new EntityPermissions(["Admin"], ["Admin"], ["Admin"], ["Admin"]) };
        var ordinary = new CommandDef("Rename", "tests", "Tests.Item", CommandKind.Custom, null, null,
            [], [new SetDef("name", SetToken.User)], ["Admin"]);
        var resolved = new CommandDef("Finish", "tests", "Tests.Item", CommandKind.Custom, null,
            new CondCompare("name", CondOp.Eq, "live"), [], [new SetDef("name", SetToken.User)], []) { SystemOnly = true };
        var literal = new CommandDef("LiteralFinish", "tests", "Tests.Item", CommandKind.Custom, null,
            new CondCompare("name", CondOp.Eq, "live"), [], [new SetDef("name", SetToken.User)], ["System"]);
        var model = new AppModel("test", "Test", [new FeatureDef("tests", "Tests", [entity]) { Commands = [resolved, ordinary, literal] }],
            new DataSourceDef("default", "sqlite", "unused.db")) { Roles = accessChecks ? ["Admin"] : [] };
        var actions = new RecordActions(new NoDatabase(), model);
        foreach (var caller in new[] { Caller.Unrestricted, new Caller("admin", new HashSet<string> { "Admin" }),
                     new Caller("System", new HashSet<string> { "System", "Admin" }) })
        {
            var result = actions.For(entity, [7, 7, 9], caller);
            Assert.Equal(new long[] { 7, 9 }, result.Keys.Order());
            Assert.All(result.Values, names => Assert.Equal(new[] { "update", "delete", "Rename" }, names));
        }
    }

    // A System command's condition must never touch the compiler/provider, not just return no matching records.
    private sealed class NoDatabase : IDialectProvider
    {
        private static Exception Unexpected() => new InvalidOperationException("Filtered System actions must not query storage.");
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
