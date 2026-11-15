using System.Security.Claims;
using System.Text.Json;
using Karu.Data.Platform;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Runtime.Identity;
using Microsoft.AspNetCore.Authentication;

namespace Karu.Runtime;

/// <summary><c>GET</c>, <c>POST</c> and <c>DELETE /api/session</c> (spec access-control, design D5).</summary>
public static class SessionEndpoints
{
    /// <param name="identity">The model's identity; null when it has no <c>infra/identity.yaml</c>.</param>
    /// <param name="mode">The running identity: <c>identity</c> of the JSON is "dev", "oidc" or null; <c>devUsers</c> is
    /// listed and POST exists only in <see cref="IdentityMode.Dev"/> (otherwise POST is 404).</param>
    public static void Map(WebApplication app, AppModel model, IdentityDef? identity, IdentityMode mode)
    {
        var dev = mode == IdentityMode.Dev && identity is not null;
        var devUsers = dev ? identity!.DevUsers.Select(UserJson).ToList() : [];
        string? identityName = mode switch { IdentityMode.Dev => "dev", IdentityMode.Oidc => "oidc", _ => null };

        object Session(object? user) => new { accessChecks = model.AccessChecks, identity = identityName, user, devUsers };

        object? Current(HttpContext context)
        {
            if (context.User.Identity is not { IsAuthenticated: true } id) return null;
            if (dev)
                return id.AuthenticationType == DevIdentity.Scheme && identity!.FindDevUser(context.User.FindFirstValue(ClaimTypes.Name) ?? "") is { } user
                    ? UserJson(user) : null;
            // Oidc: the KaruSession principal carries the display name and one role claim per role.
            return mode == IdentityMode.Oidc && id.AuthenticationType == SignInCompletion.AuthenticationType
                ? new { name = id.Name ?? "", roles = context.User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList() }
                : null;
        }

        app.MapGet("/api/session", (HttpContext context) =>
        {
            // The page echoes this cookie's value in X-XSRF-TOKEN on every unsafe call (spec "Antiforgery on unsafe calls").
            if (mode == IdentityMode.Oidc) Antiforgery.Issue(context);
            return Results.Json(Session(Current(context)));
        });

        app.MapPost("/api/session", async (HttpContext context) =>
        {
            if (!dev)
                return Error(StatusCodes.Status404NotFound, null, "notFound", "This model has no development identity (infra/identity.yaml).");
            string? name;
            try
            {
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                name = body.RootElement.ValueKind == JsonValueKind.Object
                    && body.RootElement.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.String
                    ? u.GetString()
                    : null;
            }
            catch (JsonException e)
            {
                return Error(StatusCodes.Status400BadRequest, null, "malformedJson", $"The request body is not valid JSON: {e.Message}");
            }
            if (string.IsNullOrEmpty(name))
                return Error(StatusCodes.Status422UnprocessableEntity, "user", "required", "Name a development user in 'user'.");
            if (identity!.FindDevUser(name) is not { } user)
                return Error(StatusCodes.Status422UnprocessableEntity, "user", "unknownUser",
                    $"'{name}' is not a development user; known users: {string.Join(", ", identity.DevUsers.Select(d => d.Name))}.");
            try
            {
                context.RequestServices.GetRequiredService<PlatformUserStore>().SignIn(DevIdentity.SubjectFor(user.Name), user.Name, null, user.Roles);
            }
            catch (Exception error)
            {
                app.Logger.LogError(error, "Platform sign-in persistence failed");
                return Error(StatusCodes.Status500InternalServerError, null, "signInFailed", "Sign-in failed; no session was issued.");
            }
            context.Response.Cookies.Append(DevIdentity.CookieName, user.Name, DevIdentity.CookieOptions());
            return Results.Json(Session(UserJson(user)));
        });

        app.MapDelete("/api/session", async (HttpContext context) =>
        {
            // A provider session is removed from the server-side store and its cookie deleted; the provider's own session stays.
            if (mode == IdentityMode.Oidc) await context.SignOutAsync(OidcSession.CookieScheme);
            else context.Response.Cookies.Delete(DevIdentity.CookieName, DevIdentity.CookieOptions());
            return Results.NoContent();
        });
    }

    private static object UserJson(DevUserDef u) => new { name = u.Name, roles = u.Roles };

    private static IResult Error(int status, string? field, string code, string message) =>
        Results.Json(new { errors = new[] { new { field, code, message } } }, statusCode: status);
}
