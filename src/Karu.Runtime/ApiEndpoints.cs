using System.Text.Json;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Metamodel.Ui;

namespace Karu.Runtime;

/// <summary>Metadata, generic data, record by id, named query, list page and lookup endpoints (specs data-api,
/// ui-metadata, named-queries, entity-references; design D8 of add-ui-overrides).</summary>
public static class ApiEndpoints
{
    public static void Map(WebApplication app, AppModel model, UiOverrides ui, string metadataJson)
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
            var (body, malformed) = await ReadBody(request);
            if (malformed is not null) return malformed;
            using (body)
            {
                var result = records.Create(def, body!.RootElement);
                if (!result.IsValid) return Errors(StatusCodes.Status422UnprocessableEntity, result.Errors);
                return Results.Json(RecordJson.ToJson(def, result.Record!), statusCode: StatusCodes.Status201Created);
            }
        });

        app.MapGet("/api/data/{feature}/{entity}/{id}", (string feature, string entity, string id, RecordService records) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            if (ParseId(id) is not { } key || records.Get(def, key) is not { } record) return RecordNotFound(feature, entity, id);
            return Results.Json(RecordJson.ToJson(def, record));
        });

        app.MapPut("/api/data/{feature}/{entity}/{id}", async (string feature, string entity, string id, HttpRequest request, RecordService records) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            if (ParseId(id) is not { } key) return RecordNotFound(feature, entity, id);
            var (body, malformed) = await ReadBody(request);
            if (malformed is not null) return malformed;
            using (body)
            {
                var result = records.Update(def, key, body!.RootElement);
                if (result.NotFound) return RecordNotFound(feature, entity, id);
                if (!result.IsValid) return Errors(StatusCodes.Status422UnprocessableEntity, result.Errors);
                return Results.Json(RecordJson.ToJson(def, result.Record!));
            }
        });

        app.MapGet("/api/query/{feature}/{query}", (string feature, string query, HttpRequest request, RecordService records) =>
        {
            if (model.FindQuery(feature, query) is not { } def)
                return Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"Unknown query '{feature}/{query}'.")]);
            var q = request.Query;
            var result = records.Query(def, new ListRequest(Q(q, "page"), Q(q, "size"), Q(q, "sort"), Q(q, "dir")));
            if (!result.IsValid) return Errors(StatusCodes.Status400BadRequest, result.Errors);
            return Results.Json(new
            {
                items = result.Items.Select(i => RecordJson.ToJson(i)).ToList(),
                total = result.Total,
                page = result.Page,
                size = result.Size,
            });
        });

        app.MapGet("/api/list/{feature}/{page}", (string feature, string page, HttpRequest request, RecordService records) =>
        {
            if (ui.For(feature).FindPage(page)?.Grid is not { } grid || FindQuery(model, grid.Query) is not { } def)
                return Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"Unknown list page '{feature}/{page}'.")]);
            var q = request.Query;
            var listRequest = new ListRequest(Q(q, "page"), Q(q, "size"), Q(q, "sort"), Q(q, "dir"))
            {
                Filters = q.TryGetValue("f", out var f) ? f.Where(v => v is not null).Select(v => v!).ToList() : [],
                AllowedFilters = grid.UserFilters,
            };
            var result = records.Query(def, listRequest);
            if (!result.IsValid) return Errors(StatusCodes.Status400BadRequest, result.Errors);
            return Results.Json(new
            {
                items = result.Items.Select(i => RecordJson.ToJson(i)).ToList(),
                total = result.Total,
                page = result.Page,
                size = result.Size,
            });
        });

        app.MapGet("/api/lookup/{feature}/{entity}", (string feature, string entity, HttpRequest request, RecordService records) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            var result = records.Lookup(def, Q(request.Query, "q"), Q(request.Query, "size"));
            if (!result.IsValid) return Errors(StatusCodes.Status400BadRequest, result.Errors);
            return Results.Json(new
            {
                items = result.Items.Select(i => RecordJson.ToJson(i)).ToList(),
                total = result.Total,
            });
        });

        // Last: every other /api path is a 404 in the error shape.
        app.Map("/api/{**rest}", (string? rest) =>
            Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"No such endpoint: /api/{rest}")]));
    }

    private static string? Q(IQueryCollection q, string key) => q.TryGetValue(key, out var v) && v.Count > 0 ? v[0] : null;

    /// <summary>A positive whole-number id, or null (answered as 404).</summary>
    private static long? ParseId(string id) =>
        long.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;

    /// <summary>The body as JSON, or a 400 in the error shape when it is not valid JSON.</summary>
    private static async Task<(JsonDocument? Body, IResult? Malformed)> ReadBody(HttpRequest request)
    {
        try
        {
            return (await JsonDocument.ParseAsync(request.Body), null);
        }
        catch (JsonException e)
        {
            return (null, Errors(StatusCodes.Status400BadRequest, [new FieldError(null, "malformedJson", $"The request body is not valid JSON: {e.Message}")]));
        }
    }

    /// <summary>A grid query by qualified name (e.g. Catalogue.AllProducts): the feature is found by its qualifier.</summary>
    private static QueryDef? FindQuery(AppModel model, string qualified)
    {
        var dot = qualified.LastIndexOf('.');
        if (dot <= 0) return null;
        var qualifier = qualified[..dot];
        return model.Features.FirstOrDefault(f => f.Qualifier == qualifier) is { } feature
            ? model.FindQuery(feature.Name, qualified[(dot + 1)..])
            : null;
    }

    private static IResult RecordNotFound(string feature, string entity, string id) =>
        Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"{feature}/{entity} {id} was not found.")]);

    private static EntityDef? Find(AppModel model, string feature, string entity) =>
        model.Features.FirstOrDefault(f => f.Name == feature)?.Entities.FirstOrDefault(e => e.Name == entity);

    private static IResult NotFound(string feature, string entity) =>
        Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"Unknown entity '{feature}/{entity}'.")]);

    private static IResult Errors(int status, IEnumerable<FieldError> errors) =>
        Results.Json(new { errors = errors.Select(e => new { field = e.Field, code = e.Code, message = e.Message }).ToList() }, statusCode: status);
}
