using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioIdentityTests
{
    [Fact]
    public void Dev_users_precede_distinct_ordinal_used_roles_and_all_actors_are_real_stored_callers()
    {
        using var fixture = new ScenarioFixture();
        fixture.Write("features/catalogue/catalogue.scenarios.yaml", """
            scenarios:
              - name: Actors
                given: {}
                when:
                  - { create: { entity: Product, set: {} }, as: { role: Support } }
                  - { create: { entity: Product, set: {} }, as: { role: Manager } }
                  - { create: { entity: Product, set: {} }, as: { role: Support } }
                  - { create: { entity: Product, set: {} }, as: { role: Finance } }
                  - { create: { entity: Product, set: {} }, as: { user: manager.dev } }
                expect: { rejected: true, errors: [{ field: sku }] }
            """ + "\n");
        var result = ScenarioPreparation.Prepare(fixture.Root);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        using var suite = result.Suite!;
        using (var context = suite.OpenCase(suite.Cases[0]))
        {
            Assert.Equal(new[] { "sales.dev", "warehouse.dev", "support.dev", "manager.dev", "finance.dev", "admin.dev", "owner.dev",
                "scenario-role:Finance", "scenario-role:Manager", "scenario-role:Support" }, context.Identities.Select(i => i.Name));
            using var connection = context.Provider.Connections.Open();
            foreach (var actor in context.Identities)
            {
                Assert.Equal(actor.UserId, context.Users.Find(actor.Subject)!.Id);
                Assert.Equal(actor.Roles.Order(StringComparer.Ordinal), context.Users.RolesOf(actor.UserId, connection));
                Assert.Equal(actor.Subject, actor.Caller.Subject);
                Assert.False(actor.Caller.IsUnrestricted);
                Assert.DoesNotContain("System", actor.Roles);
            }
            Assert.Equal(new[] { "dev:manager.dev", "dev:admin.dev", "scenario:role:Manager" }, context.UserDirectory.ForRole("Manager").Select(i => i.Subject));
            Assert.Equal("scenario:role:Support", context.CallerFor(suite.Cases[0].Steps[0].Identity).Subject);
            Assert.Equal("dev:manager.dev", context.CallerFor(suite.Cases[0].Steps[4].Identity).Subject);
            context.Users.SignIn("fixture:first-case-only", "first only", null, ["Manager"]);
        }
        using var later = suite.OpenCase(suite.Cases[0]);
        Assert.Null(later.Users.Find("fixture:first-case-only"));
        Assert.Equal(10, later.Identities.Count);
    }
}
