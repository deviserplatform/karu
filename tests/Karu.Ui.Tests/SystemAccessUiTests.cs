using Karu.Metamodel;
using Karu.Ui;

namespace Karu.Ui.Tests;

public class SystemAccessUiTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void System_commands_never_enter_full_or_feature_metadata_even_for_unrestricted_or_spoofed_callers(bool accessChecks)
    {
        var model = Pilot.Model(roles: accessChecks);
        var feature = model.Features.Single();
        var system = feature.Commands[0] with { SystemOnly = true };
        // Also exercise code-built models retaining the literal reserved token instead of the resolved flag.
        var literal = new CommandDef("SystemOnlyLiteral", Pilot.C, "Catalogue.Product", CommandKind.Custom, null, null,
            [], [new SetDef("name", SetToken.User)], ["System"]);
        model = model with { Features = [feature with { Commands = [system, feature.Commands[1], literal] }] };
        foreach (var caller in new[] { Caller.Unrestricted, Pilot.Caller("Admin", "Manager"),
                     new Caller("System", new HashSet<string> { "System", "Manager" }) })
        {
            foreach (var metadata in new[] { EffectiveUi.Compute(model, Pilot.Ui(), caller),
                         EffectiveUi.ComputeFeature(model, Pilot.Ui(), Pilot.C, caller) })
            {
                var pages = metadata.Pages.Where(p => p.Name is "ProductList" or "ProductDetail").ToArray();
                Assert.Equal(2, pages.Length);
                foreach (var page in pages)
                {
                    var names = page.RecordActions!.Select(a => a.Name).ToArray();
                    Assert.DoesNotContain("PublishProduct", names);
                    Assert.DoesNotContain("SystemOnlyLiteral", names);
                    Assert.Contains("DiscontinueProduct", names);
                    Assert.Contains("update", names);
                }
            }
        }
    }
}
