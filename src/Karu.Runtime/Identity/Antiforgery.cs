using Microsoft.AspNetCore.Antiforgery;

namespace Karu.Runtime.Identity;

/// <summary>Antiforgery for provider sessions (add-oidc-sign-in D10, D1.5). Registered in the Oidc mode only. Every unsafe call
/// (<c>POST</c>, <c>PUT</c>, <c>PATCH</c>, <c>DELETE</c>) to <c>/api</c> that is authenticated by the <c>KaruSession</c> scheme needs
/// the request token in <c>X-XSRF-TOKEN</c> (and the <c>karu_antiforgery</c> cookie the framework sets); the development identity is
/// exempt. <c>GET /api/session</c> hands the request token to the page in the script-readable cookie <c>XSRF-TOKEN</c>.</summary>
public static class Antiforgery
{
    public const string HeaderName = "X-XSRF-TOKEN";
    /// <summary>The framework's (HttpOnly) cookie token.</summary>
    public const string CookieName = "karu_antiforgery";
    /// <summary>The cookie the page reads and echoes in <see cref="HeaderName"/>.</summary>
    public const string TokenCookieName = "XSRF-TOKEN";
    public const string Code = "antiforgery";
    public const string Message = "The request has no valid antiforgery token; reload the page.";

    public static void Register(WebApplicationBuilder builder)
    {
        var secure = SecurePolicy(builder.Environment.IsDevelopment());
        builder.Services.AddAntiforgery(o =>
        {
            o.HeaderName = HeaderName;
            o.Cookie.Name = CookieName;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = secure;
        });
    }

    private static CookieSecurePolicy SecurePolicy(bool development) => development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

    /// <summary>Outside Development the cookies are <c>Secure</c> always, and the framework throws for a request it does not see as
    /// https. The runtime then issues no token and refuses unsafe calls of a provider session as 400 <c>antiforgery</c> (a runtime
    /// behind a TLS-terminating proxy must forward the scheme: <c>ASPNETCORE_FORWARDEDHEADERS_ENABLED=true</c>).</summary>
    private static bool Unsafe(HttpContext context) =>
        !context.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment() && !context.Request.IsHttps;

    /// <summary>Validates unsafe <c>/api</c> calls of a provider session; a failure is 400 <c>antiforgery</c> before any endpoint runs.</summary>
    public static void Use(WebApplication app) =>
        app.Use(async (context, next) =>
        {
            if (IsUnsafe(context.Request.Method) && context.Request.Path.StartsWithSegments("/api")
                && context.User.Identity is { IsAuthenticated: true, AuthenticationType: SignInCompletion.AuthenticationType })
            {
                try
                {
                    if (Unsafe(context)) throw new AntiforgeryValidationException("The request is not https.");
                    await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                }
                catch (AntiforgeryValidationException error)
                {
                    context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Karu.Runtime.Identity.Antiforgery")
                        .LogWarning("Antiforgery validation failed for {Method} {Path}: {Type}", context.Request.Method, context.Request.Path.Value, error.GetType().Name);
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsJsonAsync(new { errors = new[] { new { field = (string?)null, code = Code, message = Message } } });
                    return;
                }
            }
            await next();
        });

    /// <summary>Sets the <c>XSRF-TOKEN</c> cookie (and the framework's cookie token) for the current user.</summary>
    public static void Issue(HttpContext context)
    {
        if (Unsafe(context)) return;
        var tokens = context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context);
        var development = context.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        context.Response.Cookies.Append(TokenCookieName, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
            Secure = !development || context.Request.IsHttps,
        });
    }

    private static bool IsUnsafe(string method) =>
        HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);
}
