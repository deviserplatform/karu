using System.Security.Claims;
using Karu.Metamodel;

namespace Karu.Runtime;

/// <summary>The caller of a request and the 401 gate (design D4, D5).</summary>
public static class AccessGate
{
    public const string UnauthenticatedMessage = "Sign in to use this application.";

    /// <summary>The caller for <see cref="Access"/>: the signed-in user's name and roles, or the unrestricted caller
    /// when no user is signed in and the model declares no roles (otherwise an anonymous, unprivileged caller).
    /// Ordinary actions remain unrestricted when the model declares no roles; System commands
    /// are denied independently by <see cref="Access"/>.</summary>
    public static Caller GetCaller(this HttpContext context, AppModel model)
    {
        // Ordinary no-role access is decided by Access, not by replacing an authenticated initiating actor.
        // Neither this identity nor client-supplied System claims creates the internal platform execution scope.
        var user = context.User;
        if (user.Identity is not { IsAuthenticated: true } id)
            return model.AccessChecks ? new Caller(null, new HashSet<string>(StringComparer.Ordinal)) : Caller.Unrestricted;
        var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
        return new Caller(id.Name, roles) { Subject = user.FindFirst(DevIdentity.SubjectClaim)?.Value };
    }

    /// <summary>With access checks on, answers every <c>/api</c> request other than <c>/api/session</c> without a
    /// signed-in user with 401 <c>unauthenticated</c>. Runs after authentication.</summary>
    public static void UseAccessGate(this WebApplication app, AppModel model)
    {
        if (!model.AccessChecks) return;
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/session")
                && context.User.Identity is not { IsAuthenticated: true })
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new
                {
                    errors = new[] { new { field = (string?)null, code = "unauthenticated", message = UnauthenticatedMessage } },
                });
                return;
            }
            await next(context);
        });
    }
}
