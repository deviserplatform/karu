using System.Net;
using Karu.Runtime.Identity;

namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 9.4: the one return URL check, alone and through sign-in (spec identity-provider "Local return URL").</summary>
public class ReturnUrlTests
{
    [Theory]
    [InlineData("/catalogue/product/3")]
    [InlineData("/catalogue/product?filter=a&page=2")]
    [InlineData("/")]
    [InlineData("/a//b")]
    [InlineData("/a\\b")]
    public void Local_keeps_a_local_path(string value) => Assert.Equal(value, ReturnUrl.Local(value));

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("evil.example")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("/ok\r\nSet-Cookie: x=1")]
    [InlineData("/ok\tx")]
    [InlineData("/ok\u0000")]
    [InlineData("\\evil.example")]
    [InlineData("//")]
    public void Local_turns_anything_else_into_the_root(string? value) => Assert.Equal("/", ReturnUrl.Local(value));

    [Fact]
    public async Task A_local_path_is_kept_through_sign_in()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (response, cookie) = await factory.SignIn(client, TestClaims.For("u1", roles: ["Manager"]), "/catalogue/product/3");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/catalogue/product/3", response.Headers.Location!.OriginalString);
        Assert.NotNull(cookie);
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example/")]
    [InlineData("javascript:alert(1)")]
    public async Task An_open_redirect_target_becomes_the_root(string hostile)
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (response, _) = await factory.SignIn(client, TestClaims.For("u1"), hostile);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_missing_return_url_is_the_root()
    {
        using var factory = new OidcRuntimeFactory();
        using var client = factory.Plain();
        var (response, _) = await factory.SignIn(client, TestClaims.For("u1"));
        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }
}
