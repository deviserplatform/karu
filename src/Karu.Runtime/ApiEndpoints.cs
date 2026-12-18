using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Karu.Data.Commands;
using Karu.Data.Query;
using Karu.Data.Query.SqlQueries;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Runtime;

/// <summary>Metadata, generic data, record by id, delete, command, named query, list page and lookup endpoints (specs
/// data-api, ui-metadata, named-queries, entity-references, commands, access-control; design D4, D8, D10).</summary>
/// <remarks>Every endpoint resolves its element (404 when unknown), then checks the caller's permission with
/// <see cref="Access"/> (403 <c>forbidden</c>) before it parses the id or body or reads or writes a record (design D4),
/// so a caller without permission cannot probe which ids exist. System-only commands are excluded by that same
/// decision even with ordinary checks off; names, roles, cookies, headers and JSON cannot select platform origin.
/// Trusted completion must use the internal execution scope, not this endpoint or a privileged Caller.</remarks>
public static class ApiEndpoints
{
    /// <summary>The key of the per-record actions, always the last key of a record or row (design D8).</summary>
    public const string ActionsKey = "_actions";

    /// <summary>Lists the collections whose <c>readonlyWhen</c> holds; present only then, before <c>_actions</c>.</summary>
    public const string ReadOnlyKey = "_readOnly";

    /// <summary>The root id key of records and query rows.</summary>
    private const string IdKey = "id";

    /// <summary>The logger category of the extension failure log lines.</summary>
    public const string LogCategory = "Karu.Runtime";

