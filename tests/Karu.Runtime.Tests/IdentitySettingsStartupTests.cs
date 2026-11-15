using Karu.Runtime.Identity;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>The provider's settings at startup (add-oidc-sign-in group 8.2, 8.4; spec identity-provider "Provider settings at
/// startup", D4 KARU709 and KARU934 texts). Every test uses a temp user secrets store, never the developer's own.</summary>
public class IdentitySettingsStartupTests
{
    private const string FixLine = "model has errors; fix them (see `karu validate`) before starting the runtime";

    /// <summary>A user secrets store of a temp HOME holding <paramref name="secrets"/> for the model "backoffice".</summary>
    private static IDisposable UserSecrets(params (string Name, string Value)[] secrets)
    {
        var home = TestSupport.NewTempDir();
        if (secrets.Length > 0)
        {
            var json = "{" + string.Join(",", secrets.Select(s => $"\"{s.Name}\":\"{s.Value}\"")) + "}";
            foreach (var folder in new[] { Path.Combine(home, ".microsoft", "usersecrets", "karu-backoffice"), Path.Combine(home, "Microsoft", "UserSecrets", "karu-backoffice") })
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "secrets.json"), json);
            }
        }
        return TestSupport.SetEnv(("HOME", home), ("APPDATA", home), ("USERPROFILE", home), ("DOTNET_USER_SECRETS_FALLBACK_DIR", null));
    }

    [Fact]
    public void Missing_secret_is_KARU709_at_clientSecret_and_names_the_variable_never_a_value()
    {
        var model = IdentityTestSupport.Model("oidc-and-dev");
        using var secrets = UserSecrets();
        using var env = IdentityTestSupport.Env(settings: true, secret: false);
        var ex = IdentityTestSupport.Refused(model, "Development", "oidc");
        Assert.Equal(2, ex.Messages.Count);
        // infra/identity.yaml of the fixture: line 13 holds clientSecret, whose value `{ secret: ... }` is at its `secret` key.
        Assert.StartsWith("infra/identity.yaml:13:", ex.Messages[0]);
        Assert.EndsWith(": error KARU709: provider needs 'clientSecret' from the environment variable KARU_OIDC_CLIENT_SECRET, which is not set; "
            + "set it in the environment, or in Development run dotnet user-secrets set KARU_OIDC_CLIENT_SECRET <value> --id karu-backoffice.", ex.Messages[0]);
        Assert.Equal(FixLine, ex.Messages[1]);
        Assert.DoesNotContain(ex.Messages, m => m.Contains(IdentityTestSupport.Authority) || m.Contains(IdentityTestSupport.ClientId));
    }

    [Fact]
    public void Missing_setting_is_KARU709_at_authority()
    {
        var model = IdentityTestSupport.Model("oidc");
        using var secrets = UserSecrets();
        using var env = IdentityTestSupport.Env(settings: true, authority: false);
        var ex = IdentityTestSupport.Refused(model, "Production");
        Assert.StartsWith("infra/identity.yaml:3:", ex.Messages[0]);
        Assert.EndsWith(": error KARU709: provider needs 'authority' from the configuration key Identity:Authority, which has no value; "
            + "set it in configuration, e.g. the environment variable Identity__Authority.", ex.Messages[0]);
        Assert.Equal(2, ex.Messages.Count);
    }

    [Fact]
    public void Every_missing_value_is_reported_in_file_order_before_the_migration_check()
    {
        var model = TestSupport.CopyFixture("oidc"); // not migrated: the migration check would exit 3
        using var secrets = UserSecrets();
        using var env = IdentityTestSupport.Env(settings: false);
        var ex = IdentityTestSupport.Refused(model, "Production");
        Assert.Equal(4, ex.Messages.Count);
        Assert.Contains("'authority'", ex.Messages[0]);
        Assert.Contains("'clientId'", ex.Messages[1]);
        Assert.Contains("'clientSecret'", ex.Messages[2]);
    }

    [Fact]
    public void Dev_identity_needs_no_provider_values()
    {
        var model = IdentityTestSupport.Model("oidc-and-dev");
        using var secrets = UserSecrets();
        using var env = IdentityTestSupport.Env();
        var logs = new CapturingLoggerProvider();
        using var app = IdentityTestSupport.Build(model, "Development", null, logs);
        Assert.Contains(logs.Messages, m => m.StartsWith("Karu runtime starting"));
        Assert.DoesNotContain(logs.Messages, m => m.Contains("KARU709"));
    }

    [Fact]
    public void Secret_is_read_from_the_user_secrets_store_in_development_only()
    {
        var model = IdentityTestSupport.Model("oidc");
        using var secrets = UserSecrets(("KARU_OIDC_CLIENT_SECRET", IdentityTestSupport.Secret));
        using var env = IdentityTestSupport.Env(settings: true, secret: false);
        var logs = new CapturingLoggerProvider();
        using (var app = IdentityTestSupport.Build(model, "Development", null, logs))
            Assert.Contains(logs.Messages, m => m.StartsWith("Karu runtime starting"));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(IdentityTestSupport.Secret));
        var ex = IdentityTestSupport.Refused(model, "Production");
        Assert.Contains("'clientSecret'", ex.Messages[0]);
        Assert.DoesNotContain(ex.Messages, m => m.Contains(IdentityTestSupport.Secret));
    }

    [Fact]
    public void Values_are_hidden_in_ToString()
    {
        var values = new IdentityProviderValues(IdentityTestSupport.Authority, IdentityTestSupport.ClientId, IdentityTestSupport.Secret);
        var text = values.ToString();
        Assert.DoesNotContain(IdentityTestSupport.Authority, text);
        Assert.DoesNotContain(IdentityTestSupport.ClientId, text);
        Assert.DoesNotContain(IdentityTestSupport.Secret, text);
        Assert.DoesNotContain(IdentityTestSupport.Secret, $"{values}");
    }

    [Fact]
    public void Missing_adapter_class_is_KARU934_at_claimMapping_and_exits_2()
    {
        var model = IdentityTestSupport.Model("oidc", m =>
            File.AppendAllText(Path.Combine(m, "infra", "identity.yaml"), "  claimMapping: MapGroups\n"));
        using var secrets = UserSecrets();
        using var env = IdentityTestSupport.Env(settings: true);
        var ex = IdentityTestSupport.Refused(model, "Production");
        var line = Assert.Single(ex.Messages, m => m.Contains("KARU934"));
        Assert.StartsWith("infra/identity.yaml:6:", line);
        Assert.EndsWith("error KARU934: No class MapGroups deriving from IdentityAdapter is in the extension projects.", line);
        Assert.Equal(FixLine, ex.Messages[^1]);
    }
}
