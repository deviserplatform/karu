using System.Net;
using System.Text;

namespace Karu.Runtime.Tests;

/// <summary>The real sample's selected resource is public CSS, independent of role-filtered metadata.</summary>
public sealed class SampleThemeTests : IClassFixture<RuntimeFactory>
{
    readonly RuntimeFactory _factory;
    public SampleThemeTests(RuntimeFactory factory) => _factory = factory;

    [Theory]
    [InlineData(null)]
    [InlineData("manager.dev")]
    [InlineData("warehouse.dev")]
    public async Task Sample_selected_theme_is_exact_validated_css_for_signed_out_and_signed_in_users(string? user)
    {
        using var client = user is null ? _factory.CreateClient() : _factory.SignedInClient(user);
        using var response = await client.GetAsync("/theme.css?theme=ignored");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        ThemeRuntime.AssertHeaders(response);
        var expected = File.ReadAllText(Path.Combine(_factory.ModelFolder, "themes", "backoffice", "theme.css"));
        Assert.Equal(Encoding.UTF8.GetBytes(expected), await response.Content.ReadAsByteArrayAsync());
        Assert.Contains(":root {", expected);
        Assert.Contains("[data-theme=\"dark\"] {", expected);
    }
}
