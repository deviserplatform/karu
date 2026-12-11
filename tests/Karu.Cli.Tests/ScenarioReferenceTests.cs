using Dapper;
using Karu.Scenarios;
using Karu.Model.Scenarios;
using Karu.Model.Yaml;
using Karu.Metamodel;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioReferenceTests
{
    static ScenarioScalar Scalar(string text, ScenarioScalarKind kind = ScenarioScalarKind.String) =>
        new(new YScalar { File = "selector.yaml", Line = 7, Col = 9, Value = text }, kind);

    [Fact]
    public void Forward_self_references_and_nullable_cycles_resolve_before_commit()
    {
        using var fixture = ScenarioSeedTests.Fixture("""
            Category:
              - { name: Child, parent: Parent }
              - { name: Parent, parent: Child }
              - { name: Self, parent: Self }
            """);
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        new ScenarioSeeder(context).Seed("catalogue");
        using var connection = context.Provider.Connections.Open();
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        var entity = context.Model.FindEntity("Catalogue.Category")!;
        var rows = resolver.Rows(entity, connection);
        Assert.Equal(3, rows.Count);
        foreach (var row in rows)
        {
            var target = (string)row["name"]! == "Child" ? "Parent" : (string)row["name"]! == "Parent" ? "Child" : "Self";
            Assert.Equal(resolver.Resolve(entity, Scalar(target), connection).AsInt64(), row["parent"]);
        }
        Assert.Equal(1L, connection.ExecuteScalar<long>("PRAGMA foreign_keys"));
        Assert.Empty(connection.Query("PRAGMA foreign_key_check"));
    }

    [Fact]
    public void Several_unique_fields_deduplicate_one_row_but_refuse_two_and_ignore_deleted_rows()
    {
        using var fixture = ScenarioSeedTests.Fixture("""
            Customers.Customer:
              - { number: Same, name: First, email: Same, billing: { line1: A, city: B, postalCode: C, country: CH } }
              - { number: Other, name: Second, email: Other, billing: { line1: A, city: B, postalCode: C, country: CH } }
            """);
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        new ScenarioSeeder(context).Seed("catalogue");
        using var connection = context.Provider.Connections.Open();
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        var entity = context.Model.FindEntity("Customers.Customer")!;
        var first = resolver.Resolve(entity, Scalar("Same"), connection);
        var second = resolver.Resolve(entity, Scalar("Other"), connection);
        var update = context.Provider.Writes.Update(entity, second, new Dictionary<string, object?> { ["number"] = "Same-email", ["email"] = "Same-number" });
        connection.Execute(update.Sql, new DynamicParameters(update.Parameters));
        update = context.Provider.Writes.Update(entity, first, new Dictionary<string, object?> { ["number"] = "Same-number", ["email"] = "Same-email" });
        connection.Execute(update.Sql, new DynamicParameters(update.Parameters));
        var error = Assert.Throws<ScenarioFailure>(() => resolver.Resolve(entity, Scalar("Same-number"), connection));
        Assert.Contains("2 distinct", error.Message);
        Assert.Equal(7, error.Problem.Location.Line);
        var delete = context.Provider.Writes.SoftDelete(entity, second, context.Provider.Values.ToDb(entity.DeletedAt, context.Clock.GetUtcNow())!);
        connection.Execute(delete.Sql, new DynamicParameters(delete.Parameters));
        Assert.Equal(first, resolver.Resolve(entity, Scalar("Same-number"), connection));
        Assert.Throws<ScenarioFailure>(() => resolver.Resolve(entity, Scalar("missing"), connection));
        Assert.Throws<ScenarioFailure>(() => resolver.Resolve(entity, Scalar(first.ToString(), ScenarioScalarKind.Integer), connection));
    }

    [Fact]
    public void Required_cycles_fail_at_the_reference_and_leave_storage_empty()
    {
        using var fixture = ScenarioSeedTests.Fixture("Category: [{ name: A, parent: B }, { name: B, parent: A }]");
        // Only the disposable fixture changes storage, with its own newly generated committed migration/snapshot.
        var app = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("parent: { ref: Category }", "parent: { ref: Category, required: true }"));
        Directory.Delete(Path.Combine(fixture.Root, "migrations"), true);
        var output = new StringWriter();
        Assert.True(Karu.Cli.Program.Run(["migrations", "add", fixture.Root, "seed_cycle"], output, output) == 0, output.ToString());
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        var error = Assert.Throws<ScenarioFailure>(() => new ScenarioSeeder(context).Seed("catalogue"));
        Assert.Contains("cycle", error.Message);
        Assert.Equal(((ScenarioScalar)((ScenarioMap)((ScenarioList)context.Scenario.Given["Category"]!).Items[0])["parent"]!).Source.Line, error.Problem.Location.Line);
        using var connection = context.Provider.Connections.Open();
        Assert.Empty(new ScenarioRecordResolver(context.Provider, context.Model).Rows(context.Model.FindEntity("Catalogue.Category")!, connection));
    }


    [Fact]
    public void Ambiguous_forward_fixture_references_fail_before_inserting_any_root()
    {
        using var fixture = ScenarioSeedTests.Fixture("""
            Product: [{ sku: P, name: Product, brand: Duplicate, category: C, price: '1.00', warrantyMonths: 0 }]
            Brand: [{ name: Duplicate }, { name: Duplicate }]
            Category: [{ name: C }]
            """);
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        var failure = Assert.Throws<ScenarioFailure>(() => new ScenarioSeeder(context).Seed("catalogue"));
        Assert.Contains("2 distinct", failure.Message);
        var source = ((ScenarioMap)((ScenarioList)context.Scenario.Given["Product"]!).Items[0])["brand"]!.Source;
        Assert.Equal(ScenarioLocation.At(source), failure.Problem.Location);
        using var connection = context.Provider.Connections.Open();
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        foreach (var name in new[] { "Product", "Brand", "Category" })
            Assert.Empty(resolver.Rows(context.Model.FindEntity("Catalogue." + name)!, connection));
    }

    [Fact]
    public void Numeric_unique_keys_are_typed_and_entities_without_unique_keys_fail()
    {
        using var fixture = new ScenarioFixture("context/clock");
        var app = Path.Combine(fixture.Root, "features/clock/clock.app.yaml");
        File.WriteAllText(app, File.ReadAllText(app).Replace("key: { type: string", "key: { type: int"));
        fixture.Write("features/clock/clock.scenarios.yaml", """
            scenarios:
              - name: Numeric
                given: { Entry: [{ key: 42 }] }
                when: { command: Touch, on: 42, as: { role: Manager } }
                expect: { Entry: [{ key: 42 }] }
            """);
        Directory.Delete(Path.Combine(fixture.Root, "migrations"), true);
        var output = new StringWriter();
        Assert.Equal(0, Karu.Cli.Program.Run(["migrations", "add", fixture.Root, "numeric"], output, output));
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        new ScenarioSeeder(context).Seed("clock");
        using var connection = context.Provider.Connections.Open();
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        var entity = context.Model.FindEntity("Clock.Entry")!;
        Assert.Equal(1, resolver.Resolve(entity, Scalar("42", ScenarioScalarKind.Integer), connection));
        Assert.Throws<ScenarioFailure>(() => resolver.Resolve(entity, Scalar("42"), connection));
        Assert.Throws<ScenarioFailure>(() => resolver.Resolve(entity, Scalar("1", ScenarioScalarKind.Integer), connection));
        var noKey = new EntityDef("clock", "Empty", []);
        Assert.Empty(ScenarioRecordResolver.UniqueFields(noKey));
        var missingKey = Assert.Throws<ScenarioFailure>(() => resolver.Resolve(noKey, Scalar("42"), connection));
        Assert.Contains("no stored scalar unique field", missingKey.Message);
    }
}
