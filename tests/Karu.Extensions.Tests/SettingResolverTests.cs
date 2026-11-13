using Karu.Extensions.Ports;
using Karu.Metamodel.Infra;

namespace Karu.Extensions.Tests;

public class SettingResolverTests
{
    const string Port = "Customers.TaxRegistry";

    static ConnectorBindingDef Binding(params SettingRefDef[] settings) =>
        new([new PortBindingDef(Port, "HttpTaxRegistry", settings, PortBindingDef.DefaultTimeout)]);

    static readonly SettingRefDef BaseUrl = new("baseUrl", SettingSource.Setting, "TaxRegistry:BaseUrl");
    static readonly SettingRefDef ApiKey = new("apiKey", SettingSource.Secret, "TAX_REGISTRY_API_KEY");

    static IReadOnlyDictionary<string, IReadOnlyList<string>> Needs(params string[] keys) =>
        new Dictionary<string, IReadOnlyList<string>> { [Port] = keys };

    static Func<string, string?> From(params (string, string?)[] pairs) => name => pairs.FirstOrDefault(p => p.Item1 == name).Item2;
    static readonly Func<string, string?> None = _ => null;
    static readonly Func<string, string?> Throws = n => throw new InvalidOperationException("read " + n);

    [Fact]
    public void A_setting_comes_from_configuration_and_a_secret_from_the_environment()
    {
        var r = SettingResolver.Resolve(Binding(BaseUrl, ApiKey), Needs("baseUrl", "apiKey"),
            From(("TaxRegistry:BaseUrl", "https://registry.example")), From(("TAX_REGISTRY_API_KEY", "k-7f3c9a")), null);
        Assert.Empty(r.Missing);
        var settings = r.Values[Port];
        Assert.Equal("https://registry.example", settings["baseUrl"]);
        Assert.Equal("k-7f3c9a", settings["apiKey"]);
    }

    [Fact]
    public void A_secret_comes_from_user_secrets_only_when_the_lookup_is_given()
    {
        var us = From(("TAX_REGISTRY_API_KEY", "k-7f3c9a"));
        var with = SettingResolver.Resolve(Binding(ApiKey), Needs("apiKey"), None, None, us);
        Assert.Empty(with.Missing);
        Assert.Equal("k-7f3c9a", with.Values[Port]["apiKey"]);

        var without = SettingResolver.Resolve(Binding(ApiKey), Needs("apiKey"), None, None, null);
        Assert.Equal(new MissingSetting(Port, "apiKey", SettingSource.Secret, "TAX_REGISTRY_API_KEY"), Assert.Single(without.Missing));
    }

    [Fact]
    public void The_environment_wins_over_user_secrets()
    {
        var r = SettingResolver.Resolve(Binding(ApiKey), Needs("apiKey"), None,
            From(("TAX_REGISTRY_API_KEY", "k-env111")), From(("TAX_REGISTRY_API_KEY", "k-user22")));
        Assert.Equal("k-env111", r.Values[Port]["apiKey"]);
    }

    [Fact]
    public void Empty_counts_as_missing_and_falls_through_to_user_secrets()
    {
        var r = SettingResolver.Resolve(Binding(BaseUrl, ApiKey), Needs("baseUrl", "apiKey"),
            From(("TaxRegistry:BaseUrl", "")), From(("TAX_REGISTRY_API_KEY", "")), From(("TAX_REGISTRY_API_KEY", "k-user22")));
        Assert.Equal(["baseUrl"], r.Missing.Select(m => m.Key));
        Assert.Equal("k-user22", r.Values[Port]["apiKey"]);
    }

    [Fact]
    public void Only_needed_keys_are_read()
    {
        // apiKey is listed in the binding but not needed (the fake adapter): no lookup may touch it.
        var r = SettingResolver.Resolve(Binding(BaseUrl, ApiKey), Needs("baseUrl"),
            From(("TaxRegistry:BaseUrl", "https://registry.example")), Throws, Throws);
        Assert.Empty(r.Missing);
        Assert.Equal(["baseUrl"], r.Values[Port].Keys);

        var none = SettingResolver.Resolve(Binding(BaseUrl, ApiKey), Needs(), Throws, Throws, Throws);
        Assert.Empty(none.Missing);
        Assert.Empty(none.Values[Port].Keys);

        // a port nobody needs is not read at all
        var unneeded = SettingResolver.Resolve(Binding(BaseUrl, ApiKey), new Dictionary<string, IReadOnlyList<string>>(), Throws, Throws, Throws);
        Assert.Empty(unneeded.Values);
    }

    [Fact]
    public void Both_missing_are_reported_in_file_order()
    {
        var r = SettingResolver.Resolve(Binding(BaseUrl, ApiKey), Needs("apiKey", "baseUrl"), None, None, null);
        Assert.Equal(["baseUrl", "apiKey"], r.Missing.Select(m => m.Key));
        var reversed = SettingResolver.Resolve(Binding(ApiKey, BaseUrl), Needs("baseUrl", "apiKey"), None, None, null);
        Assert.Equal(["apiKey", "baseUrl"], reversed.Missing.Select(m => m.Key));
    }

    [Fact]
    public void Missing_messages_are_the_d4_texts()
    {
        var r = SettingResolver.Resolve(Binding(BaseUrl, ApiKey), Needs("baseUrl", "apiKey"), None, None, null);
        var id = UserSecretsId.For("backoffice");
        Assert.Equal("karu-backoffice", id);
        Assert.Equal("Customers.TaxRegistry needs 'baseUrl' from the configuration key TaxRegistry:BaseUrl, which has no value; set it in configuration, e.g. the environment variable TaxRegistry__BaseUrl.",
            r.Missing[0].Message(id));
        Assert.Equal("Customers.TaxRegistry needs 'apiKey' from the environment variable TAX_REGISTRY_API_KEY, which is not set; set it in the environment, or in Development run dotnet user-secrets set TAX_REGISTRY_API_KEY <value> --id karu-backoffice.",
            r.Missing[1].Message(id));
    }

    [Fact]
    public void Unbound_ports_and_unlisted_keys_are_skipped()
    {
        var needs = new Dictionary<string, IReadOnlyList<string>> { [Port] = ["nope"], ["Other.Port"] = ["x"] };
        var r = SettingResolver.Resolve(Binding(BaseUrl), needs, Throws, Throws, Throws);
        Assert.Empty(r.Missing);
        Assert.Equal([Port], r.Values.Keys);
    }
}
