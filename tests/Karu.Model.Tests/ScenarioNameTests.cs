using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

public class ScenarioNameTests
{
    internal sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "karu-scenario-names-" + Guid.NewGuid().ToString("N"));
        public Fixture()
        {
            var source = Path.Combine(TestPaths.Fixtures, "scenario-name-context");
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(Root, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
        public void Set(string yaml, string feature = "catalogue") => File.WriteAllText(
            Path.Combine(Root, "features", feature, feature + ".scenarios.yaml"), yaml);
        public LoadedModel Load() => ModelLoader.Load(Root);
        public void Dispose() => Directory.Delete(Root, true);
    }

    internal static string Case(string action, string expect = "{ Product: [{ sku: P-1 }] }", string given = "{}") =>
        $"scenarios:\n  - name: Example\n    given: {given}\n    when: {action}\n    expect: {expect}\n";

    [Fact]
    public void Misspelled_command_has_the_exact_positioned_diagnostic_and_suggestion()
    {
        using var fixture = new Fixture();
        fixture.Set(Case("{ command: PublshProduct, on: P-1, as: { user: manager.dev } }"));
        var diagnostic = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal("KARU328", diagnostic.Code);
        Assert.Equal("scenario 'Example': command 'PublshProduct' was not found in Catalogue; did you mean 'PublishProduct'?", diagnostic.Message);
        Assert.Equal(("features/catalogue/catalogue.scenarios.yaml", 4, 22), (diagnostic.File, diagnostic.Line, diagnostic.Col));
    }

    [Theory]
    [InlineData("{ create: { entity: Prodct, set: {} }, as: { user: manager.dev } }", "entity 'Prodct'")]
    [InlineData("{ update: P-1, entity: AllProducts, set: {}, as: { user: manager.dev } }", "entity 'AllProducts'")]
    [InlineData("{ delete: C-1, entity: Customer, as: { user: manager.dev } }", "write 'Customers.Customer'")]
    [InlineData("{ delete: P-1, entity: Cataloge.Product, as: { user: manager.dev } }", "did you mean 'Catalogue.Product'")]
    [InlineData("{ command: CreateProduct, on: P-1, as: { user: manager.dev } }", "kind: create")]
    [InlineData("{ create: { entity: Product, set: { skuu: P-1 } }, as: { user: manager.dev } }", "has no field 'skuu'; fields: sku, name, price, quantity, flag, day, stamp, status, brand, premium")]
    [InlineData("{ update: P-1, entity: Product, set: { unknown: 1 }, as: { user: manager.dev } }", "has no field 'unknown'")]
    [InlineData("{ command: RepriceProduct, on: P-1, input: { percnt: '10.00' }, as: { user: manager.dev } }", "has no field 'percnt'; fields: percent")]
    [InlineData("{ delete: P-1, entity: Product, as: { user: managr.dev } }", "user 'managr.dev' is not a devIdentity user")]
    [InlineData("{ delete: P-1, entity: Product, as: { role: Managr } }", "role 'Managr' is not a declared ordinary role")]
    [InlineData("{ delete: P-1, entity: Product, as: { role: System } }", "role 'System' is not a declared ordinary role")]
    public void Every_action_context_is_checked(string action, string message)
    {
        using var fixture = new Fixture();
        fixture.Set(Case(action));
        var diagnostic = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal("KARU328", diagnostic.Code);
        Assert.Contains(message, diagnostic.Message);
        Assert.Equal(4, diagnostic.Line);
    }

    [Theory]
    [InlineData("{ Prodct: [{ sku: P-1 }] }", "{}", "entity 'Prodct'")]
    [InlineData("{ Customer: [{ number: C-1 }] }", "{}", "write 'Customers.Customer'")]
    [InlineData("{ Product: [{ skuu: P-1 }] }", "{}", "has no field 'skuu'")]
    [InlineData("{ Product: [{ status: Drfat }] }", "{}", "expect field 'status'")]
    [InlineData("{ Product: [] }", "{ Product: [{ prce: '1.00' }] }", "has no field 'prce'")]
    [InlineData("{ Product: [] }", "{ Customers.Customer: [{ billing: { ciity: London } }] }", "has no field 'ciity'; fields: city, postalCode")]
    [InlineData("{ Customers.Customer: [{ adresses: [] }] }", "{}", "has no field 'adresses'")]
    [InlineData("{ Customers.Customer: [{ addresses: [{ address: { pstalCode: X } }] }] }", "{}", "has no field 'pstalCode'")]
    [InlineData("{ Product: [] }", "{ Customers.CustomerAddress: [{ label: Work }] }", "child of Customer")]
    [InlineData("{ Product: [] }", "{ Approval: [{ record: P-1 }] }", "use when steps")]
    [InlineData("{ Product: [] }", "{ Notification: [{ to: manager.dev, message: Hi }] }", "platform")]
    public void Setup_and_expectation_names_keep_their_nested_context(string expect, string given, string message)
    {
        using var fixture = new Fixture();
        fixture.Set(Case("{ delete: P-1, entity: Product, as: { user: manager.dev } }", expect, given));
        var diagnostic = Assert.Single(fixture.Load().Diagnostics);
        Assert.Equal("KARU328", diagnostic.Code);
        Assert.Contains(message, diagnostic.Message);
    }

    [Fact]
    public void Missing_required_action_values_and_future_references_are_valid_names()
    {
        using var fixture = new Fixture();
        fixture.Set(Case("[{ create: { entity: Product, set: { brand: NotSeededYet } }, as: { user: manager.dev } }, { command: RepriceProduct, on: FutureProduct, as: { role: Manager } }]"));
        Assert.Empty(fixture.Load().Diagnostics);
    }
}