    public static void Map(WebApplication app, AppModel model, UiOverrides ui, MetadataCache metadata)
    {
        // Design D10: an extension that fails during a save or a read (the services have rolled back) is a 500
        // extensionFailed for every endpoint. The failure text is logged with the contract and path, never returned.
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (ExtensionFailedException e) when (!context.Response.HasStarted)
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory).LogError(
                    "Extension contract {Contract} failed on {Method} {Path}: {Failure}",
                    e.Contract, context.Request.Method, context.Request.Path.Value, e.Failure);
                await ExtensionFailed(e).ExecuteAsync(context);
            }
            catch (PortFailedException e) when (!context.Response.HasStarted)
            {
                // Design D11 (add-connector-ports): the outside service failed; the write was rolled back. The failure text
                // is already redacted by the gateway; the client sees only the fixed message.
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory).LogError(
                    "Port {Port} failed for {Contract} on {Method} {Path}; request {RequestId}: {Failure}",
                    e.Port, e.Contract, context.Request.Method, context.Request.Path.Value, e.RequestId, e.Failure);
                await PortFailed(e).ExecuteAsync(context);
            }
            catch (SqlQueryFailedException e) when (!context.Response.HasStarted)
            {
                // Design D11 (add-sql-queries): the database message goes to the log only, never a parameter value.
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory).LogError(
                    "Sql query {Query} failed{At}: {Error}",
                    e.Query.QualifiedName, e.Column is null ? "" : $" at column {e.Column}", SqlErrorMessage(e, context.Request.Query));
                await SqlQueryFailed(e).ExecuteAsync(context);
            }
        });

        app.MapGet("/api/metadata", (HttpContext context) =>
            Results.Text(metadata.For(context.GetCaller(model)), "application/json"));

        app.MapGet("/api/data/{feature}/{entity}", (string feature, string entity, HttpContext context, RecordService records, RecordActions recordActions) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            if (ChildRoute(model, def) is { } child) return child;
            var caller = context.GetCaller(model);
            var actions = new RecordKeyActions(context, model, recordActions);
            if (Refused(model, def, StandardAction.Read, caller) is { } forbidden) return forbidden;
            var q = context.Request.Query;
            var result = records.List(def, new ListRequest(Q(q, "page"), Q(q, "size"), Q(q, "sort"), Q(q, "dir")), caller);
            if (!result.IsValid) return Errors(StatusCodes.Status400BadRequest, result.Errors);
            var allowed = actions.For(def, result.Items.Select(r => IdOf(def, r)).ToList(), caller);
            return Results.Json(new
            {
                items = result.Items.Select(r => WithActions(RecordJson.ToJson(def, r), allowed[IdOf(def, r)])).ToList(),
                total = result.Total,
                page = result.Page,
                size = result.Size,
            });
        });

        app.MapPost("/api/data/{feature}/{entity}", async (string feature, string entity, HttpContext context, RecordService records, RecordActions recordActions) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            if (ChildRoute(model, def) is { } child) return child;
            if (Unwritable(def, StandardAction.Create) is { } unwritable) return unwritable;
            var caller = context.GetCaller(model);
            var actions = new RecordKeyActions(context, model, recordActions);
            if (Refused(model, def, StandardAction.Create, caller) is { } forbidden) return forbidden;
            var (body, malformed) = await ReadBody(context.Request);
            if (malformed is not null) return malformed;
            using (body)
            {
                var result = records.Create(def, body!.RootElement, caller);
                if (!result.IsValid) return Errors(StatusCodes.Status422UnprocessableEntity, result.Errors);
                return Results.Json(RecordWithActions(def, result.Record!, actions, caller), statusCode: StatusCodes.Status201Created);
            }
        });

        app.MapGet("/api/data/{feature}/{entity}/{id}", (string feature, string entity, string id, HttpContext context, RecordService records, RecordActions recordActions) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            if (ChildRoute(model, def) is { } child) return child;
            var caller = context.GetCaller(model);
            var actions = new RecordKeyActions(context, model, recordActions);
            if (Refused(model, def, StandardAction.Read, caller) is { } forbidden) return forbidden;
            if (!RecordKeyRoute.TryRead(context, 1, def, out var key) || records.Get(def, key, caller) is not { } record) return RecordNotFound(feature, entity, id);
            return Results.Json(RecordWithActions(def, record, actions, caller));
        });

        app.MapPut("/api/data/{feature}/{entity}/{id}", async (string feature, string entity, string id, HttpContext context, RecordService records, RecordActions recordActions) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            if (ChildRoute(model, def) is { } child) return child;
            if (Unwritable(def, StandardAction.Update) is { } unwritable) return unwritable;
            var caller = context.GetCaller(model);
            var actions = new RecordKeyActions(context, model, recordActions);
            if (Refused(model, def, StandardAction.Update, caller) is { } forbidden) return forbidden;
            if (!RecordKeyRoute.TryRead(context, 1, def, out var key)) return RecordNotFound(feature, entity, id);
            var (body, malformed) = await ReadBody(context.Request);
            if (malformed is not null) return malformed;
            using (body)
            {
                var result = records.Update(def, key, body!.RootElement, caller);
                if (result.NotFound) return RecordNotFound(feature, entity, id);
                if (result.NotAvailable) return Errors(StatusCodes.Status409Conflict, result.Errors);
                if (!result.IsValid) return Errors(StatusCodes.Status422UnprocessableEntity, result.Errors);
                return Results.Json(RecordWithActions(def, result.Record!, actions, caller));
            }
        });

        app.MapDelete("/api/data/{feature}/{entity}/{id}", (string feature, string entity, string id, HttpContext context, RecordService records) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            if (ChildRoute(model, def) is { } child) return child;
            if (Unwritable(def, StandardAction.Delete) is { } unwritable) return unwritable;
            var caller = context.GetCaller(model);
            if (Refused(model, def, StandardAction.Delete, caller) is { } forbidden) return forbidden;
            if (!RecordKeyRoute.TryRead(context, 1, def, out var key)) return RecordNotFound(feature, entity, id);
            var result = records.Delete(def, key, caller);
            return result.Status switch
            {
                DeleteStatus.Deleted => Results.NoContent(),
                DeleteStatus.Missing => RecordNotFound(feature, entity, id),
                DeleteStatus.Invalid => Errors(StatusCodes.Status422UnprocessableEntity, result.Errors),
                DeleteStatus.Disabled => Errors(StatusCodes.Status405MethodNotAllowed, result.Errors),
                _ => Errors(StatusCodes.Status409Conflict, result.Errors), // NotAvailable, Referenced
            };
        });

        app.MapPost("/api/command/{feature}/{command}/{id}", async (string feature, string command, string id, HttpContext context,
            CommandService commands, RecordActions recordActions) =>
        {
            // A kind command replaces a standard action (PUT or DELETE on /api/data); it does not run here.
            if (model.FindCommand(feature, command) is not { Kind: CommandKind.Custom } def || model.FindEntity(def.Entity) is not { } entity)
                return Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"Unknown command '{feature}/{command}'.")]);
            if (ChildRoute(model, entity) is { } child) return child;
            var caller = context.GetCaller(model);
            var actions = new RecordKeyActions(context, model, recordActions);
            // Keep the System boundary before id/body parsing, storage and extension dispatch, even in no-role mode.
            if (!Access.Allows(model, def, caller)) return Forbidden(def.Label.Text, entity);
            if (!RecordKeyRoute.TryRead(context, 1, entity, out var key))
                return Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"{entity.Label.Text} {id} was not found.")]);
            var (body, malformed) = await ReadBody(context.Request, allowEmpty: true);
            if (malformed is not null) return malformed;
            using (body)
            {
                var result = commands.Run(def, key, body?.RootElement ?? default, caller);
                return result.Status switch
                {
                    CommandStatus.Ok => Results.Json(RecordWithActions(entity, result.Record!, actions, caller)),
                    CommandStatus.NotFound => Errors(StatusCodes.Status404NotFound, result.Errors),
                    CommandStatus.NotAvailable => Errors(StatusCodes.Status409Conflict, result.Errors),
                    _ => Errors(StatusCodes.Status422UnprocessableEntity, result.Errors),
                };
            }
        });

        app.MapGet("/api/query/{feature}/{query}", (string feature, string query, HttpContext context, RecordService records) =>
        {
            if (model.FindQuery(feature, query) is not { } def || model.FindEntity(def.From) is not { } source)
            {
                if (model.FindSqlQuery(feature, query) is { } sqlQuery) return RunSql(model, sqlQuery, context);
                return Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"Unknown query '{feature}/{query}'.")]);
            }
            if (ChildRoute(model, source) is { } child) return child;
            var caller = context.GetCaller(model);
            if (Refused(model, source, StandardAction.Read, caller) is { } forbidden) return forbidden;
            var q = context.Request.Query;
            var result = records.Query(def, new ListRequest(Q(q, "page"), Q(q, "size"), Q(q, "sort"), Q(q, "dir")) { Params = ParamsOf(q) }, caller);
            if (!result.IsValid) return Errors(ParamStatus(result.Errors), result.Errors);
            return Results.Json(new
            {
                items = result.Items.Select(i => RecordJson.ToJson(i)).ToList(),
                total = result.Total,
                page = result.Page,
                size = result.Size,
            });
        });

        app.MapGet("/api/list/{feature}/{page}", (string feature, string page, HttpContext context, RecordService records, RecordActions recordActions) =>
        {
            // A report page: its grid names a sql query (design D11); resolved after the 404 and checked before any parameter.
            if (ui.For(feature).FindPage(page) is { Grid: { } reportGrid } && FindSqlQuery(model, reportGrid.Query) is { } reportQuery)
                return RunSql(model, reportQuery, context);
            if (ui.For(feature).FindPage(page) is not { Grid: { } grid } pageDef || FindQuery(model, grid.Query) is not { } def
                || model.FindEntity(def.From) is not { } source)
                return Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"Unknown list page '{feature}/{page}'.")]);
            if (ChildRoute(model, source) is { } child) return child;
            var caller = context.GetCaller(model);
            var actions = new RecordKeyActions(context, model, recordActions);
            if (Refused(model, source, StandardAction.Read, caller) is { } forbidden) return forbidden;
            var q = context.Request.Query;
            // Design D9: the view is looked up after the 404 and 403 checks, and a bad view runs no query.
            if (ViewOf(q, pageDef, $"{feature}/{page}", out var view) is { } viewError)
                return Errors(StatusCodes.Status400BadRequest, [viewError]);
            var listRequest = new ListRequest(Q(q, "page"), Q(q, "size"), Q(q, "sort"), Q(q, "dir"))
            {
                Filters = q.TryGetValue("f", out var f) ? f.Where(v => v is not null).Select(v => v!).ToList() : [],
                AllowedFilters = grid.UserFilters,
                View = view?.Where,
                Params = ParamsOf(q),
            };
            var result = records.Query(def, listRequest, caller);
            if (!result.IsValid) return Errors(ParamStatus(result.Errors), result.Errors);
            // Every row carries the root id; the actions are those of the query's source entity.
            var allowed = actions.For(source, result.Items.Select(i => IdOf(source, i)).ToList(), caller);
            return Results.Json(new
            {
                items = result.Items.Select(i => WithActions(RecordJson.ToJson(i), allowed[IdOf(source, i)])).ToList(),
                total = result.Total,
                page = result.Page,
                size = result.Size,
            });
        });

        app.MapGet("/api/lookup/{feature}/{entity}", (string feature, string entity, HttpContext context, RecordService records) =>
        {
            if (Find(model, feature, entity) is not { } def) return NotFound(feature, entity);
            if (ChildRoute(model, def) is { } child) return child;
            var caller = context.GetCaller(model);
            if (Refused(model, def, StandardAction.Read, caller) is { } forbidden) return forbidden;
            var result = records.Lookup(def, Q(context.Request.Query, "q"), Q(context.Request.Query, "size"), caller);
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

    /// <summary>The 403 <c>forbidden</c> message of design D10; <paramref name="action"/> is read, create, update, delete
    /// or a command label.</summary>
    public static string ForbiddenMessage(string action, EntityDef entity) => $"Your roles do not allow {action} on {entity.Label.Text}.";

    /// <summary>The 405 of design D1 item 6, answered before permissions and before the body is read: <c>readOnlyEntity</c>
    /// for a create, update or delete of a read-only entity, <c>deleteDisabled</c> for a delete when deletes are disabled.
    /// Null when the action is possible.</summary>
    internal static IResult? Unwritable(EntityDef entity, StandardAction action)
    {
        if (entity.Allows(action)) return null;
        var (code, message) = entity.ReadOnly
            ? ("readOnlyEntity", $"{entity.Label.Text} is read-only.")
            : ("deleteDisabled", $"{entity.Label.Text} cannot be deleted.");
        return Errors(StatusCodes.Status405MethodNotAllowed, [new FieldError(null, code, message)]);
    }

    internal static IResult? Refused(AppModel model, EntityDef entity, StandardAction action, Caller caller) =>
        Access.Allows(model, entity, action, caller) ? null : Forbidden(action.ToString().ToLowerInvariant(), entity);

    private static IResult Forbidden(string action, EntityDef entity) =>
        Errors(StatusCodes.Status403Forbidden, [new FieldError(null, "forbidden", ForbiddenMessage(action, entity))]);

    /// <summary>The key of a record or row: the root <c>id</c> value in the entity's key type.</summary>
    private static RecordKey IdOf(EntityDef entity, IReadOnlyDictionary<string, object?> row) => entity.Key.Parts.Count > 1 ? KeyValues.KeyOf(entity.Key, row) : KeyValues.KeyOf(entity.Key, row[IdKey]!);

    private static Dictionary<string, object?> RecordWithActions(EntityDef entity, Record record, RecordKeyActions actions, Caller caller)
    {
        var id = IdOf(entity, record);
        var json = RecordJson.ToJson(entity, record);
        if (actions.ReadOnlyNames(entity, id) is { Count: > 0 } readOnly) json[ReadOnlyKey] = readOnly;
        return WithActions(json, actions.For(entity, [id], caller)[id]);
    }

    /// <summary>Adds <c>_actions</c> as the last key (a dictionary keeps insertion order when nothing is removed).</summary>
    private static Dictionary<string, object?> WithActions(Dictionary<string, object?> json, IReadOnlyList<string> actions)
    {
        json[ActionsKey] = actions;
        return json;
    }

    /// <summary>The list page's <c>view</c> parameter (design D9): null with no view when it is absent or empty, the
    /// declared view otherwise; the error when it is repeated (<c>viewRepeated</c>) or names no view of the page
    /// (<c>unknownView</c>).</summary>
    private static FieldError? ViewOf(IQueryCollection q, PageDef page, string pageId, out ViewDef? view)
    {
        view = null;
        if (!q.TryGetValue("view", out var values) || values.Count == 0) return null;
        if (values.Count > 1)
            return new FieldError("view", "viewRepeated", $"Give at most one view; this request names {values.Count}.");
        var name = values[0];
        if (string.IsNullOrEmpty(name)) return null;
        if (page.FindView(name) is { } found)
        {
            view = found;
            return null;
        }
        return new FieldError("view", "unknownView", page.Views.Count == 0
            ? $"List page '{pageId}' declares no views."
            : $"Unknown view '{name}' of list page '{pageId}'. Views: {string.Join(", ", page.Views.Select(v => v.Name))}.");
    }

    /// <summary>The request keys that start with <c>p.</c>, as raw parameter values by name (design D1.3); empty values are
    /// kept so <see cref="QueryParams"/> can count repeats and treat an empty value as absent.</summary>
    private static Dictionary<string, IReadOnlyList<string>> ParamsOf(IQueryCollection q)
    {
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (key, values) in q)
            if (key.StartsWith(QueryParams.Prefix, StringComparison.Ordinal))
                result[key[QueryParams.Prefix.Length..]] = [.. values.Select(v => v ?? "")];
        return result;
    }

    /// <summary>Conversion diagnostics and parameterized database errors can expose normalized or transformed input.
    /// Keep value-free diagnostics and provider codes for those failures; retain the original database message only
    /// when the request supplied no query parameters (approved safe-log policy).</summary>
    private static string SqlErrorMessage(SqlQueryFailedException error, IQueryCollection query)
    {
        if (error.InnerException is Karu.Data.Dialect.ValueConversionException)
            return "A query value could not be converted to its declared type.";
        if (query.Keys.Any(k => k.StartsWith(QueryParams.Prefix, StringComparison.Ordinal)))
        {
            if (error.InnerException is System.Data.Common.DbException database)
            {
                if (database.SqlState is { Length: 5 } state && state.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'Z'))
                    return $"Database query failed (SQLSTATE {state}).";
                // SqlClient's ErrorCode is the same HRESULT for every error; its Number is the server's error number.
                var code = database.GetType().Name == "SqlException" && database.GetType().GetProperty("Number")?.GetValue(database) is int number
                    ? number : database.ErrorCode;
                return $"Database query failed (error code {code.ToString(CultureInfo.InvariantCulture)}).";
            }
            return "Database query failed.";
        }
        return error.InnerException?.Message ?? error.Message;
    }

    /// <summary>422 when every error is a bad or missing parameter value, else 400 (design D11).</summary>
    private static int ParamStatus(IReadOnlyList<FieldError> errors) =>
        errors.Count > 0 && errors.All(e => e.Code is QueryParams.RequiredCode or QueryParams.InvalidCode)
            ? StatusCodes.Status422UnprocessableEntity
            : StatusCodes.Status400BadRequest;

    /// <summary>The request keys a sql query does not take (design D1.7), in this order.</summary>
    private static readonly string[] SqlNotSupported = ["page", "size", "sort", "dir", "f", "view"];

    /// <summary>A sql query on <c>/api/query</c> or <c>/api/list</c> (design D11): access, then the keys that do not apply,
    /// then the parameters, then the run. The answer is <c>{ items, truncated }</c>.</summary>
    private static IResult RunSql(AppModel model, SqlQueryDef query, HttpContext context)
    {
        var caller = context.GetCaller(model);
        if (!Access.Allows(model, query, caller))
            return Errors(StatusCodes.Status403Forbidden, [new FieldError(null, "forbidden", $"Your roles do not allow running {query.Label.Text}.")]);
        var q = context.Request.Query;
        var unsupported = SqlNotSupported.Where(q.ContainsKey).Select(name => new FieldError(name, "notSupported",
            $"{name} does not apply to a sql query: {query.QualifiedName} orders its rows in its SQL and returns at most {query.MaxRows.ToString(CultureInfo.InvariantCulture)} rows.")).ToList();
        if (unsupported.Count > 0) return Errors(StatusCodes.Status400BadRequest, unsupported);
        var (values, errors) = QueryParams.Parse(query.Name, query.Params, ParamsOf(q), model);
        if (errors.Count > 0)
        {
            var fieldErrors = errors.Select(e => new FieldError(e.Parameter, e.Code, e.Message)).ToList();
            return Errors(ParamStatus(fieldErrors), fieldErrors);
        }
        var result = context.RequestServices.GetRequiredService<SqlQueryService>().Run(query, values);
        return Results.Json(new
        {
            items = result.Items.Select(row =>
            {
                var json = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var column in query.Columns) json[column.Name] = RecordJson.Format(column.Field, row[column.Name]);
                return json;
            }).ToList(),
            truncated = result.Truncated,
        });
    }

    /// <summary>A sql query by qualified name (e.g. Catalogue.BrandSummary), found by the feature's qualifier.</summary>
    private static SqlQueryDef? FindSqlQuery(AppModel model, string qualified)
    {
        var dot = qualified.LastIndexOf('.');
        if (dot <= 0) return null;
        var qualifier = qualified[..dot];
        return model.Features.FirstOrDefault(f => f.Qualifier == qualifier) is { } feature
            ? model.FindSqlQuery(feature.Name, qualified[(dot + 1)..])
            : null;
    }

    private static string? Q(IQueryCollection q, string key) => q.TryGetValue(key, out var v) && v.Count > 0 ? v[0] : null;

    /// <summary>The body as JSON, or a 400 in the error shape when it is not valid JSON. With
    /// <paramref name="allowEmpty"/>, an empty (or whitespace-only) body gives a null document, which counts as <c>{}</c>.</summary>
    private static async Task<(JsonDocument? Body, IResult? Malformed)> ReadBody(HttpRequest request, bool allowEmpty = false)
    {
        try
        {
            if (!allowEmpty) return (await JsonDocument.ParseAsync(request.Body), null);
            using var reader = new StreamReader(request.Body);
            var text = await reader.ReadToEndAsync();
            return (string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text), null);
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

    internal static IResult RecordNotFound(string feature, string entity, string id) =>
        Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"{feature}/{entity} {id} was not found.")]);

    internal static EntityDef? Find(AppModel model, string feature, string entity) =>
        model.Features.FirstOrDefault(f => f.Name == feature)?.Entities.FirstOrDefault(e => e.Name == entity);

    /// <summary>Aggregates D5: a child entity has no data, list, lookup or command routes of its own; it is read and
    /// written through its root. The 404 names the child and its root, before any permission check.</summary>
    internal static IResult? ChildRoute(AppModel model, EntityDef entity)
    {
        if (entity.Owner is not { } owner) return null;
        var root = model.FindEntity(owner.Root);
        var rootName = root is null ? owner.Root : $"{root.Feature}/{root.Name}";
        return Errors(StatusCodes.Status404NotFound,
            [new FieldError(null, "notFound", $"{entity.Feature}/{entity.Name} is read through {rootName}.")]);
    }

    internal static IResult NotFound(string feature, string entity) =>
        Errors(StatusCodes.Status404NotFound, [new FieldError(null, "notFound", $"Unknown entity '{feature}/{entity}'.")]);

    /// <summary>The 500 body of an extension failure: one error with field null, code <c>extensionFailed</c> and the
    /// message <c>&lt;Contract&gt; failed.</c>.</summary>
    public static IResult ExtensionFailed(ExtensionFailedException e) =>
        Errors(StatusCodes.Status500InternalServerError, [new FieldError(null, "extensionFailed", e.PublicMessage)]);

    /// <summary>The 500 body of a failed sql query: one error with field null, code <c>sqlQueryFailed</c> and the message
    /// <c>Query &lt;Feature&gt;.&lt;Query&gt; failed.</c>; the database message is only logged.</summary>
    internal static IResult SqlQueryFailed(SqlQueryFailedException e) =>
        Errors(StatusCodes.Status500InternalServerError, [new FieldError(null, "sqlQueryFailed", e.Message)]);

    /// <summary>The 502 body of a port failure: one error with field null, code <c>portFailed</c> and the message
    /// <c>The outside service &lt;Port&gt; failed; nothing was saved.</c>.</summary>
    internal static IResult PortFailed(PortFailedException e) =>
        Errors(StatusCodes.Status502BadGateway, [new FieldError(null, "portFailed", e.PublicMessage)]);

    internal static IResult Errors(int status, IEnumerable<FieldError> errors) =>
        Results.Json(new { errors = errors.Select(e => new { field = e.Field, code = e.Code, message = e.Message }).ToList() }, statusCode: status);
}

