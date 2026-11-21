using System.Net.Mail;

namespace Karu.Tools.Tests;

public sealed class AgentAuthorsTests
{
    static string Repo => ToolRunner.Repository();

    [Fact]
    public void Author_list_names_hermes_and_holds_only_email_lines()
    {
        var lines = File.ReadAllLines(Path.Combine(Repo, ".github", "agent-authors.txt"))
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();

        Assert.Contains("hermes@agents.karu.invalid", lines);
        foreach (var line in lines)
        {
            Assert.True(MailAddress.TryCreate(line, out var address) && address.Address == line, $"not an email: '{line}'");
        }
    }

    static string IdentitySection()
    {
        var guide = File.ReadAllText(Path.Combine(Repo, "samples", "backoffice", "AGENTS.md")).Replace("\r\n", "\n");
        var start = guide.IndexOf("\n## Agent identity\n", StringComparison.Ordinal);
        Assert.True(start >= 0, "no '## Agent identity' section");
        var next = guide.IndexOf("\n## ", start + 4, StringComparison.Ordinal);
        return next < 0 ? guide[start..] : guide[start..next];
    }

    [Fact]
    public void Guide_identity_section_shows_the_commit_command_and_the_global_config_rule()
    {
        var section = IdentitySection();

        Assert.Contains("Hermes (agent)", section);
        Assert.Contains("hermes@agents.karu.invalid", section);
        Assert.Contains("--trailer \"Requested-by:", section);
        Assert.Contains("GIT_AUTHOR_EMAIL", section);
        Assert.Contains("GIT_COMMITTER_EMAIL", section);
        Assert.Contains("git -c user.name=", section);
        Assert.Contains("never", section, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("git config --global", section);
        Assert.Contains(".github/agent-authors.txt", section);
        Assert.Contains("Human commits need no trailer", section);
    }

    [Fact]
    public void Guide_identity_section_is_the_last_section()
    {
        var guide = File.ReadAllLines(Path.Combine(Repo, "samples", "backoffice", "AGENTS.md"));
        var headings = guide.Where(l => l.StartsWith("## ", StringComparison.Ordinal)).ToList();

        Assert.Equal("## Agent identity", headings[^1]);
        Assert.Equal("## Commit trailers", headings[^2]);
        Assert.True(guide.Length <= 120);
    }
}
