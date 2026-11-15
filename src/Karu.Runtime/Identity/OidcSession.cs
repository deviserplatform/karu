using System.Security.Claims;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Karu.Runtime.Identity;

/// <summary>The provider session (add-oidc-sign-in D9): the OpenID Connect handler (code flow with PKCE), the server-side cookie
/// session it signs in, and the completion that stores the user. Only Karu claims reach the session; no token is kept.</summary>
public static class OidcSession
{
    public const string CookieScheme = "KaruSession";
    public const string OidcScheme = "KaruOidc";
    public const string CookieName = "karu_session";
    public const string CallbackPath = "/signin-oidc";
    public const string SignInPath = "/auth/sign-in";
    /// <summary>Where a failed sign-in sends the browser (spec identity-provider "Failed sign-in").</summary>
    public const string FailureRedirect = "/?signInError=1";
    public static readonly TimeSpan IdleLifetime = KaruSessionStore.IdleLifetime;

    /// <summary>Registers the cookie session scheme (default), the OIDC challenge scheme (default challenge), the session store,
    /// the sign-in settings and the OIDC events. <paramref name="time"/> is the platform clock; the options also read the
    /// <see cref="TimeProvider"/> from the container, so a test can replace it there.</summary>
    public static void Configure(WebApplicationBuilder builder, IdentityProviderDef provider, IdentityProviderValues values, IdentityMode mode,
        TimeProvider time, AppModel? model = null, Karu.Extensions.Sdk.IdentityAdapter? adapter = null)
    {
        if (mode != IdentityMode.Oidc) throw new ArgumentException("The provider session is configured for the Oidc mode only.", nameof(mode));
        var services = builder.Services;
        var secure = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        var development = builder.Environment.IsDevelopment();

        services.AddSingleton(new SignInSettings(model?.Roles ?? [], provider.RolesClaim, provider.NameClaim, adapter));
        services.AddSingleton(sp => new KaruSessionStore(new MemoryCache(new MemoryCacheOptions()), sp.GetRequiredService<TimeProvider>()));

        services.AddAuthentication(o =>
            {
                o.DefaultScheme = CookieScheme;
                o.DefaultChallengeScheme = OidcScheme;
            })
            .AddCookie(CookieScheme, o =>
            {
                o.Cookie.Name = CookieName;
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = secure;
                o.Cookie.IsEssential = true;
                o.ExpireTimeSpan = IdleLifetime;
                o.SlidingExpiration = true;
                o.Events.OnRedirectToLogin = c => Refuse(c, StatusCodes.Status401Unauthorized, "unauthenticated", AccessGate.UnauthenticatedMessage);
                o.Events.OnRedirectToAccessDenied = c => Refuse(c, StatusCodes.Status403Forbidden, "forbidden", "You may not use this application.");
            })
            .AddOpenIdConnect(OidcScheme, o =>
            {
                o.Authority = values.Authority;
                o.ClientId = values.ClientId;
                o.ClientSecret = values.ClientSecret;
                o.ResponseType = "code";
                o.UsePkce = true;
                o.ResponseMode = "query";
                o.SaveTokens = false;
                o.GetClaimsFromUserInfoEndpoint = false;
                o.MapInboundClaims = false;
                o.Scope.Clear();
                foreach (var scope in provider.Scopes) o.Scope.Add(scope);
                o.CallbackPath = CallbackPath;
                o.RequireHttpsMetadata = !development;
                o.UseTokenLifetime = false;
                o.SignInScheme = CookieScheme;
                o.CorrelationCookie.SameSite = SameSiteMode.Lax;
                o.CorrelationCookie.SecurePolicy = secure;
                o.NonceCookie.SameSite = SameSiteMode.Lax;
                o.NonceCookie.SecurePolicy = secure;
                o.Events.OnTokenValidated = TokenValidated;
                o.Events.OnTicketReceived = TicketReceived;
                o.Events.OnRemoteFailure = RemoteFailure;
                o.Events.OnAuthenticationFailed = AuthenticationFailed;
            });

        // Both read the container's clock, so tests that replace TimeProvider move the session with it.
        services.AddOptions<CookieAuthenticationOptions>(CookieScheme)
            .Configure<KaruSessionStore, TimeProvider>((o, store, clock) => { o.SessionStore = store; o.TimeProvider = clock; });
        services.AddOptions<OpenIdConnectOptions>(OidcScheme).Configure<TimeProvider>((o, clock) => o.TimeProvider = clock);
    }

    /// <summary><c>GET /auth/sign-in?returnUrl=</c>: challenges the default challenge scheme (so tests can swap it) and returns to
    /// the local path only.</summary>
    public static void MapSignIn(WebApplication app) =>
        app.MapGet(SignInPath, (string? returnUrl) =>
            Results.Challenge(new AuthenticationProperties { RedirectUri = ReturnUrl.Local(returnUrl) }));

    /// <summary>The <c>OnTokenValidated</c> event: replaces the principal with the Karu session principal, or fails the context
    /// (which ends in <see cref="RemoteFailure"/>: no session, <see cref="FailureRedirect"/>).</summary>
    public static Task TokenValidated(TokenValidatedContext context)
    {
        try
        {
            var token = context.Principal ?? new ClaimsPrincipal();
            // The validated token's issuer is the one the handler checked; make sure the principal carries it.
            if (token.FindFirst("iss") is null && context.SecurityToken?.Issuer is { Length: > 0 } issuer)
            {
                var copy = token.Clone();
                (copy.Identity as ClaimsIdentity ?? new ClaimsIdentity()).AddClaim(new Claim("iss", issuer));
                token = copy;
            }
            context.Principal = SignInCompletion.Complete(context.HttpContext, token);
        }
        catch (SignInFailedException error)
        {
            Log(context.HttpContext).LogWarning("Provider sign-in failed: {Type}: {Message}", error.GetType().Name, error.Message);
            context.Fail(error.Message);
        }
        return Task.CompletedTask;
    }

    /// <summary>The redirect after sign-in is checked again, and the ticket's timestamps come from the cookie, not from the state.</summary>
    private static Task TicketReceived(TicketReceivedContext context)
    {
        context.ReturnUri = ReturnUrl.Local(context.ReturnUri);
        context.Properties!.ExpiresUtc = null;
        context.Properties.IssuedUtc = null;
        context.Properties.IsPersistent = false;
        return Task.CompletedTask;
    }

    private static Task RemoteFailure(RemoteFailureContext context)
    {
        Log(context.HttpContext).LogWarning("Provider sign-in failed: {Type}: {Message}", context.Failure?.GetType().Name ?? "Failure", context.Failure?.Message ?? "unknown");
        context.Response.Redirect(FailureRedirect);
        context.HandleResponse();
        return Task.CompletedTask;
    }

    private static Task AuthenticationFailed(AuthenticationFailedContext context)
    {
        Log(context.HttpContext).LogWarning("Provider sign-in failed: {Type}: {Message}", context.Exception.GetType().Name, context.Exception.Message);
        context.Response.Redirect(FailureRedirect);
        context.HandleResponse();
        return Task.CompletedTask;
    }

    private static ILogger Log(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Karu.Runtime.Identity.SignIn");

    /// <summary>For <c>/api</c> the cookie scheme answers 401/403 with the error envelope instead of a redirect.</summary>
    private static async Task Refuse(RedirectContext<CookieAuthenticationOptions> context, int status, string code, string message)
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = status;
            return;
        }
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new { errors = new[] { new { field = (string?)null, code, message } } });
    }
}