/// <summary>
/// The serialised <c>/api/metadata</c> body per role set (design D10): computed on first use with
/// <see cref="EffectiveUi.Compute(AppModel, UiOverrides, Caller)"/> and kept in a
/// <see cref="ConcurrentDictionary{TKey, TValue}"/>, so every caller with the same roles gets identical bytes. The key
/// is the caller's roles sorted ordinally and joined with <c>,</c>; the unrestricted caller (access checks off) has the
/// key <c>*</c>. The metadata is computed for the roles only (no name), so the key holds everything that varies.
/// </summary>
public sealed class MetadataCache(AppModel model, UiOverrides ui, string modelCommit)
{
    private readonly ConcurrentDictionary<string, string> _bodies = new(StringComparer.Ordinal);

    public static string KeyOf(Caller caller) =>
        caller.IsUnrestricted ? "*" : string.Join(",", caller.Roles.Order(StringComparer.Ordinal));

    public string For(Caller caller) => _bodies.GetOrAdd(KeyOf(caller), _ =>
    {
        var roles = caller.IsUnrestricted ? caller : new Caller(null, caller.Roles);
        var metadata = EffectiveUi.Compute(model, ui, roles) with { ModelCommit = modelCommit };
        return JsonSerializer.Serialize(metadata, UiMetadata.JsonOptions);
    });

    /// <summary>The number of cached bodies, one per distinct role set seen.</summary>
    public int Count => _bodies.Count;
}
