using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Tests;

/// <summary>Binding the job contracts of <c>infra/jobs.yaml</c> to the classes of the <c>jobs</c> fixture, through the matcher
/// and the loader (add-jobs-and-escalation design D6, tasks 6.1 and 6.2). Whole diagnostic sets are compared.</summary>
public sealed class JobMatcherTests : IDisposable
{
    static string Jobs => Path.Combine(Fixture.Root, "jobs");
    readonly Fixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    /// <summary>A temp copy of the fixture whose one contract is <paramref name="contract"/> (key at 7:3).</summary>
    string Variant(string contract)
    {
        var copy = _fixture.Copy(Jobs);
        File.WriteAllText(Path.Combine(copy, "infra", "jobs.yaml"),
            "jobs:\n  NightlyPremiumRefresh:\n    schedule: { cron: '0 0 2 * * ?' }\n    contract: " + contract + "\n\ncontracts:\n  " + contract
            + ":\n    kind: job\n    queries: [Catalogue.ActiveProducts]\n    commands: [Catalogue.RefreshPremium]\n");
        return copy;
    }

    static ExtensionLoadResult Load(string folder)
    {
        var loaded = ModelLoader.Load(folder);
        Assert.Empty(loaded.Diagnostics);
        var built = MetamodelBuilder.Build(loaded);
        return ExtensionLoader.Load(loaded, built.Model!, built.Notifications, built.Connectors, built.Jobs);
    }

    static List<string> Lines(ExtensionLoadResult r) => r.Diagnostics.Select(d => d.ToString()).ToList();

    static string Error(string message) => "infra/jobs.yaml:7:3: error KARU933: " + message;

    static readonly Lazy<ExtensionAssembly[]> Assemblies = new(() =>
        [ExtensionAssemblyLoader.Load(Fixture.DebugDll(Jobs, "Jobs.Extensions")), ExtensionAssemblyLoader.Load(Fixture.DebugDll(Jobs, "Jobs2.Extensions"))]);

    static JobBindingDef Binding(params string[] contracts) =>
        new([new JobDef("NightlyPremiumRefresh", "0 0 2 * * ?", contracts[0])], contracts.Select(c => new JobContractDef(c, [], [])).ToArray());

    // --- the good case ---

    [Fact]
    public void The_fixture_binds_its_job_class_and_exposes_it_in_Jobs()
    {
        var result = Load(Jobs);
        Assert.Empty(result.Diagnostics);
        Assert.False(result.HasErrors);
        var job = Assert.Single(result.Jobs);
        Assert.Equal("RefreshPremiumFlags", job.Key);
        Assert.Equal("RefreshPremiumFlags", job.Value.Contract);
        Assert.Equal("Jobs.Extensions", job.Value.Project);
        Assert.Equal("Jobs.Extensions.RefreshPremiumFlags", job.Value.Type.FullName);
        Assert.True(typeof(ScheduledJob).IsAssignableFrom(job.Value.Type));
        // The type creates a fresh instance per run.
        var a = Activator.CreateInstance(job.Value.Type);
        var b = Activator.CreateInstance(job.Value.Type);
        Assert.NotNull(a);
        Assert.NotSame(a, b);
    }

    [Fact]
    public void Job_classes_raise_no_KARU908_KARU916_or_KARU920()
    {
        var result = Load(Jobs);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is Codes.UnusedContract or Codes.UnusableImplementation or "KARU916");
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Older_overloads_ignore_jobs_and_leave_Jobs_empty()
    {
        var loaded = ModelLoader.Load(Jobs);
        var built = MetamodelBuilder.Build(loaded);
        foreach (var result in new[]
        {
            ExtensionLoader.Load(loaded, built.Model!),
            ExtensionLoader.Load(loaded, built.Model!, built.Notifications),
            ExtensionLoader.Load(loaded, built.Model!, built.Notifications, built.Connectors),
        })
        {
            Assert.Empty(result.Diagnostics);
            Assert.Empty(result.Jobs);
        }
    }

