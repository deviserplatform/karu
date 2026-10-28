using System.Text.Json;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Runtime;

/// <summary>Metadata and generic data endpoints (spec data-api, ui-metadata).</summary>
public static class ApiEndpoints
{
    public static void Map(WebApplication app, AppModel model, string metadataJson)
    {
        app.MapGet("/api/metadata", () => Results.Text(metadataJson, "application/json"));

        app.MapGet("/api/data/{feature}/{entity}", (string feature, string entity, HttpRequest request, RecordService records) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            var q = request.Query;
            var result = records.List(def, new ListRequest(Q(q, "page"), Q(q, "size"), Q(q, "sort"), Q(q, "dir")));
            if (!result.IsValid) return Errors(StatusCodes.Status400BadRequest, result.Errors);
            return Results.Json(new
            {
                items = result.Items.Select(r => RecordJson.ToJson(def, r)).ToList(),
                total = result.Total,
                page = result.Page,
                size = result.Size,
            });
        });

        app.MapPost("/api/data/{feature}/{entity}", async (string feature, string entity, HttpRequest request, RecordService records) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            JsonDocument body;
            try
            {
                body = await JsonDocument.ParseAsync(request.Body);
            }
            catch (JsonException e)
            {
                return Errors(StatusCodes.Status400BadRequest, [new FieldError(null, "malformedJson", $"The request body is not valid JSON: {e.Message}")]);
            }
            using (body)
            {
                var result = records.Create(def, body.RootElement);
                if (!result.IsValid) return Errors(StatusCodes.Status422UnprocessableEntity, result.Errors);
                return Results.Json(RecordJson.ToJson(def, result.Record!), statusCode: StatusCodes.Status201Created);
            }
        });

        app.Map("/api/{**rest}", (string? rest) =>
            Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"No such endpoint: /api/{rest}")]));
    }

    private static string? Q(IQueryCollection q, string key) => q.TryGetValue(key, out var v) && v.Count > 0 ? v[0] : null;

    private static EntityDef? Find(AppModel model, string feature, string entity) =>
        model.Features.FirstOrDefault(f => f.Name == feature)?.Entities.FirstOrDefault(e => e.Name == entity);

    private static IResult NotFound(string feature, string entity) =>
        Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"Unknown entity '{feature}/{entity}'.")]);

    private static IResult Errors(int status, IEnumerable<FieldError> errors) =>
        Results.Json(new { errors = errors.Select(e => new { field = e.Field, code = e.Code, message = e.Message }).ToList() }, statusCode: status);
}
