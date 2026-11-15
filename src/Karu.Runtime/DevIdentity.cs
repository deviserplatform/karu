using System.Security.Claims;
using System.Text.Encodings.Web;
using Karu.Metamodel.Infra;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Karu.Runtime;

/// <summary>The development identity (design D5): authentication scheme <see cref="Scheme"/> reads the dev user name
/// from cookie <see cref="CookieName"/>. The cookie is unsigned on purpose: anyone may pick any dev user, and the
/// runtime refuses <c>devIdentity</c> outside Development.</summary>
public static class DevIdentity
{
    public const string Scheme = "KaruDev";
    public const string CookieName = "karu_dev_user";
    /// <summary>The claim that carries the persisted subject (<c>dev:&lt;name&gt;</c>), read by the access gate.</summary>
    public const string SubjectClaim = "karu:subject";

    /// <summary>The persisted subject of a dev user, ordinal on the exact name.</summary>
    public static string SubjectFor(string exactName) => "dev:" + exactName;

    /// <summary>The startup refusal (exit 2) when <c>infra/identity.yaml</c> declares devIdentity outside Development.</summary>
    public const string RefusedMessage =
        "infra/identity.yaml declares devIdentity, which is for development only; start the runtime with --environment Development (or ASPNETCORE_ENVIRONMENT=Development)";

    /// <summary>Cookie options of the sign-in cookie: HttpOnly, SameSite=Strict, Path=/.</summary>
    public static CookieOptions CookieOptions() =>
        new() { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true };

    /// <summary>Registers scheme <see cref="Scheme"/> over <paramref name="identity"/> as the default scheme.</summary>
    public static void AddDevIdentity(this IServiceCollection services, IdentityDef identity)
    {
        services.AddSingleton(identity);
        services.AddAuthentication(Scheme).AddScheme<AuthenticationSchemeOptions, DevIdentityHandler>(Scheme, null);
    }
}

/// <summary>Authenticates the request when cookie <see cref="DevIdentity.CookieName"/> names a declared dev user; the
/// principal carries the name and one role claim per role, in the order of <c>infra/identity.yaml</c>.</summary>
public sealed class DevIdentityHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IdentityDef identity)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(DevIdentity.CookieName, out var name) || string.IsNullOrEmpty(name)
            || identity.FindDevUser(name) is not { } user)
            return Task.FromResult(AuthenticateResult.NoResult());
        var claims = new List<Claim> { new(ClaimTypes.Name, user.Name), new(DevIdentity.SubjectClaim, DevIdentity.SubjectFor(user.Name)) };
        claims.AddRange(user.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, DevIdentity.Scheme));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, DevIdentity.Scheme)));
    }
}
