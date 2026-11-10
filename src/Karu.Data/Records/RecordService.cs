using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// List, read, create, update and delete records, run named queries and lookups for any entity of <paramref name="model"/>:
/// resolver → compiler → Dapper → value conversion (design §8, D4).
/// <para>With computed fields (add-extension-sdk D8, D9) the <paramref name="extensions"/> invoker calculates stored
/// fields on every save, in the save's transaction, and fields that are not stored on every read (get, list and the
/// read-backs of create and update). An entity with computed fields and no invoker throws
/// <see cref="InvalidOperationException"/> from <see cref="List"/>, <see cref="Get(EntityDef, long)"/>,
/// <see cref="Create"/> and <see cref="Update"/>. A failing calculation throws <see cref="ExtensionFailedException"/>
/// and nothing is written.</para>
/// <para>With rules (D8 step 4), create and update then run the entity's rules and those of its explicit
/// <c>kind: create</c> or <c>kind: update</c> command on the record as it would be stored; their <c>rule</c> errors
/// return in rule order and nothing is written. An entity with rules and no invoker throws
/// <see cref="InvalidOperationException"/> like one with computed fields.</para>
/// </summary>
public sealed class RecordService(IDialectProvider dialect, AppModel model, IExtensionInvoker? extensions = null, Karu.Data.Approvals.ApprovalRuntimeContext? approvals = null)
{
    private readonly SavePipeline _pipeline = new(dialect, model, extensions);

    // Boundary observation only; production still acquires the real provider gate before any actor/target reads.
    internal Action<DbConnection>? BeforeGate { get; init; }
    internal Action<DbConnection, DbTransaction>? AfterGate { get; init; }

    /// <summary>The calculation steps for this service's invoker (the pipeline's).</summary>
    internal RecordCalculations Calculations => _pipeline.Calculations;

