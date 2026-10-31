namespace Karu.Runtime.Tests;

public class ModelCommitResolverTests
{
    private static string? NoEnv(string _) => null;

    private static (string Repo, string Model) NewRepo()
    {
        var repo = TestSupport.NewTempDir();
        var model = Path.Combine(repo, "model");
        Directory.CreateDirectory(model);
        File.WriteAllText(Path.Combine(model, "a.yaml"), "a: 1\n");
        TestSupport.Git(repo, "init", "-q");
        TestSupport.Git(repo, "add", "-A");
        TestSupport.Git(repo, "commit", "-q", "-m", "init");
        return (repo, model);
    }

    [Fact]
    public void Clean_repository_gives_head_sha()
    {
        var (repo, model) = NewRepo();
        var result = ModelCommitResolver.Resolve(model, NoEnv);
        Assert.Equal(TestSupport.Git(repo, "rev-parse", "HEAD"), result.Commit);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void Uncommitted_change_under_model_adds_dirty_suffix()
    {
        var (repo, model) = NewRepo();
        File.WriteAllText(Path.Combine(model, "a.yaml"), "a: 2\n");
        Assert.Equal(TestSupport.Git(repo, "rev-parse", "HEAD") + "-dirty", ModelCommitResolver.Resolve(model, NoEnv).Commit);
    }

    [Fact]
    public void Untracked_file_under_model_counts_as_dirty()
    {
        var (repo, model) = NewRepo();
        File.WriteAllText(Path.Combine(model, "new.yaml"), "b: 1\n");
        Assert.EndsWith("-dirty", ModelCommitResolver.Resolve(model, NoEnv).Commit);
    }

    [Fact]
    public void Change_outside_model_folder_is_not_dirty()
    {
        var (repo, model) = NewRepo();
        File.WriteAllText(Path.Combine(repo, "other.txt"), "x");
        Assert.Equal(TestSupport.Git(repo, "rev-parse", "HEAD"), ModelCommitResolver.Resolve(model, NoEnv).Commit);
    }

    [Fact]
    public void Environment_override_wins_without_consulting_git()
    {
        var notARepo = TestSupport.NewTempDir();
        var result = ModelCommitResolver.Resolve(notARepo, n => n == "KARU_MODEL_COMMIT" ? "abc123" : null);
        Assert.Equal("abc123", result.Commit);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void Folder_outside_a_repository_gives_unknown_with_warning()
    {
        var result = ModelCommitResolver.Resolve(TestSupport.NewTempDir(), NoEnv);
        Assert.Equal("unknown", result.Commit);
        Assert.NotNull(result.Warning);
    }

    [Fact]
    public void Repository_without_commits_gives_unknown()
    {
        var repo = TestSupport.NewTempDir();
        TestSupport.Git(repo, "init", "-q");
        Assert.Equal("unknown", ModelCommitResolver.Resolve(repo, NoEnv).Commit);
    }
}
