using System.Diagnostics;

namespace Karu.Tools.Tests;

/// <summary>A temporary git repository with commits made through GIT_AUTHOR_* and GIT_COMMITTER_*.</summary>
public sealed class GitFixture : IDisposable
{
    public const string AgentEmail = "hermes@agents.karu.invalid";
    public const string AgentName = "Hermes (agent)";
    public const string HumanEmail = "sky.karthick@gmail.com";

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "karu-trailer-" + Guid.NewGuid().ToString("N"));
    public string AuthorsFile => Path.Combine(Root, ".github", "agent-authors.txt");

    public GitFixture(bool authorList = true)
    {
        Directory.CreateDirectory(Path.Combine(Root, ".github"));
        Git(null, "init", "-q");
        if (authorList) File.WriteAllText(AuthorsFile, "# agents\n\n" + AgentEmail + "\n");
    }

    /// <summary>Makes an empty commit and returns its SHA.</summary>
    public string Commit(string email, string message, string name = "Someone")
    {
        Git((name, email), "commit", "-q", "--allow-empty", "-m", message);
        return Git(null, "rev-parse", "HEAD").Trim();
    }

    public string Human(string message) => Commit(HumanEmail, message, "Karthick");
    public string Agent(string message, string email = AgentEmail) => Commit(email, message, AgentName);

    public string Git((string Name, string Email)? identity, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "-c", "commit.gpgsign=false", "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid" }) start.ArgumentList.Add(arg);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        if (identity is { } who)
        {
            start.Environment["GIT_AUTHOR_NAME"] = who.Name;
            start.Environment["GIT_AUTHOR_EMAIL"] = who.Email;
            start.Environment["GIT_COMMITTER_NAME"] = who.Name;
            start.Environment["GIT_COMMITTER_EMAIL"] = who.Email;
        }
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr.GetAwaiter().GetResult()}");
        return stdout.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        if (!Directory.Exists(Root)) return;
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(Root, recursive: true);
    }
}

[Collection("tools")]
public sealed class AgentTrailerCheckTests
{
    static ToolResult Check(GitFixture repo, string baseRev, string headRev = "HEAD") =>
        ToolRunner.RunIn(repo.Root, "agent-trailer-check", baseRev, headRev, "--authors", repo.AuthorsFile);

    [Fact]
    public void Agent_commit_with_a_trailer_passes_and_counts_are_printed()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        repo.Agent("Add thing\n\nBody text.\n\nRequested-by: Karthick <sky.karthick@gmail.com>");
        repo.Human("Human change");

        var result = Check(repo, root);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("checked 2 commit(s), 1 by agents", result.Stdout.Trim());
    }

    [Fact]
    public void Human_commit_without_a_trailer_passes()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        repo.Human("No trailer needed");

        var result = Check(repo, root);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("checked 1 commit(s), 0 by agents", result.Stdout.Trim());
    }

    [Fact]
    public void Agent_commit_without_a_trailer_fails_naming_sha_email_and_subject()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        var sha = repo.Agent("Change the model");

        var result = Check(repo, root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"{sha} {GitFixture.AgentEmail} \"Change the model\": agent commit without a Requested-by: trailer", result.Stdout);
    }

    [Fact]
    public void Only_the_failing_agent_commit_is_named()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        var good = repo.Agent("Good\n\nRequested-by: Karthick <sky.karthick@gmail.com>");
        var bad = repo.Agent("Bad");

        var result = Check(repo, root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(bad, result.Stdout);
        Assert.DoesNotContain(good, result.Stdout);
    }

    [Fact]
    public void Empty_trailer_value_fails()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        var sha = repo.Agent("Empty trailer\n\nRequested-by:");

        var result = Check(repo, root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(sha, result.Stdout);
    }

    [Fact]
    public void Mid_body_requested_by_is_not_a_trailer_and_fails()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        var sha = repo.Agent("Mid body\n\nIntro line.\nRequested-by: Karthick was mentioned here\nmore text after it\neven more text\nand the last line");

        var result = Check(repo, root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(sha, result.Stdout);
    }

    [Fact]
    public void Agent_merge_commit_without_a_trailer_fails()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        repo.Git(null, "checkout", "-q", "-b", "feature");
        repo.Human("feature work");
        repo.Git(null, "checkout", "-q", "-");
        repo.Human("mainline work");
        repo.Git((GitFixture.AgentName, GitFixture.AgentEmail), "merge", "-q", "--no-ff", "-m", "Merge feature", "feature");

        var merge = repo.Git(null, "rev-parse", "HEAD").Trim();
        Assert.Equal(2, repo.Git(null, "show", "-s", "--format=%P", "HEAD").Trim().Split(' ').Length);

        var result = Check(repo, root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"{merge} {GitFixture.AgentEmail} \"Merge feature\"", result.Stdout);
    }

    [Fact]
    public void Agent_merge_commit_with_a_trailer_passes()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        repo.Git(null, "checkout", "-q", "-b", "feature");
        repo.Human("feature work");
        repo.Git(null, "checkout", "-q", "-");
        repo.Human("mainline work");
        repo.Git((GitFixture.AgentName, GitFixture.AgentEmail), "merge", "-q", "--no-ff", "-m", "Merge feature\n\nRequested-by: Karthick <sky.karthick@gmail.com>", "feature");

        var result = Check(repo, root);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("checked 3 commit(s), 1 by agents", result.Stdout.Trim());
    }

    [Fact]
    public void Mixed_case_agent_email_is_still_an_agent()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        var sha = repo.Agent("Shouting email", email: "Hermes@Agents.Karu.Invalid");

        var result = Check(repo, root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(sha, result.Stdout);
        Assert.Contains("Hermes@Agents.Karu.Invalid", result.Stdout);
    }

    [Fact]
    public void Unknown_base_fails_with_the_resolve_message()
    {
        using var repo = new GitFixture();
        repo.Human("root");
        const string missing = "0123456789abcdef0123456789abcdef01234567";

        var result = Check(repo, missing);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"cannot resolve revision '{missing}'", result.Stdout);
        Assert.DoesNotContain("checked", result.Stdout);
    }

    [Fact]
    public void Missing_author_list_fails()
    {
        using var repo = new GitFixture(authorList: false);
        var root = repo.Human("root");
        repo.Human("next");

        var result = Check(repo, root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("author list", result.Stdout);
        Assert.Contains("not found", result.Stdout);
    }

    [Fact]
    public void The_default_author_list_is_read_from_the_working_directory()
    {
        using var repo = new GitFixture();
        var root = repo.Human("root");
        var sha = repo.Agent("Default list");

        var result = ToolRunner.RunIn(repo.Root, "agent-trailer-check", root, "HEAD");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(sha, result.Stdout);
    }

    [Fact]
    public void Missing_arguments_are_a_usage_error()
    {
        var result = ToolRunner.Run("agent-trailer-check", "main");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("usage: agent-trailer-check", result.Stderr);
    }
}
