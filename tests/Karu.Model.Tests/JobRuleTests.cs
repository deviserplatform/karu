using Karu.Metamodel.Infra;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Shared helpers of the group 4 rule tests: load a jobs-* or escalation-* fixture and find a token's position.</summary>
static class JobFixtures
{
    public const string Jobs = "infra/jobs.yaml";
    public const string Catalogue = "features/catalogue/catalogue.app.yaml";

    public static string Dir(string fixture) => Path.Combine(TestPaths.Fixtures, fixture);
    public static IReadOnlyList<Diagnostic> Load(string fixture) => ModelLoader.Load(Dir(fixture)).Diagnostics;

    /// <summary>(line, column) of the <paramref name="occurrence"/>th <paramref name="token"/> in a fixture file.</summary>
    public static (int Line, int Col) At(string fixture, string file, string token, int occurrence = 1)
    {
        var text = File.ReadAllText(Path.Combine(Dir(fixture), file));
        var offset = -1;
        for (var i = 0; i < occurrence; i++) offset = text.IndexOf(token, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found in {file}");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    /// <summary>The one diagnostic of a fixture, checked for severity, code, file and the position of <paramref name="token"/>.</summary>
    public static Diagnostic Single(string fixture, string code, string file, string token, int occurrence = 1, Severity severity = Severity.Error)
    {
        var d = Assert.Single(Load(fixture));
        Assert.Equal((severity, code, file, At(fixture, file, token, occurrence)), (d.Severity, d.Code, d.File, (d.Line, d.Col)));
        return d;
    }
}

/// <summary>Job references, contract lists and job and contract names of infra/jobs.yaml (add-jobs-and-escalation group 4,
/// KARU710 and KARU305). Each jobs-* fixture's expected.txt pins the exact set of diagnostics (ModelLoaderTests).</summary>
public class JobRuleTests
{
    [Theory]
    [InlineData("jobs-valid")]
    [InlineData("jobs-none")]
    [InlineData("jobs-cron-valid")]
    [InlineData("jobs-cron-seven-field")]
    public void Clean_models_have_no_diagnostics(string fixture) => Assert.Empty(JobFixtures.Load(fixture));

    [Fact]
    public void Unknown_query_with_suggestion()
    {
        var d = JobFixtures.Single("jobs-unknown-query", Codes.JobReference, JobFixtures.Jobs, "Catalogue.ActiveProduct]");
        Assert.Equal("No query 'Catalogue.ActiveProduct' exists (did you mean 'Catalogue.ActiveProducts'?).", d.Message);
    }

    [Fact]
    public void Unknown_command_with_suggestion()
    {
        var d = JobFixtures.Single("jobs-unknown-command", Codes.JobReference, JobFixtures.Jobs, "Catalogue.RefreshPremiums");
        Assert.Equal("No command 'Catalogue.RefreshPremiums' exists (did you mean 'Catalogue.RefreshPremium'?).", d.Message);
    }

    [Fact]
    public void Unknown_feature_suggests_the_qualified_name()
    {
        var d = JobFixtures.Single("jobs-unknown-feature", Codes.JobReference, JobFixtures.Jobs, "Catalog.ActiveProducts");
        Assert.Equal("No query 'Catalog.ActiveProducts' exists (did you mean 'Catalogue.ActiveProducts'?).", d.Message);
    }

    [Fact]
    public void Command_a_user_may_run()
    {
        var d = JobFixtures.Single("jobs-command-user-role", Codes.JobReference, JobFixtures.Jobs, "Catalogue.DiscontinueProduct");
        Assert.Equal("A job runs commands as System, so Catalogue.DiscontinueProduct needs exactly [System] permission; it has [Manager].", d.Message);
    }

    [Fact]
    public void Approval_completion_command()
    {
        var d = JobFixtures.Single("jobs-approval-completion", Codes.JobReference, JobFixtures.Jobs, "Catalogue.PublishProduct");
        Assert.Equal("Catalogue.PublishProduct completes Catalogue.ProductApproval; only the approval may run it.", d.Message);
    }

    [Fact]
    public void Unqualified_names_are_refused_with_the_qualified_form()
    {
        var all = JobFixtures.Load("jobs-unqualified");
        Assert.Equal(2, all.Count);
        Assert.All(all, d => Assert.Equal((Severity.Error, Codes.JobReference, JobFixtures.Jobs), (d.Severity, d.Code, d.File)));
        var query = all.Single(d => d.Message.Contains("Catalogue.ActiveProducts"));
        Assert.Equal("Names in infra/jobs.yaml are written Feature.Name (did you mean 'Catalogue.ActiveProducts'?).", query.Message);
        Assert.Equal(JobFixtures.At("jobs-unqualified", JobFixtures.Jobs, "ActiveProducts"), (query.Line, query.Col));
        var command = all.Single(d => d.Message.Contains("Catalogue.RefreshPremium"));
        Assert.Equal("Names in infra/jobs.yaml are written Feature.Name (did you mean 'Catalogue.RefreshPremium'?).", command.Message);
        Assert.Equal(JobFixtures.At("jobs-unqualified", JobFixtures.Jobs, "RefreshPremium]"), (command.Line, command.Col));
    }

    [Fact]
    public void Unused_contract_is_a_warning_at_the_contract_key()
    {
        var d = JobFixtures.Single("jobs-unused-contract", Codes.JobReference, JobFixtures.Jobs, "Cleanup:", severity: Severity.Warning);
        Assert.Equal("Job contract 'Cleanup' is not used by any job.", d.Message);
        Assert.False(ModelLoader.Load(JobFixtures.Dir("jobs-unused-contract")).HasErrors);
    }

    [Fact]
    public void Unknown_contract_with_suggestion_and_the_contract_it_left_unused()
    {
        var all = JobFixtures.Load("jobs-unknown-contract");
        var error = Assert.Single(all, d => d.Severity == Severity.Error);
        Assert.Equal("No job contract 'RefreshPremiumFlag' is declared in infra/jobs.yaml (did you mean 'RefreshPremiumFlags'?).", error.Message);
        Assert.Equal((JobFixtures.Jobs, JobFixtures.At("jobs-unknown-contract", JobFixtures.Jobs, "RefreshPremiumFlag\n")), (error.File, (error.Line, error.Col)));
        var warning = Assert.Single(all, d => d.Severity == Severity.Warning);
        Assert.Equal("Job contract 'RefreshPremiumFlags' is not used by any job.", warning.Message);
    }

    [Fact]
    public void Create_command_is_refused()
    {
        var d = JobFixtures.Single("jobs-create-command", Codes.JobReference, JobFixtures.Jobs, "Catalogue.CreateProduct");
        Assert.Equal("Catalogue.CreateProduct is a kind: create command; a job runs custom commands only.", d.Message);
    }

    [Fact]
    public void Name_listed_twice_is_reported_at_the_second_item()
    {
        var d = JobFixtures.Single("jobs-duplicate", Codes.JobReference, JobFixtures.Jobs, "Catalogue.ActiveProducts", occurrence: 2);
        Assert.Equal("Catalogue.ActiveProducts is listed twice.", d.Message);
    }

    [Fact]
    public void Job_name_must_be_PascalCase()
    {
        var d = JobFixtures.Single("jobs-camel-job-name", Codes.NameCasing, JobFixtures.Jobs, "nightlyPremiumRefresh");
        Assert.Equal("job name 'nightlyPremiumRefresh' must be PascalCase, e.g. NightlyPremiumRefresh", d.Message);
    }

    [Fact]
    public void Contract_name_must_be_PascalCase_and_gets_no_unused_warning()
    {
        var all = JobFixtures.Load("jobs-camel-contract-name");
        var casing = Assert.Single(all, d => d.Code == Codes.NameCasing);
        Assert.Equal("job contract name 'refreshPremiumFlags' must be PascalCase, e.g. RefreshPremiumFlags", casing.Message);
        Assert.Equal(JobFixtures.At("jobs-camel-contract-name", JobFixtures.Jobs, "refreshPremiumFlags:"), (casing.Line, casing.Col));
        Assert.DoesNotContain(all, d => d.Severity == Severity.Warning);
    }

    [Fact]
    public void Contract_lists_of_other_files_are_checked_only_when_the_jobs_file_is_sound()
    {
        // A structural error in infra/jobs.yaml leaves the job rules silent: the schema error is the one to fix.
        var dir = Path.Combine(Path.GetTempPath(), "karu-jobrules-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var file in Directory.GetFiles(JobFixtures.Dir("jobs-valid"), "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(dir, Path.GetRelativePath(JobFixtures.Dir("jobs-valid"), file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            var path = Path.Combine(dir, JobFixtures.Jobs);
            File.WriteAllText(path, File.ReadAllText(path).Replace("kind: job", "kind: commandHandler").Replace("Catalogue.ActiveProducts", "Catalogue.Nope"));
            var diags = ModelLoader.Load(dir).Diagnostics;
            Assert.DoesNotContain(diags, d => d.Code == Codes.JobReference);
            Assert.Contains(diags, d => d.Code.StartsWith("KARU2", StringComparison.Ordinal));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Valid_fixture_builds_the_binding_the_rules_checked()
    {
        var jobs = MetamodelBuilder.Build(JobFixtures.Dir("jobs-valid")).Jobs;
        Assert.Equal(["Catalogue.ActiveProducts"], jobs.FindContract("RefreshPremiumFlags")!.Queries);
        Assert.Equal(JobBindingDef.EscalationJob, "karu.ApprovalEscalation");
    }
}
