using Dapper;
using Karu.Extensions.Sdk;
using Karu.Data.Platform;
using Karu.Data.Query;
using Karu.Model.Scenarios;
using Karu.Model.Yaml;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioSetupRegressionTests
{
    [Fact]
    public void Child_insert_failure_rolls_back_all_fixture_rows_with_safe_positioned_diagnostics()
    {
        using var fixture = ScenarioSeedTests.Fixture("""
            Customers.Customer:
              - number: root
                name: Parent
                email: parent@example.test
                billing: { line1: Street, city: Berlin, postalCode: '10115', country: DE }
                addresses:
                  - { label: first, address: { line1: First, city: Berlin, postalCode: '10115', country: DE } }
                  - { label: FAIL, address: { line1: Second, city: Berlin, postalCode: '10115', country: DE } }
            """);
        fixture.Write("migrations/sqlite/9999_child_fault.sql", """
            CREATE TRIGGER fail_child BEFORE INSERT ON customers_customer_address WHEN NEW.label = 'FAIL'
            BEGIN SELECT RAISE(ABORT, 'UNTRUSTED_SETUP_SECRET SELECT /host/private'); END;
            """ + "\n");
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        var failure = Assert.Throws<ScenarioFailure>(() => new ScenarioSeeder(context).Seed("catalogue"));
        var parent = (ScenarioMap)((ScenarioList)context.Scenario.Given["Customers.Customer"]!).Items[0];
        var child = ((ScenarioList)parent["addresses"]!).Items[1];
        AssertSafeSetupFailure(failure, child.Source);
        using var connection = context.Provider.Connections.Open();
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        foreach (var name in new[] { "Customers.Customer", "Customers.CustomerAddress" })
            Assert.Empty(resolver.Rows(context.Model.FindEntity(name)!, connection));
        foreach (var table in new[] { PlatformTable.ApprovalRequest, PlatformTable.ApprovalStep, PlatformTable.ApprovalAssignment,
            PlatformTable.ApprovalAudit, PlatformTable.AuditEntry, PlatformTable.AuditChange, PlatformTable.Notification,
            PlatformTable.NotificationDelivery, PlatformTable.JobRun })
        {
            var sql = context.Provider.QueryCompiler.Compile(new PlatformQuery(table, [PlatformColumn.Id], Count: true));
            Assert.Equal(0L, connection.ExecuteScalar<long>(sql.Sql, new DynamicParameters(sql.Parameters)));
        }
    }

    [Fact]
    public void Deferred_reference_failure_rolls_back_the_cycle_with_safe_selector_diagnostics()
    {
        using var fixture = ScenarioSeedTests.Fixture("Category: [{ name: a, parent: b }, { name: b, parent: a }]");
        fixture.Write("migrations/sqlite/9999_patch_fault.sql", """
            CREATE TRIGGER fail_patch BEFORE UPDATE OF parent_id ON catalogue_category
            BEGIN SELECT RAISE(ABORT, 'UNTRUSTED_SETUP_SECRET SELECT /host/private'); END;
            """ + "\n");
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        var failure = Assert.Throws<ScenarioFailure>(() => new ScenarioSeeder(context).Seed("catalogue"));
        var selector = ((ScenarioMap)((ScenarioList)context.Scenario.Given["Category"]!).Items[0])["parent"]!;
        AssertSafeSetupFailure(failure, selector.Source);
        using var connection = context.Provider.Connections.Open();
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        Assert.Empty(resolver.Rows(context.Model.FindEntity("Catalogue.Category")!, connection));
        Assert.Equal(1L, connection.ExecuteScalar<long>("PRAGMA foreign_keys"));
        Assert.Empty(connection.Query("PRAGMA foreign_key_check"));
    }

    [Fact]
    public void Resolver_reads_uncommitted_rows_without_committing_or_disposing_the_callers_transaction()
    {
        using var fixture = new ScenarioFixture("context/clock");
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        var entity = context.Model.FindEntity("Clock.Entry")!;
        using var connection = context.Provider.Connections.Open();
        using var transaction = context.Provider.BeginWriteTransaction(connection, TimeSpan.FromSeconds(30));
        long Insert(string key)
        {
            var sql = context.Provider.Writes.Insert(entity, new Dictionary<string, object?> { ["key"] = key });
            return connection.ExecuteScalar<long>(sql.Sql, new DynamicParameters(sql.Parameters), transaction);
        }
        var id = Insert("within");
        var selector = new ScenarioScalar(new YScalar { File = "selector.yaml", Line = 7, Col = 9, Value = "within" }, ScenarioScalarKind.String);
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        Assert.Equal(RecordKey.Of(id), resolver.Resolve(entity, selector, connection, transaction));
        Assert.Equal(RecordKey.Of(id), Assert.Single(resolver.Find(entity, selector, connection, transaction)));
        Insert("still-active");
        Assert.Equal(2, resolver.Rows(entity, connection, transaction).Count);
        using (var observer = context.Provider.Connections.Open())
            Assert.Empty(resolver.Rows(entity, observer));
        transaction.Rollback();
        Assert.Empty(resolver.Rows(entity, connection));
    }

    static void AssertSafeSetupFailure(ScenarioFailure failure, YNode source)
    {
        Assert.Equal(ScenarioLocation.At(source), failure.Problem.Location);
        Assert.Equal(ScenarioPhase.Setup, failure.Phase);
        Assert.DoesNotContain("UNTRUSTED_SETUP_SECRET", failure.Problem.Actual);
        Assert.DoesNotContain("SELECT", failure.Problem.Actual);
        Assert.DoesNotContain("/host/private", failure.Problem.Actual);
    }
}
