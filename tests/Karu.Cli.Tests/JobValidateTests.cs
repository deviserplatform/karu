using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary><c>karu validate</c> with job contracts (add-jobs-and-escalation design D6, task 6.1), on the <c>jobs</c> fixture of
/// Karu.Extensions.Tests (its extension projects are built through this project's ProjectReferences).</summary>
[Collection(CliCollection.Name)]
public sealed class JobValidateTests : IDisposable
{
    readonly List<string> _temps = [];

    static string Jobs()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Extensions.Tests", "fixtures", "jobs");
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    public void Dispose()
    {
        foreach (var t in _temps)
            try { Directory.Delete(t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A temp copy of the fixture (built output included) whose one contract is <paramref name="contract"/> (key at 7:3).</summary>
    string Variant(string contract)
    {
        var to = Path.Combine(Path.GetTempPath(), "karu-jobs-cli-" + Guid.NewGuid().ToString("N"));
        _temps.Add(to);
        CopyDir(Jobs(), to);
        File.WriteAllText(Path.Combine(to, "infra", "jobs.yaml"),
            "jobs:\n  NightlyPremiumRefresh:\n    schedule: { cron: '0 0 2 * * ?' }\n    contract: " + contract + "\n\ncontracts:\n  " + contract
            + ":\n    kind: job\n    queries: [Catalogue.ActiveProducts]\n    commands: [Catalogue.RefreshPremium]\n");
        return to;
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            var target = Path.Combine(to, Path.GetFileName(f));
            File.Copy(f, target);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(f));
        }
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static void Fails(string[] expected, (int Code, string Out, string Err) run)
    {
        Assert.Equal(1, run.Code);
        Assert.Empty(run.Err);
        Assert.Equal([.. expected, "1 error(s), 0 warning(s)"], Lines(run.Out));
    }

    [Fact]
    public void The_good_fixture_is_valid()
    {
        var (code, stdout, stderr) = Run("validate", Jobs());
        Assert.Equal(0, code);
        Assert.Equal(["model is valid"], Lines(stdout));
        Assert.Empty(stderr);
    }

    [Fact]
    public void A_missing_job_class_fails_with_KARU933_at_the_contract_and_a_suggestion()
    {
        Fails(["infra/jobs.yaml:7:3: error KARU933: No class 'RefreshPremiumFlag' deriving from ScheduledJob was found in the extension projects (did you mean 'RefreshPremiumFlags'?)."],
            Run("validate", Variant("RefreshPremiumFlag")));
    }

    [Fact]
    public void Two_classes_with_the_contracts_name_fail_naming_both_projects()
    {
        Fails(["infra/jobs.yaml:7:3: error KARU933: 'SharedJob' is found in Jobs.Extensions and Jobs2.Extensions; rename one."],
            Run("validate", Variant("SharedJob")));
    }

    [Theory]
    [InlineData("AbstractJob")]
    [InlineData("HiddenJob")]
    [InlineData("NoDefaultConstructorJob")]
    public void An_abstract_hidden_or_constructorless_class_fails(string contract)
    {
        Fails([$"infra/jobs.yaml:7:3: error KARU933: {contract} must be a public, non-abstract class with a public parameterless constructor."],
            Run("validate", Variant(contract)));
    }

    [Fact]
    public void A_throwing_constructor_fails_with_its_message()
    {
        Fails(["infra/jobs.yaml:7:3: error KARU933: ThrowingJob could not be created: The job cannot start."],
            Run("validate", Variant("ThrowingJob")));
    }

    [Fact]
    public void A_class_named_like_the_contract_without_the_base_class_is_missing()
    {
        var (code, stdout, _) = Run("validate", Variant("NotAJob"));
        Assert.Equal(1, code);
        Assert.StartsWith("infra/jobs.yaml:7:3: error KARU933: No class 'NotAJob' deriving from ScheduledJob was found in the extension projects", Lines(stdout)[0]);
        Assert.Equal("1 error(s), 0 warning(s)", Lines(stdout)[^1]);
    }
}
