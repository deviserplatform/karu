using Karu.Data.Migrations;
using static Karu.Data.Providers.Tests.TestSupport;

namespace Karu.Data.Providers.Tests;

public class PlanAllTests
{
    private static MultiScriptPlan Plan(Workspace ws, ModelSnapshot old, string? name, params string[] dialects) =>
        ScriptWriter.PlanAll([.. dialects.Select(DataSources.Probe)], ws.MigrationsDir, old, Brand(), name);

    [Fact]
    public void Two_dialects_get_the_same_number_and_name_in_their_own_dialect()
    {
        using var ws = new Workspace();
        var plan = Plan(ws, ModelSnapshot.Empty, "create_catalogue", "sqlite", "postgresql");
        Assert.Null(plan.AlignmentMessage);
        Assert.Equal(["sqlite", "postgresql"], plan.Scripts.Select(s => s.Dialect));
        Assert.All(plan.Scripts, s => Assert.Equal("0001_create_catalogue.sql", s.Script.FileName));
        Assert.Equal(ws.DialectDir("sqlite"), plan.Scripts[0].DialectDir);
        Assert.Equal(ws.DialectDir("postgresql"), plan.Scripts[1].DialectDir);
        Assert.Equal(ScriptWriter.Plan(DataSources.Probe("sqlite"), ws.DialectDir("sqlite"), ModelSnapshot.Empty, Brand(), "create_catalogue").Script!.Content,
            plan.Scripts[0].Script.Content);
        Assert.NotEqual(plan.Scripts[0].Script.Content, plan.Scripts[1].Script.Content);
        Assert.Contains("GENERATED", plan.Scripts[1].Script.Content, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(ws.MigrationsDir)); // nothing written
    }

    [Fact]
    public void Number_is_the_maximum_over_the_aligned_folders_plus_one()
    {
        using var ws = new Workspace();
        ws.AddScript("sqlite", "0003_seed.sql");
        ws.AddScript("postgresql", "0003_seed.sql");
        var plan = Plan(ws, ModelSnapshot.Empty, null, "sqlite", "postgresql");
        Assert.All(plan.Scripts, s => Assert.Equal("0004_create_brand.sql", s.Script.FileName));
    }

    [Fact]
    public void Only_sqlite_declared_gives_one_script_and_ignores_other_folders()
    {
        using var ws = new Workspace();
        ws.AddScript("postgresql", "0001_other.sql");
        var plan = Plan(ws, ModelSnapshot.Empty, "create_catalogue", "sqlite");
        var s = Assert.Single(plan.Scripts);
        Assert.Equal("sqlite", s.Dialect);
        Assert.Equal("0001_create_catalogue.sql", s.Script.FileName);
    }

    [Fact]
    public void Postgresql_folder_missing_next_to_sqlite_0001_is_refused_naming_the_script()
    {
        using var ws = new Workspace();
        ws.AddScript("sqlite", "0001_create_catalogue.sql");
        var plan = Plan(ws, Brand(), null, "sqlite", "postgresql"); // snapshot matches: refused anyway
        Assert.Empty(plan.Scripts);
        Assert.False(plan.NoChanges);
        Assert.Equal(["postgresql: 0001_create_catalogue.sql"], plan.Misaligned);
        Assert.Equal(
            "The migration folders of the declared dialects do not hold the same scripts; missing per dialect:\n" +
            "  postgresql: 0001_create_catalogue.sql\n" +
            "Regenerate the migrations for all declared dialects (delete the migrations folder and run `karu migrations add`), then recreate each database of this application and run `karu migrate`: the regenerated scripts do not match the journal of an existing database. To keep a database that holds data, remove the new data source from infra/datasources.yaml instead. If a script was deleted from one folder, restore it from version control.",
            plan.AlignmentMessage);
        Assert.False(Directory.Exists(ws.DialectDir("postgresql")));
    }

    [Fact]
    public void Missing_scripts_are_listed_for_every_dialect()
    {
        using var ws = new Workspace();
        ws.AddScript("sqlite", "0001_a.sql");
        ws.AddScript("postgresql", "0002_b.sql");
        var plan = Plan(ws, ModelSnapshot.Empty, null, "sqlite", "postgresql");
        Assert.Equal(["sqlite: 0002_b.sql", "postgresql: 0001_a.sql"], plan.Misaligned);
    }

    [Fact]
    public void Nothing_changed_gives_no_scripts()
    {
        using var ws = new Workspace();
        ws.AddScript("sqlite", "0001_create_brand.sql");
        ws.AddScript("postgresql", "0001_create_brand.sql");
        var plan = Plan(ws, Brand(), null, "sqlite", "postgresql");
        Assert.True(plan.NoChanges);
        Assert.Empty(plan.Scripts);
    }

    [Fact]
    public void Unsupported_changes_give_no_scripts()
    {
        using var ws = new Workspace();
        var plan = ScriptWriter.PlanAll([DataSources.Probe("sqlite"), DataSources.Probe("postgresql")], ws.MigrationsDir, Brand(), ModelSnapshot.Empty);
        Assert.Empty(plan.Scripts);
        Assert.NotEmpty(plan.Unsupported);
    }
}