    public ListResult List(EntityDef entity, ListRequest request)
    {
        Calculations.Require(entity);
        var resolution = QueryResolver.ListQuery(model, entity, request);
        if (!resolution.IsValid)
            return new ListResult([], 0, resolution.Page, resolution.Size, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = rows.Select(r => Calculated(entity, _pipeline.Reader.ToRecord(entity, compiled, r))).ToList();
        return new ListResult(items, total, resolution.Page, resolution.Size, []);
    }

    /// <summary>A named query (named-queries spec): rows keyed by path, a reference as <see cref="RefValue"/>.</summary>
    public QueryResult Query(QueryDef query, ListRequest request)
    {
        var resolution = QueryResolver.NamedQuery(model, query, request, dialect.Values);
        if (!resolution.IsValid)
            return new QueryResult([], 0, resolution.Page, resolution.Size, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = rows.Select(r => _pipeline.Reader.ToQueryRow(compiled, r)).ToList();
        return new QueryResult(items, total, resolution.Page, resolution.Size, []);
    }

    /// <summary>Live records of <paramref name="entity"/> for a picker (entity-references spec, Lookup endpoint).</summary>
    public LookupResult Lookup(EntityDef entity, string? q, string? size)
    {
        var resolution = QueryResolver.Lookup(entity, q, size);
        if (!resolution.IsValid) return new LookupResult([], 0, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = new List<RefValue>();
        foreach (var row in rows)
        {
            long id = 0;
            string? display = null;
            foreach (var (field, stored) in compiled.Values(row))
            {
                if (field.DisplayOf is null) id = (long)dialect.Values.FromDb(field.Field, stored)!;
                else display = Text(dialect.Values.FromDb(field.Field, stored));
            }
            items.Add(new RefValue(id, display ?? Text(id)!));
        }
        return new LookupResult(items, total, []);
    }

    /// <summary>
    /// Validate and insert one record. A field with a <c>default</c> that the body leaves out (every state field, which
    /// the body may not contain) starts at its default (design D6).
    /// </summary>
    /// <param name="caller">The request's caller, for nested writes; <see cref="Caller.Unrestricted"/> when null.</param>
    public CreateResult Create(EntityDef entity, JsonElement body, Caller? caller = null)
        => RootSave.Execute(dialect, _pipeline, approvals, caller ?? Caller.Unrestricted,
            scope => _pipeline.Create(scope, entity, body), (connection, outcome) =>
            {
                if (!outcome.IsOk) return new CreateResult(null, outcome.Errors);
                var newId = outcome.Id!.Value;
                var record = Get(connection, entity, newId) ?? throw new InvalidOperationException($"Created {entity.Name} {newId} could not be read back.");
                return new CreateResult(record, []);
            }, BeforeGate, AfterGate);

    /// <summary>The live record <paramref name="id"/> of <paramref name="entity"/>, or null when it is missing or soft-deleted.</summary>
    public Record? Get(EntityDef entity, long id)
    {
        Calculations.Require(entity);
        using var connection = dialect.Connections.Open();
        return Get(connection, entity, id);
    }

    /// <summary>
    /// Replace every declared field of the live record <paramref name="id"/> except its state fields with the create
    /// rules: a field left out is null, and <c>required</c> still applies (design D6). A state field in the body is a
    /// <c>readOnly</c> error, and the stored state is kept. When the entity's <c>readonlyWhen</c> holds for the record,
    /// or an explicit <c>kind: update</c> command's <c>availableWhen</c> does not, the result is
    /// <see cref="UpdateResult.NotAvailable"/>. Validation, the live check, the availability check, reference checks,
    /// the write and the unique mapping share one transaction; nothing is written unless the result is valid.
    /// </summary>
    /// <param name="caller">The request's caller, for nested writes; <see cref="Caller.Unrestricted"/> when null.</param>
    public UpdateResult Update(EntityDef entity, long id, JsonElement body, Caller? caller = null)
        => RootSave.Execute(dialect, _pipeline, approvals, caller ?? Caller.Unrestricted,
            scope => _pipeline.Update(scope, entity, id, body), (connection, outcome) =>
            {
                if (!outcome.IsOk) return outcome.Status switch
                {
                    WriteStatus.NotFound => UpdateResult.Missing,
                    WriteStatus.NotAvailable => UpdateResult.Refused(outcome.Errors[0]),
                    _ => new UpdateResult(null, outcome.Errors, false),
                };
                var record = Get(connection, entity, id) ?? throw new InvalidOperationException($"Updated {entity.Name} {id} could not be read back.");
                return new UpdateResult(record, [], false);
            }, BeforeGate, AfterGate);

    /// <summary>
    /// Soft-delete the live record <paramref name="id"/> (design D6), in one transaction: the live check
    /// (<see cref="DeleteStatus.Missing"/>), an explicit <c>kind: delete</c> command's <c>availableWhen</c>
    /// (<see cref="DeleteStatus.NotAvailable"/>), the live records of every entity that reference it through a reference
    /// field, a self reference by the same id left out (<see cref="DeleteStatus.Referenced"/>, one error per referencing
    /// entity in model order), then the explicit <c>kind: delete</c> command's handler (its refusal is
    /// <see cref="DeleteStatus.Invalid"/>), then <c>deleted_at</c> = now (UTC, truncated to milliseconds). Nothing is
    /// written unless the result is <see cref="DeleteStatus.Deleted"/>.
    /// </summary>
    /// <param name="caller">The request's caller, for nested writes; <see cref="Caller.Unrestricted"/> when null.</param>
    public DeleteResult Delete(EntityDef entity, long id, Caller? caller = null)
        => RootSave.Execute(dialect, _pipeline, approvals, caller ?? Caller.Unrestricted,
            scope => _pipeline.Delete(scope, entity, id), (_, outcome) => outcome.Status switch
            {
                WriteStatus.Ok => DeleteResult.Deleted,
                WriteStatus.NotFound => DeleteResult.Missing,
                WriteStatus.NotAvailable => new DeleteResult(DeleteStatus.NotAvailable, outcome.Errors),
                WriteStatus.Referenced => new DeleteResult(DeleteStatus.Referenced, outcome.Errors),
                WriteStatus.Invalid => new DeleteResult(DeleteStatus.Invalid, outcome.Errors),
                _ => throw new InvalidOperationException($"A delete ended as {outcome.Status}."),
            }, BeforeGate, AfterGate);

    /// <summary>The live record with, for an aggregate root, each child collection (its live children ordered by id) under
    /// the collection's name as <see cref="ChildRecords"/>.</summary>
    private Record? Get(DbConnection connection, EntityDef entity, long id)
    {
        if (_pipeline.Reader.Read(connection, null, entity, id) is not { } record) return null;
        Calculated(entity, record);
        foreach (var collection in entity.Children)
        {
            var child = _pipeline.Aggregates.ChildOf(collection);
            var items = _pipeline.Aggregates.Read(connection, null, collection, id);
            foreach (var item in items) Calculated(child, item);
            record[collection.Name] = new ChildRecords(child, items);
        }
        return record;
    }

    /// <summary>D9: <paramref name="record"/> with its computed fields that are not stored calculated.</summary>
    private Record Calculated(EntityDef entity, Record record)
    {
        Calculations.FillNotStored(entity, record);
        return record;
    }

    private (List<IDictionary<string, object?>> Rows, int Total, CompiledQuery Compiled) Run(ResolvedQuery query)
    {
        var compiled = dialect.QueryCompiler.Compile(query);
        using var connection = dialect.Connections.Open();
        var rows = RecordReader.Query(connection, compiled.Data, null);
        var total = Convert.ToInt32(connection.ExecuteScalar(compiled.Count.Sql, Params(compiled.Count)), CultureInfo.InvariantCulture);
        return (rows, total, compiled);
    }

    private static List<FieldError> Errors(QueryResolution resolution) =>
        resolution.Errors.Select(e => new FieldError(e.Parameter, e.Code, e.Message)).ToList();

    private static string? Text(object? value) => value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static DynamicParameters Params(CompiledSql sql) => new(sql.Parameters);
}
