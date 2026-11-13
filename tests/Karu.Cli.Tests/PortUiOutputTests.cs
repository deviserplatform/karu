using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>
/// add-connector-ports task 10.3 (connector-settings "Metadata and karu ui", "Validation checks syntax only"): <c>karu ui</c> on
/// the runtime fixture <c>ports</c> with every setting and secret set in the environment prints no setting key, secret
/// name, adapter name or value. Values are made up.
/// </summary>
[Collection(CliCollection.Name)]
public sealed class PortUiOutputTests
{
    static string Fixture()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Runtime.Tests", "fixtures", "ports");
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    static readonly string[] Values = ["k-7f3c9a", "https://registry.example/v1"];
    static readonly string[] Names = ["baseUrl", "apiKey", "TAX_REGISTRY_API_KEY", "TaxRegistry:BaseUrl", "TaxRegistry__BaseUrl", "EchoAdapter", "connectors.yaml"];

    [Fact]
    public void Ui_prints_no_setting_secret_adapter_or_value_with_every_value_set()
    {
        var saved = new[] { "TAX_REGISTRY_API_KEY", "TaxRegistry__BaseUrl" }.Select(n => (n, Environment.GetEnvironmentVariable(n))).ToList();
        try
        {
            Environment.SetEnvironmentVariable("TAX_REGISTRY_API_KEY", Values[0]);
            Environment.SetEnvironmentVariable("TaxRegistry__BaseUrl", Values[1]);

            var (code, stdout, stderr) = Run("ui", Fixture(), "customers");

            Assert.True(code == 0, stderr);
            Assert.Contains("\"pages\"", stdout);
            Assert.Equal("", stderr);
            foreach (var needle in Values.Concat(Names)) Assert.DoesNotContain(needle, stdout);
        }
        finally
        {
            foreach (var (name, value) in saved) Environment.SetEnvironmentVariable(name, value);
        }
    }

    [Fact]
    public void Ui_and_validate_need_no_value_set_anywhere()
    {
        Assert.Null(Environment.GetEnvironmentVariable("TAX_REGISTRY_API_KEY"));

        var ui = Run("ui", Fixture(), "customers");
        var validate = Run("validate", Fixture());

        Assert.True(ui.Code == 0, ui.Err);
        Assert.True(validate.Code == 0, validate.Err);
        Assert.DoesNotContain("KARU709", ui.Err + validate.Err + validate.Out);
    }
}
