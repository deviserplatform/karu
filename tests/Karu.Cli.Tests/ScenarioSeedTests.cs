using Dapper;
using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Data.Approvals;
using Karu.Data.Audit;
using Karu.Data.Notifications;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioSeedTests
{
    internal static ScenarioFixture Fixture(string given)
    {
        var fixture = new ScenarioFixture();
        fixture.Write("features/catalogue/catalogue.scenarios.yaml", "scenarios:\n  - name: Direct storage\n    given:\n" +
            string.Join('\n', given.Split('\n').Select(l => "      " + l)) + "\n    when: { create: { entity: Product, set: {} }, as: { role: Manager } }\n    expect: { rejected: true, errors: [{ field: sku }] }\n");
        return fixture;
    }
    internal static ScenarioPreparedSuite Prepare(ScenarioFixture fixture)
    {
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics) + string.Join('\n', result.Problems));
        return result.Suite!;
    }

    sealed class NoInvocation : IExtensionInvoker
    {
        public int Calls { get; private set; }
        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
        {
            Calls++;
            throw new InvalidOperationException("Fixture setup invoked an extension.");
        }
    }

    [Fact]
    public void Given_stores_explicit_state_computed_values_and_defaults_without_business_side_effects()
    {
        using var fixture = Fixture("""
            Product:
              - { sku: P1, name: on, brand: B, category: C, price: '1500.00', warrantyMonths: 0, status: Active, premium: false }
              - { sku: P2, name: yes, brand: B, category: C, price: '1500.00', warrantyMonths: 0 }
            Category: [{ name: C }]
            Brand: [{ name: B }]
            """);
        using var suite = Prepare(fixture);
        var probe = new NoInvocation();
        using var context = suite.OpenCase(suite.Cases[0], _ => probe);
        new ScenarioSeeder(context).Seed("catalogue");
        Assert.Equal(0, probe.Calls);
        using var connection = context.Provider.Connections.Open();
        var entity = context.Model.FindEntity("Catalogue.Product")!;
        var rows = new ScenarioRecordResolver(context.Provider, context.Model).Rows(entity, connection);
        Assert.Equal(2, rows.Count);
        Assert.Equal("on", rows[0]["name"]);
        Assert.Equal("Active", rows[0]["status"]);
        Assert.Equal(0L, rows[0]["premium"]);
        Assert.Equal("yes", rows[1]["name"]);
        Assert.Equal("Draft", rows[1]["status"]);
        Assert.Null(rows[1]["premium"]);
        using var tx = connection.BeginTransaction();
        Assert.Empty(new ApprovalRepository(context.Provider).Requests(connection, tx));
        Assert.Empty(new AuditTrailWriter(context.Provider).ReadForRecord(connection, tx, entity.QualifiedName, (long)rows[0]["id"]!));
        var inbox = new NotificationInboxService(context.Provider, context.Model, context.Approvals, context.Clock);
        Assert.All(context.Identities, actor => Assert.Empty(inbox.List(actor.Caller).Items));
        Assert.Empty(new ScenarioRecordResolver(context.Provider, context.Model).Rows(context.Model.FindEntity("Catalogue.PriceChange")!, connection, tx));
    }

    [Fact]
    public void Nested_values_and_children_have_complete_storage_and_the_correct_owner()
    {
        using var fixture = Fixture("""
            Customers.Customer:
              - number: C1
                name: Ada
                email: ada@example.test
                segment: Business
                billing: { line1: First, city: Bern, postalCode: '3000', country: CH }
                addresses:
                  - { label: Office, preferred: true, address: { line1: Second, city: Zurich, postalCode: '8000', country: CH } }
                  - { label: Home, address: { line1: Third, city: Basel, postalCode: '4000', country: CH } }
            """);
        using var suite = Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        new ScenarioSeeder(context).Seed("catalogue");
        using var connection = context.Provider.Connections.Open();
        var resolver = new ScenarioRecordResolver(context.Provider, context.Model);
        var customer = Assert.Single(resolver.Rows(context.Model.FindEntity("Customers.Customer")!, connection));
        Assert.Equal("First", customer["billing.line1"]);
        Assert.Null(customer["billing.line2"]);
        Assert.Null(customer["taxNumber"]); // requiredWhen is business validation, never setup.
        Assert.Equal("Active", customer["status"]);
        var children = resolver.Rows(context.Model.FindEntity("Customers.CustomerAddress")!, connection);
        Assert.Equal(2, children.Count);
        Assert.All(children, child => Assert.Equal(customer["id"], child["customer"]));
        Assert.Equal("Zurich", children[0]["address.city"]);
        Assert.Equal(1L, children[0]["preferred"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Null_value_objects_stay_null_and_required_objects_and_decimal_storage_are_checked(bool required)
    {
        using var fixture = new ScenarioFixture("context/clock");
        var app = Path.Combine(fixture.Root, "features/clock/clock.app.yaml");
        var text = File.ReadAllText(app).Replace("      createdAt:",
            "      detail: { value: Details, required: " + required.ToString().ToLowerInvariant() + " }\n      amount: { type: decimal }\n      createdAt:");
        File.WriteAllText(app, "valueObjects:\n  Details:\n    fields:\n      flag: { type: enum, values: [On, Off], default: On }\n      note: { type: string }\n" + text);
        fixture.Write("features/clock/clock.scenarios.yaml", """
            scenarios:
              - name: Value storage
                given:
                  Entry:
                    - { key: A, detail: null, amount: '1.25e2' }
                    - { key: B, detail: { note: Text } }
                when: { command: Touch, on: A, as: { role: Manager } }
                expect: { Entry: [{ key: A }] }
            """);
        Directory.Delete(Path.Combine(fixture.Root, "migrations"), true);
        var output = new StringWriter();
        Assert.True(Karu.Cli.Program.Run(["migrations", "add", fixture.Root, "values"], output, output) == 0, output.ToString());
        using var suite = Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        if (required)
        {
            var error = Assert.Throws<ScenarioFailure>(() => new ScenarioSeeder(context).Seed("clock"));
            Assert.Contains("required storage field detail", error.Problem.Expected);
            var source = ((Karu.Model.Scenarios.ScenarioMap)((Karu.Model.Scenarios.ScenarioList)context.Scenario.Given["Entry"]!).Items[0])["detail"]!.Source;
            Assert.Equal(ScenarioLocation.At(source), error.Problem.Location);
        }
        else
        {
            new ScenarioSeeder(context).Seed("clock");
            using var connection = context.Provider.Connections.Open();
            var rows = new ScenarioRecordResolver(context.Provider, context.Model).Rows(context.Model.FindEntity("Clock.Entry")!, connection);
            Assert.Null(rows[0]["detail.flag"]);
            Assert.Null(rows[0]["detail.note"]);
            Assert.Equal(125m, context.Provider.Values.FromDb(context.Model.FindEntity("Clock.Entry")!.Field("amount")!, rows[0]["amount"]));
            Assert.Equal("On", rows[1]["detail.flag"]);
            Assert.Equal("Text", rows[1]["detail.note"]);
        }
    }

    [Theory]
    [InlineData("Brand: [{ name: B }, { name: B }]", "unique")]
    [InlineData("Brand: [{ name: B }]\nCategory: [{ parent: null }]", "required")]
    [InlineData("Brand: [{ name: B }]\nCategory: [{ name: C, parent: Missing }]", "exactly one")]
    public void Setup_errors_are_positioned_safe_and_roll_back_every_row(string given, string expected)
    {
        using var fixture = Fixture(given);
        using var suite = Prepare(fixture);
        using var context = suite.OpenCase(suite.Cases[0]);
        var error = Assert.Throws<ScenarioFailure>(() => new ScenarioSeeder(context).Seed("catalogue"));
        Assert.Equal(ScenarioPhase.Setup, error.Phase);
        Assert.Contains(expected, error.Problem.Expected + error.Problem.Actual);
        Assert.EndsWith("catalogue.scenarios.yaml", error.Problem.Location.File);
        Assert.True(error.Problem.Location.Line >= 4);
        Assert.DoesNotContain("SQL", error.Message);
        using var connection = context.Provider.Connections.Open();
        Assert.Empty(new ScenarioRecordResolver(context.Provider, context.Model).Rows(context.Model.FindEntity("Catalogue.Brand")!, connection));
        Assert.Equal(1L, connection.ExecuteScalar<long>("PRAGMA foreign_keys"));
    }
}
