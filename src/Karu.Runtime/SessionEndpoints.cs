using System.Security.Claims;
using System.Text.Json;
using Karu.Data.Platform;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Runtime;

/// <summary><c>GET</c>, <c>POST</c> and <c>DELETE /api/session</c> (spec access-control, design D5).</summary>
public static class SessionEndpoints
{
    /// <param name="identity">The model's identity; null when it has no <c>infra/identity.yaml</c>. Without dev users POST is 404.</param>
    public static void Map(WebApplication app, AppModel model, IdentityDef? identity)
    {
        var devUsers = (identity?.DevUsers ?? []).Select(UserJson).ToList();

        object Session(DevUserDef? user) => new { accessChecks = model.AccessChecks, user = user is null ? null : UserJson(user), devUsers };

        DevUserDef? Current(HttpContext context) =>
            context.User.Identity is { IsAuthenticated: true, AuthenticationType: DevIdentity.Scheme }
                ? identity?.FindDevUser(context.User.FindFirstValue(ClaimTypes.Name) ?? "")
                : null;

        app.MapGet("/api/session", (HttpContext context) => Results.Json(Session(Current(context))));

        app.MapPost("/api/session", async (HttpContext context) =>
        {
            if (identity is not { DevUsers.Count: > 0 })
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
            if (identity.FindDevUser(name) is not { } user)
                return Error(StatusCodes.Status422UnprocessableEntity, "user", "unknownUser",
                    $"'{name}' is not a development user; known users: {string.Join(", ", identity.DevUsers.Select(d => d.Name))}.");
            try
            {
                context.RequestServices.GetRequiredService<PlatformUserStore>().Upsert(DevApproverDirectory.SubjectFor(user.Name), user.Name, null);
            }
            catch (Exception error)
            {
                app.Logger.LogError(error, "Platform sign-in persistence failed");
                return Error(StatusCodes.Status500InternalServerError, null, "signInFailed", "Sign-in failed; no session was issued.");
            }
            context.Response.Cookies.Append(DevIdentity.CookieName, user.Name, DevIdentity.CookieOptions());
            return Results.Json(Session(user));
        });

        app.MapDelete("/api/session", (HttpContext context) =>
        {
            context.Response.Cookies.Delete(DevIdentity.CookieName, DevIdentity.CookieOptions());
            return Results.NoContent();
        });
    }

    private static object UserJson(DevUserDef u) => new { name = u.Name, roles = u.Roles };

    private static IResult Error(int status, string? field, string code, string message) =>
        Results.Json(new { errors = new[] { new { field, code, message } } }, statusCode: status);
}