    [Fact]
    public void A_model_without_job_contracts_needs_no_assembly()
    {
        var empty = JobMatcher.Match(JobBindingDef.Empty, []);
        Assert.Empty(empty.Problems);
        Assert.Empty(empty.Bound);

        var copy = _fixture.Copy(Jobs, withBuild: false);
        File.Delete(Path.Combine(copy, "infra", "jobs.yaml"));
        var result = Load(copy);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == Codes.JobClass);
        Assert.Empty(result.Jobs);
    }

    [Fact]
    public void A_contract_nobody_names_is_not_a_problem_when_requireAll_is_false()
    {
        var result = JobMatcher.Match(Binding("Nothing"), Assemblies.Value, requireAll: false);
        Assert.Empty(result.Problems);
        Assert.Empty(result.Bound);
    }

    [Fact]
    public void Contracts_bind_in_one_pass_and_problems_keep_contract_order()
    {
        var result = JobMatcher.Match(Binding("RefreshPremiumFlags", "AbstractJob", "SharedJob"), Assemblies.Value);
        Assert.Equal(["RefreshPremiumFlags"], result.Bound.Keys);
        Assert.Equal([("AbstractJob", JobProblemKind.Unusable), ("SharedJob", JobProblemKind.Ambiguous)],
            result.Problems.Select(p => (p.Contract, p.Kind)));
    }

    [Fact]
    public void A_problem_leaves_Jobs_empty_in_the_load_result()
    {
        var result = Load(Variant("AbstractJob"));
        Assert.True(result.HasErrors);
        Assert.Empty(result.Jobs);
        Assert.Null(result.Invoker);
    }

    // --- the problems, with positions in infra/jobs.yaml ---

    [Fact]
    public void A_missing_class_is_KARU933_at_the_contract_with_a_suggestion()
    {
        var result = Load(Variant("RefreshPremiumFlag"));
        Assert.Equal([Error("No class 'RefreshPremiumFlag' deriving from ScheduledJob was found in the extension projects (did you mean 'RefreshPremiumFlags'?).")], Lines(result));
        var problem = Assert.Single(JobMatcher.Match(Binding("RefreshPremiumFlag"), Assemblies.Value).Problems);
        Assert.Equal(JobProblemKind.Missing, problem.Kind);
    }

    [Fact]
    public void A_class_not_deriving_from_ScheduledJob_is_missing()
    {
        var result = Load(Variant("NotAJob"));
        var line = Assert.Single(Lines(result));
        Assert.StartsWith(Error("No class 'NotAJob' deriving from ScheduledJob was found in the extension projects"), line);
    }

    [Fact]
    public void Two_classes_with_the_contracts_name_name_both_projects()
    {
        var result = Load(Variant("SharedJob"));
        Assert.Equal([Error("'SharedJob' is found in Jobs.Extensions and Jobs2.Extensions; rename one.")], Lines(result));
        Assert.Equal(JobProblemKind.Ambiguous, Assert.Single(JobMatcher.Match(Binding("SharedJob"), Assemblies.Value).Problems).Kind);
    }

    [Theory]
    [InlineData("AbstractJob")]
    [InlineData("HiddenJob")]
    [InlineData("NoDefaultConstructorJob")]
    public void An_unusable_class_is_KARU933_with_the_shape_message(string contract)
    {
        var result = Load(Variant(contract));
        Assert.Equal([Error($"{contract} must be a public, non-abstract class with a public parameterless constructor.")], Lines(result));
        Assert.Equal(JobProblemKind.Unusable, Assert.Single(JobMatcher.Match(Binding(contract), Assemblies.Value).Problems).Kind);
    }

    [Fact]
    public void A_throwing_constructor_is_KARU933_with_its_message()
    {
        var result = Load(Variant("ThrowingJob"));
        Assert.Equal([Error("ThrowingJob could not be created: The job cannot start.")], Lines(result));
        Assert.Equal(JobProblemKind.Throws, Assert.Single(JobMatcher.Match(Binding("ThrowingJob"), Assemblies.Value).Problems).Kind);
    }

    [Fact]
    public void A_missing_class_is_not_reported_while_a_project_is_not_built()
    {
        var copy = Variant("RefreshPremiumFlag");
        Directory.Delete(Path.Combine(copy, "extensions", "Jobs2.Extensions", "bin"), true);
        var result = Load(copy);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == Codes.JobClass);
        Assert.Contains(result.Diagnostics, d => d.Code == Codes.ExtensionNotBuilt);
    }
}
