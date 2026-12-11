namespace Karu.Cli.Tests;

/// <summary>
/// add-record-keys 13.2: <c>karu test</c> seeds, updates, selects and expects uuid-, assigned-string- and assigned-integer-keyed
/// records, references included, on SQLite (the scenario runner has no PostgreSQL mode). The model is the fixture
/// <c>fixtures/scenarios/record-keys</c>: feature <c>depot</c> holds the entities (<c>Shipper</c> uuid, <c>Territory</c> assigned
/// string key, <c>Region</c> assigned integer key) and the scenarios that seed and expect them; feature <c>steps</c> holds the
/// scenarios whose steps write uuid- and string-keyed records.
/// </summary>
[Collection(CliCollection.Name)]
public class RecordKeyScenarioTests
{
    static (int Exit, string Out, string Err) Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exit = Program.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    /// <summary>The fixture without the <c>steps</c> feature: seeds, expectations, references and an integer-keyed step.</summary>
    static ScenarioFixture WithoutSteps()
    {
        var fixture = new ScenarioFixture("record-keys");
        Directory.Delete(Path.Combine(fixture.Root, "features", "steps"), true);
        fixture.Write("app.yaml", File.ReadAllText(Path.Combine(fixture.Root, "app.yaml")).Replace("features: [depot, steps]", "features: [depot]"));
        return fixture;
    }

    [Fact]
    public void Seeded_uuid_and_string_keys_are_selected_expected_and_referenced()
    {
        using var fixture = WithoutSteps();
        var result = Run("test", fixture.Root);
        Assert.True(result.Exit == 0, result.Out + result.Err);
        Assert.Contains("2 scenario(s), 2 passed, 0 failed", result.Out);
    }

    [Fact]
    public void A_key_or_reference_expectation_that_does_not_hold_is_reported()
    {
        using var fixture = WithoutSteps();
        fixture.Write("features/depot/depot.scenarios.yaml", """
            scenarios:
              - name: Wrong reference
                given:
                  Shipper: [{ name: Speedy }, { name: Slow }]
                  Territory: [{ id: EU/WEST, name: Western Europe, shipper: Speedy }]
                  Region: [{ id: 7, name: Seventh }]
                when: { update: 7, entity: Region, set: { name: Seven }, as: { user: manager.dev } }
                expect: { Territory: [{ id: EU/WEST, shipper: Slow }] }
              - name: Wrong key
                given:
                  Territory: [{ id: EU/WEST, name: Western Europe }]
                  Region: [{ id: 7, name: Seventh }]
                when: { update: 7, entity: Region, set: { name: Seven }, as: { user: manager.dev } }
                expect: { Territory: [{ id: EU/EAST }] }
            """ + "\n");
        var result = Run("test", fixture.Root);
        Assert.Equal(1, result.Exit);
        Assert.Contains("exactly one live Depot.Territory matching { id: \"EU/WEST\", shipper: \"Slow\" }", result.Out);
        Assert.Contains("exactly one live Depot.Territory matching { id: \"EU/EAST\" }", result.Out);
        Assert.Contains("Matched 0 records;", result.Out);
    }

    [Fact]
    public void A_step_on_an_unknown_string_key_names_the_selector()
    {
        using var fixture = WithoutSteps();
        fixture.Write("features/depot/depot.scenarios.yaml", """
            scenarios:
              - name: Unknown key
                given:
                  Territory: [{ id: EU/WEST, name: Western Europe }]
                when: { update: EU/NOPE, entity: Territory, set: { name: Nowhere }, as: { user: manager.dev } }
                expect: { Territory: [{ id: EU/WEST }] }
            """ + "\n");
        var result = Run("test", fixture.Root);
        Assert.Equal(1, result.Exit);
        Assert.Contains("exactly one live Depot.Territory matching 'EU/NOPE'", result.Out);
        Assert.Contains("Matched 0 distinct live records.", result.Out);
    }

    [Fact]
    public void A_fixture_without_its_assigned_key_is_refused()
    {
        using var fixture = WithoutSteps();
        fixture.Write("features/depot/depot.scenarios.yaml", """
            scenarios:
              - name: Missing key
                given:
                  Territory: [{ name: Western Europe }]
                  Region: [{ id: 7, name: Seventh }]
                when: { update: 7, entity: Region, set: { name: Seven }, as: { user: manager.dev } }
                expect: { Territory: [{ name: Western Europe }] }
            """ + "\n");
        var result = Run("test", fixture.Root);
        Assert.Equal(1, result.Exit);
        Assert.Contains("required storage field id", result.Out);
    }

    /// <summary>Steps (update, command, create, delete) on uuid- and string-keyed records. These write through the pipeline with the
    /// runtime platform context, whose audit and approval hooks take integer ids until add-record-keys groups 12 and 15.</summary>
    [Fact]
    public void Steps_update_command_create_and_delete_uuid_and_string_keyed_records()
    {
        using var fixture = new ScenarioFixture("record-keys");
        var result = Run("test", fixture.Root);
        Assert.True(result.Exit == 0, result.Out + result.Err);
        Assert.Contains("4 scenario(s), 4 passed, 0 failed", result.Out);
    }
}
