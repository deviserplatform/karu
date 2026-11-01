using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>The development identity outside Development (task 10.3; spec access-control "Refused in production").</summary>
public class DevIdentityStartupTests
{
    private static string AccessModel()
    {
        var model = TestSupport.CopyFixture("catalogue-access");
        TestSupport.Migrate(model);
        return model;
    }

    private static IDisposable CleanEnvironment() => TestSupport.SetEnv(
        ("KARU_MODEL_COMMIT", "test"), ("ASPNETCORE_ENVIRONMENT", null), ("DOTNET_ENVIRONMENT", null));

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData(null)] // no --environment: the default environment is Production
    public void Dev_identity_is_refused_outside_development_with_exit_2(string? environment)
    {
        string[] args = environment is null ? [] : ["--environment", environment];
        var model = AccessModel();
        using var env = CleanEnvironment();
        var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(model), args));
        Assert.Equal(2, ex.ExitCode);
        var m = Assert.Single(ex.Messages);
        Assert.Equal(DevIdentity.RefusedMessage, m);
        Assert.Contains("development only", m);
        Assert.Contains("--environment Development", m);
    }

    [Fact]
    public void Aspnetcore_environment_production_is_refused()
    {
        var model = AccessModel();
        using var env = CleanEnvironment();
        using var prod = TestSupport.SetEnv(("ASPNETCORE_ENVIRONMENT", "Production"));
        Assert.Equal(2, Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(model), [])).ExitCode);
    }

    [Fact]
    public void Refusal_comes_before_migration_status()
    {
        var model = TestSupport.CopyFixture("catalogue-access"); // not migrated: would otherwise exit 3
        using var env = CleanEnvironment();
        var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(model), ["--environment", "Production"]));
        Assert.Equal(2, ex.ExitCode);
        Assert.Equal(DevIdentity.RefusedMessage, Assert.Single(ex.Messages));
    }

    [Fact]
    public void Dev_identity_starts_in_development_without_the_no_roles_warning()
    {
        var model = AccessModel();
        using var env = CleanEnvironment();
        var logs = new CapturingLoggerProvider();
        using var app = RuntimeHost.Build(new RuntimeOptions(model), ["--environment", "Development"], b => b.AddProvider(logs));
        Assert.Contains(logs.Messages, m => m.StartsWith("Karu runtime starting"));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(RuntimeHost.NoRolesWarning));
    }

    [Fact]
    public void Model_without_identity_starts_in_production_and_warns_that_access_checks_are_off()
    {
        var model = TestSupport.CopyFixture("catalogue-ui");
        TestSupport.Migrate(model);
        using var env = CleanEnvironment();
        var logs = new CapturingLoggerProvider();
        using var app = RuntimeHost.Build(new RuntimeOptions(model), ["--environment", "Production"], b => b.AddProvider(logs));
        Assert.Single(logs.Messages, m => m == "the model declares no roles: access checks are off");
    }
}
