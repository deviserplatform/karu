using Dapper;
using Karu.Model.Scenarios;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioNullabilityTests
{
    [Theory]
    [InlineData("{ city: null, unit: 7, state: On }", null, 7, "On")]
    [InlineData("{ city: Berlin, unit: null, state: On }", "Berlin", null, "On")]
    [InlineData("{ city: Berlin, unit: 7, state: null }", "Berlin", 7, null)]
    public void Optional_value_parts_accept_explicit_null_in_setup_and_expectations(string note, string? city, int? unit, string? state)
    {
        using var fixture = Fixture(note);
        using var suite = ScenarioSeedTests.Prepare(fixture);
        using (var context = suite.OpenCase(suite.Cases[0]))
        {
            new ScenarioSeeder(context).Seed("clock");
            using var connection = context.Provider.Connections.Open();
            var entity = context.Model.FindEntity("Clock.Entry")!;
            var row = Assert.Single(new ScenarioRecordResolver(context.Provider, context.Model).Rows(entity, connection));
            Assert.Equal(city, row["note.city"]);
            Assert.Equal(unit == null ? null : (object)(long)unit.Value, row["note.unit"]);
            Assert.Equal(state, row["note.state"]);
        }
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(0, Karu.Cli.Program.Run(["test", fixture.Root], output, error));
        Assert.Contains("1 scenario(s), 1 passed, 0 failed", output.ToString());
        Assert.Equal("", error.ToString());
    }

    [Theory]
    [InlineData("{ city: null, unit: 7, state: On }", "city")]
    [InlineData("{ city: Berlin, unit: null, state: On }", "unit")]
    [InlineData("{ city: Berlin, unit: 7, state: null }", "state")]
    public void Required_value_parts_still_refuse_explicit_null(string note, string field)
    {
        using var fixture = Fixture(note, required: true);
        var prepared = ScenarioPreparation.Prepare(fixture.Root);
        Assert.False(prepared.Succeeded);
        Assert.Null(prepared.Suite);
        Assert.Contains(prepared.Diagnostics, diagnostic => diagnostic.Code == "KARU328"
            && diagnostic.File == "features/clock/clock.scenarios.yaml"
            && diagnostic.Line == 3 && diagnostic.Message.Contains("field '" + field + "'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{ city: 42, unit: 7, state: On }", "city")]
    [InlineData("{ city: Berlin, unit: '7', state: On }", "unit")]
    [InlineData("{ city: Berlin, unit: 7, state: Unknown }", "state")]
    public void Optional_parts_still_validate_non_null_storage_types(string note, string field)
    {
        using var fixture = Fixture(note);
        var prepared = ScenarioPreparation.Prepare(fixture.Root);
        Assert.False(prepared.Succeeded);
        Assert.Null(prepared.Suite);
        Assert.Contains(prepared.Diagnostics, diagnostic => diagnostic.Code == "KARU328"
            && diagnostic.Message.Contains("field '" + field + "'", StringComparison.Ordinal));
    }

    static ScenarioFixture Fixture(string note, bool required = false)
    {
        var fixture = new ScenarioFixture("context/clock");
        const string app = "features/clock/clock.app.yaml";
        var original = File.ReadAllText(Path.Combine(fixture.Root, app));
        fixture.Write(app, "valueObjects:\n  Note:\n    fields:\n      city: { type: string, required: true }\n"
            + "      unit: { type: int, required: true }\n      state: { type: enum, required: true, values: [On, Off] }\n"
            + original.Replace("      createdAt:", "      note: { value: Note, required: " + required.ToString().ToLowerInvariant() + " }\n      createdAt:", StringComparison.Ordinal));
        fixture.Write("features/clock/clock.scenarios.yaml", "scenarios: []\n");
        Directory.Delete(Path.Combine(fixture.Root, "migrations"), true);
        var migrations = new StringWriter();
        Assert.True(Karu.Cli.Program.Run(["migrations", "add", fixture.Root, "nullable_parts"], migrations, migrations) == 0, migrations.ToString());
        fixture.Write("features/clock/clock.scenarios.yaml", "scenarios:\n  - name: Nullable value parts\n"
            + "    given: { Entry: [{ key: partial, note: " + note + " }] }\n"
            + "    when: { command: Touch, on: partial, as: { role: Manager } }\n"
            + "    expect: { Entry: [{ key: partial, note: " + note + " }] }\n");
        return fixture;
    }
}
