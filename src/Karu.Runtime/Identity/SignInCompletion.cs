using System.Security.Claims;
using Karu.Data.Platform;
using Karu.Extensions.Sdk;

namespace Karu.Runtime.Identity;

/// <summary>What <see cref="SignInCompletion"/> needs from the model (registered by <see cref="OidcSession.Configure"/>).
/// <paramref name="Adapter"/> is the one identity adapter instance of the runtime; group 10 uses it, group 9 ignores it.</summary>
public sealed record SignInSettings(IReadOnlyList<string> DeclaredRoles, string RolesClaim, string NameClaim, IdentityAdapter? Adapter = null);

/// <summary>A sign-in that must not issue a session (no subject, persistence failed, adapter threw). The message names no
/// token or secret value.</summary>
public sealed class SignInFailedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Turns the validated ID token's principal into the Karu session principal (add-oidc-sign-in D9, D1.9 to D1.12). The
/// OIDC handler's <c>OnTokenValidated</c> and the tests' <c>TestProvider</c> scheme both call <see cref="Complete"/>.</summary>
public static class SignInCompletion
{
    public const string AuthenticationType = OidcSession.CookieScheme;
    public const string SubjectPrefix = "oidc:";
    public const string EmailClaim = "email";

    /// <summary>The persisted subject of a provider user: <c>oidc:&lt;iss&gt;|&lt;sub&gt;</c>.</summary>
    public static string SubjectFor(string issuer, string subject) => SubjectPrefix + issuer + "|" + subject;

    /// <summary>Reads <c>iss</c>, <c>sub</c>, the name, email and role claims of <paramref name="tokenPrincipal"/>, keeps the
    /// roles that the model declares (ordinal, declared order, no duplicates, <c>System</c> dropped), stores the user and roles
    /// in one transaction through <see cref="PlatformUserStore.SignIn"/> and returns a principal holding only Karu claims:
    /// <see cref="ClaimTypes.NameIdentifier"/> and <see cref="DevIdentity.SubjectClaim"/> (the subject), <see cref="ClaimTypes.Name"/>
    /// (the display name) and one <see cref="ClaimTypes.Role"/> per kept role, authentication type <see cref="AuthenticationType"/>.</summary>
    /// <exception cref="SignInFailedException">Nothing was stored when this is thrown before the store call; the store call is atomic.</exception>
    public static ClaimsPrincipal Complete(HttpContext context, ClaimsPrincipal tokenPrincipal)
    {
        var services = context.RequestServices;
        var settings = services.GetRequiredService<SignInSettings>();
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("Karu.Runtime.Identity.SignIn");

        string? First(string type) => tokenPrincipal.FindFirst(type)?.Value;
        var issuer = First("iss");
        var sub = First("sub");
        if (string.IsNullOrEmpty(issuer) || string.IsNullOrEmpty(sub))
            throw new SignInFailedException("The ID token has no issuer or subject.");

        IEnumerable<string> rawRoles;
        string? displayName;
        string? email;
        if (settings.Adapter is { } adapter)
        {
            // The adapter replaces the roles claim (and may give the name and email); its roles are filtered like claim roles (D1.11).
            try
            {
                var identityClaims = new IdentityClaims(issuer, sub,
                    [.. tokenPrincipal.Claims.Select(c => new IdentityClaim(c.Type, c.Value))], settings.DeclaredRoles);
                var mapping = adapter.Map(identityClaims) ?? throw new InvalidOperationException("The adapter returned no mapping.");
                rawRoles = mapping.Roles;
                displayName = mapping.DisplayName ?? First(settings.NameClaim);
                email = mapping.Email ?? First(EmailClaim);
            }
            catch (Exception error)
            {
                // Class and exception type only: the adapter's message may quote token values.
                log.LogWarning("Identity adapter {Adapter} failed at sign-in: {Type}", adapter.GetType().FullName, error.GetType().Name);
                throw new SignInFailedException("The identity adapter failed; no session was issued.");
            }
        }
        else
        {
            rawRoles = tokenPrincipal.FindAll(settings.RolesClaim).Select(c => c.Value);
            displayName = First(settings.NameClaim);
            email = First(EmailClaim);
        }
        if (string.IsNullOrWhiteSpace(displayName)) displayName = sub;

        var kept = FilterRoles(rawRoles, settings.DeclaredRoles, out var dropped);
        var subject = SubjectFor(issuer, sub);

        PlatformUser user;
        try
        {
            user = services.GetRequiredService<PlatformUserStore>().SignIn(subject, displayName, string.IsNullOrWhiteSpace(email) ? null : email, kept);
        }
        catch (Exception error)
        {
            throw new SignInFailedException("The user could not be stored; no session was issued.", error);
        }

        if (dropped.Count > 0)
            log.LogWarning("Roles dropped at sign-in of user {UserId}: {Roles}", user.Id, string.Join(", ", dropped));
        log.LogInformation("User {UserId} signed in with {RoleCount} role(s)", user.Id, kept.Count);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, subject),
            new(DevIdentity.SubjectClaim, subject),
            new(ClaimTypes.Name, displayName),
        };
        claims.AddRange(kept.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, AuthenticationType, ClaimTypes.Name, ClaimTypes.Role));
    }

    /// <summary>The declared roles among <paramref name="raw"/> in declaration order without duplicates; <paramref name="dropped"/>
    /// lists the distinct other values (undeclared, differently cased, <c>System</c>) in token order.</summary>
    public static IReadOnlyList<string> FilterRoles(IEnumerable<string> raw, IReadOnlyList<string> declared, out IReadOnlyList<string> dropped)
    {
        var values = raw.ToList();
        var present = values.ToHashSet(StringComparer.Ordinal);
        var kept = declared.Where(r => r != "System" && present.Contains(r)).Distinct(StringComparer.Ordinal).ToList();
        var keptSet = kept.ToHashSet(StringComparer.Ordinal);
        dropped = values.Where(v => !keptSet.Contains(v)).Distinct(StringComparer.Ordinal).ToList();
        return kept;
    }
}
