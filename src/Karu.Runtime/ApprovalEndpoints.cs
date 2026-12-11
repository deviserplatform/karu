using System.Globalization;
using System.Text.Json;
using Karu.Data.Approvals;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Runtime;

/// <summary>Private approval API, independent of generic CRUD permissions and ordinary no-role mode.</summary>
public static class ApprovalEndpoints
{
    public static void Map(WebApplication app, AppModel model)
    {
        app.MapPost("/api/approvals/{assignmentId}/decision", async (string assignmentId, HttpContext context, ApprovalDecisionService decisions) =>
        {
            var caller = context.GetCaller(model);
            var id = long.TryParse(assignmentId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed : 0;
            decisions.Authorize(id, caller); // Owned assignment/current eligibility/read before touching the body.
            JsonDocument document;
            try { document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted); }
            catch (JsonException)
            {
                return ApiEndpoints.Errors(StatusCodes.Status400BadRequest,
                    [new FieldError(null, "malformedJson", "The request body is not valid JSON.")]);
            }
            using (document)
            {
                var body = document.RootElement;
                if (body.ValueKind != JsonValueKind.Object) throw new ApprovalDecisionException(ApprovalDecisionError.InvalidDecision);
                foreach (var property in body.EnumerateObject())
                    if (property.Name is not ("decision" or "comment")) return ApiEndpoints.Errors(StatusCodes.Status422UnprocessableEntity,
                        [new FieldError(property.Name, "unknownField", $"Unknown approval decision field '{property.Name}'.")]);
                var decision = body.TryGetProperty("decision", out var d) ? String(d) : null;
                if (decision is not ("Approved" or "Rejected")) throw new ApprovalDecisionException(ApprovalDecisionError.InvalidDecision);
                var comment = body.TryGetProperty("comment", out var c) ? String(c) : "";
                if (comment is null || comment.Length > 2000) throw new ApprovalDecisionException(ApprovalDecisionError.InvalidComment);
                var result = decisions.Decide(id, decision, comment, caller); // Full recheck/gate/commit; never replay extension work.
                return Results.Json(new { result.AssignmentId, result.RequestId, status = result.Status.ToString() });
            }
        });

        app.MapGet("/api/approvals/pending", (HttpContext context, ApprovalPendingService approvals) =>
        {
            var caller = context.GetCaller(model);
            try
            {
                approvals.Authenticate(caller); // Authentication always precedes malformed/unknown parameters.
                foreach (var key in context.Request.Query.Keys)
                    if (key is not ("page" or "size")) return ApiEndpoints.Errors(StatusCodes.Status400BadRequest,
                        [new FieldError(key, "unknownParameter", $"Unknown approval query parameter '{key}'.")]);
                var page = 1; var size = 25;
                if (context.Request.Query.TryGetValue("page", out var p) &&
                    (!int.TryParse(p.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out page) || page < 1))
                    return Paging("page", "Page must be a positive integer.");
                if (context.Request.Query.TryGetValue("size", out var s) &&
                    (!int.TryParse(s.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out size) || size is < 1 or > 100))
                    return Paging("size", "Size must be an integer between 1 and 100.");
                return Results.Json(approvals.List(caller, page, size));
            }
            catch (ApprovalDecisionException error) when (error.Error == ApprovalDecisionError.Unauthenticated)
            {
                return ApiEndpoints.Errors(StatusCodes.Status401Unauthorized, [new FieldError(null, error.Code, error.Message)]);
            }
        });

        // Design D4: unknown entity 404, then 401, then 403 read, then 400 unknownParameter, then record 404. Read-only.
        app.MapGet("/api/approvals/record/{feature}/{entity}/{id}", (string feature, string entity, string id, HttpContext context, ApprovalRecordService approvals) =>
        {
            if (ApiEndpoints.Find(model, feature, entity) is not { } def) return ApiEndpoints.NotFound(feature, entity);
            var caller = context.GetCaller(model);
            try
            {
                approvals.Authenticate(caller);
                if (ApiEndpoints.Refused(model, def, StandardAction.Read, caller) is { } forbidden) return forbidden;
                foreach (var key in context.Request.Query.Keys)
                    return ApiEndpoints.Errors(StatusCodes.Status400BadRequest,
                        [new FieldError(key, "unknownParameter", $"Unknown approval query parameter '{key}'.")]);
                if (!RecordKeyRoute.TryRead(context, 1, def, out var recordKey) || approvals.For(caller, def, recordKey) is not { } result)
                    return ApiEndpoints.RecordNotFound(feature, entity, id);
                return Results.Json(result);
            }
            catch (ApprovalDecisionException error) when (error.Error == ApprovalDecisionError.Unauthenticated)
            {
                return ApiEndpoints.Errors(StatusCodes.Status401Unauthorized, [new FieldError(null, error.Code, error.Message)]);
            }
        });
    }

    private static string? String(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String) return null;
        try { return value.GetString(); }
        catch (InvalidOperationException) { return null; } // Invalid escaped UTF-16 is not a usable decision/comment string.
    }

    private static IResult Paging(string field, string message) => ApiEndpoints.Errors(StatusCodes.Status400BadRequest,
        [new FieldError(field, "invalidPaging", message)]);
}
