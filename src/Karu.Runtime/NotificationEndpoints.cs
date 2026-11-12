using System.Globalization;
using Karu.Data.Approvals;
using Karu.Data.Notifications;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Runtime;

/// <summary>The private notification inbox (design D11). Order of checks: 401, then 400, then 404. The caller's own rows only.</summary>
public static class NotificationEndpoints
{
    public static void Map(WebApplication app, AppModel model)
    {
        app.MapGet("/api/notifications", (HttpContext context, NotificationInboxService inbox) => Guard(() =>
        {
            var caller = context.GetCaller(model);
            inbox.Authenticate(caller);
            foreach (var key in context.Request.Query.Keys)
                if (key is not ("page" or "size")) return Unknown(key);
            var page = 1; var size = 25;
            if (context.Request.Query.TryGetValue("page", out var p) &&
                (!int.TryParse(p.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out page) || page < 1))
                return Paging("page", "Page must be a positive integer.");
            if (context.Request.Query.TryGetValue("size", out var s) &&
                (!int.TryParse(s.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out size) || size is < 1 or > 100))
                return Paging("size", "Size must be an integer between 1 and 100.");
            var result = inbox.List(caller, page, size);
            return Results.Json(new
            {
                items = result.Items.Select(i => new
                {
                    id = i.Id, definition = i.Definition, message = new { key = i.Key, text = i.Text },
                    createdAt = Time(i.CreatedAt), readAt = i.ReadAt is { } at ? Time(at) : null,
                    record = i.Entity is null ? null : new { entity = i.Entity, id = i.RecordId, detailPage = i.DetailPage },
                }).ToList(),
                total = result.Total, unread = result.Unread, page = result.Page, size = result.Size,
            });
        }));

        app.MapGet("/api/notifications/unread", (HttpContext context, NotificationInboxService inbox) => Guard(() =>
        {
            var caller = context.GetCaller(model);
            inbox.Authenticate(caller);
            foreach (var key in context.Request.Query.Keys) return Unknown(key);
            return Results.Json(new { count = inbox.Unread(caller) });
        }));

        app.MapPost("/api/notifications/read-all", (HttpContext context, NotificationInboxService inbox) => Guard(() =>
            Results.Json(new { marked = inbox.MarkAllRead(context.GetCaller(model)) })));

        app.MapPost("/api/notifications/{id}/read", (string id, HttpContext context, NotificationInboxService inbox) => Guard(() =>
        {
            var caller = context.GetCaller(model);
            inbox.Authenticate(caller);
            var number = long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed : 0;
            if (number == 0 || inbox.MarkRead(caller, number) is not { } mark)
                return ApiEndpoints.Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", "Notification was not found.")]);
            return Results.Json(new { id = mark.Id, readAt = Time(mark.ReadAt) });
        }));
    }

    private static IResult Guard(Func<IResult> run)
    {
        try { return run(); }
        catch (ApprovalDecisionException error) when (error.Error == ApprovalDecisionError.Unauthenticated)
        {
            return ApiEndpoints.Errors(StatusCodes.Status401Unauthorized, [new FieldError(null, error.Code, error.Message)]);
        }
    }

    private static string Time(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static IResult Unknown(string key) => ApiEndpoints.Errors(StatusCodes.Status400BadRequest,
        [new FieldError(key, "unknownParameter", $"Unknown notification query parameter '{key}'.")]);

    private static IResult Paging(string field, string message) => ApiEndpoints.Errors(StatusCodes.Status400BadRequest,
        [new FieldError(field, "invalidPaging", message)]);
}
