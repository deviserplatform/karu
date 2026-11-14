using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>Schema part of add-jobs-and-escalation group 1: infra/jobs.yaml (design D2).</summary>
public class JobSchemaTests
{
    const string Jobs = """
        jobs:
          NightlyPremiumRefresh:
            schedule: { cron: '0 0 2 * * ?' }
            contract: RefreshPremiumFlags
        contracts:
          RefreshPremiumFlags:
            kind: job
            queries: [Catalogue.ActiveProducts]
            commands: [Catalogue.RefreshPremium]
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, "infra/jobs.yaml", diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, SchemaCheck.Jobs));
        return diagnostics;
    }

    static (int Line, int Col) At(string text, string token)
    {
        var offset = text.IndexOf(token, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    [Fact]
    public void Sample_jobs_file_passes_the_schema() => Assert.Empty(Check(Jobs));

    [Theory]
    [InlineData("jobs: {}")]
    [InlineData("contracts: { Only: { kind: job, queries: [A.B] } }")]
    [InlineData("{}")]
    public void Either_section_alone_or_none_is_valid(string yaml) => Assert.Empty(Check(yaml));

    [Fact]
    public void Top_level_key_misspelt_lists_jobs_and_contracts()
    {
        var yaml = Jobs.Replace("jobs:", "job:");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Equal("infra/jobs.yaml", d.File);
        Assert.Equal(At(yaml, "job:"), (d.Line, d.Col));
        Assert.Contains("unknown key 'job'", d.Message);
        Assert.EndsWith("Allowed keys: jobs, contracts", d.Message);
    }

    [Fact]
    public void Misspelt_schedule_key_lists_cron()
    {
        var yaml = Jobs.Replace("cron:", "crn:");
        var errors = Check(yaml);
        var d = Assert.Single(errors, e => e.Code == Codes.UnknownKey);
        Assert.Equal(At(yaml, "crn"), (d.Line, d.Col));
        Assert.Contains("unknown key 'crn'", d.Message);
        Assert.Contains("Did you mean 'cron'?", d.Message);
        Assert.EndsWith("Allowed keys: cron", d.Message);
    }

    [Fact]
    public void Contract_of_another_kind_is_refused_at_kind()
    {
        var yaml = Jobs.Replace("kind: job", "kind: commandHandler");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.NotAllowedValue, d.Code);
        Assert.Equal(At(yaml, "commandHandler"), (d.Line, d.Col));
        Assert.Contains("'commandHandler' is not allowed as 'kind'", d.Message);
        Assert.EndsWith("Use one of: job", d.Message);
        Assert.Equal("job contracts take kind: job",
            System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Schemas, "jobs.schema.json")))
                .RootElement.GetProperty("definitions").GetProperty("jobContract").GetProperty("properties").GetProperty("kind").GetProperty("description").GetString());
    }

    [Fact]
    public void Contract_without_kind_is_refused()
    {
        var yaml = Jobs.Replace("    kind: job\n", "");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.MissingRequired, d.Code);
        Assert.Contains("missing required key 'kind'", d.Message);
    }

    [Fact]
    public void Contract_with_neither_list_is_refused()
    {
        var yaml = "contracts:\n  Empty:\n    kind: job\n";
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.MissingRequired, d.Code);
        Assert.Contains("missing required key 'queries'", d.Message);
        Assert.Contains("contract 'Empty'", d.Message);
        Assert.Equal((2, 3), (d.Line, d.Col));
    }

    [Theory]
    [InlineData("queries: []")]
    [InlineData("commands: []")]
    [InlineData("queries: ['']")]
    [InlineData("queries: A.B")]
    [InlineData("queries: [A.B, 3]")]
    public void Lists_are_not_empty_and_hold_names(string list)
    {
        var errors = Check($"contracts:\n  C:\n    kind: job\n    {list}\n");
        Assert.NotEmpty(errors);
        Assert.All(errors, d => { Assert.True(d.Line > 0 && d.Col > 0); Assert.Equal("infra/jobs.yaml", d.File); });
    }

    [Fact]
    public void Job_without_contract_is_refused()
    {
        var yaml = Jobs.Replace("    contract: RefreshPremiumFlags\n", "");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.MissingRequired, d.Code);
        Assert.Contains("missing required key 'contract'", d.Message);
        Assert.Contains("job 'NightlyPremiumRefresh'", d.Message);
    }

    [Fact]
    public void Job_without_schedule_or_cron_is_refused()
    {
        var noSchedule = Jobs.Replace("    schedule: { cron: '0 0 2 * * ?' }\n", "");
        Assert.Contains("missing required key 'schedule'", Assert.Single(Check(noSchedule)).Message);
        var noCron = Jobs.Replace("{ cron: '0 0 2 * * ?' }", "{}");
        Assert.Contains("missing required key 'cron'", Assert.Single(Check(noCron)).Message);
        Assert.NotEmpty(Check(Jobs.Replace("'0 0 2 * * ?'", "''")));
    }

    [Theory]
    [InlineData("contract: RefreshPremiumFlags", "contract: refreshPremiumFlags")]
    [InlineData("contract: RefreshPremiumFlags", "contract: Catalogue.RefreshPremiumFlags")]
    [InlineData("contract: RefreshPremiumFlags", "contract: RefreshPremiumFlags\n    extra: true")]
    [InlineData("kind: job", "kind: job\n    extra: true")]
    public void Other_invalid_shapes_have_positioned_errors(string from, string to)
    {
        var errors = Check(Jobs.Replace(from, to));
        Assert.NotEmpty(errors);
        Assert.All(errors, d => { Assert.True(d.Line > 0 && d.Col > 0); });
    }

    [Fact]
    public void Names_are_not_checked_for_case_by_the_schema()
    {
        // PascalCase of job and contract names is KARU305 (a rule, group 4), not a schema matter.
        Assert.Empty(Check(Jobs.Replace("NightlyPremiumRefresh", "nightly")));
    }
}
