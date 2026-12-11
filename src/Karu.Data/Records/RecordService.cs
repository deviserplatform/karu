using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.RowFilters;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// List, read, create, update and delete records, run named queries and lookups for any entity of <paramref name="model"/>:
/// resolver → compiler → Dapper → value conversion (design §8, D4).
/// <para>With computed fields (add-extension-sdk D8, D9) the <paramref name="extensions"/> invoker calculates stored
/// fields on every save, in the save's transaction, and fields that are not stored on every read (get, list and the
/// read-backs of create and update). An entity with computed fields and no invoker throws
/// <see cref="InvalidOperationException"/> from <see cref="List"/>, <see cref="Get(EntityDef, RecordKey)"/>,
/// <see cref="Create"/> and <see cref="Update"/>. A failing calculation throws <see cref="ExtensionFailedException"/>
/// and nothing is written.</para>
/// <para>With rules (D8 step 4), create and update then run the entity's rules and those of its explicit
/// <c>kind: create</c> or <c>kind: update</c> command on the record as it would be stored; their <c>rule</c> errors
/// return in rule order and nothing is written. An entity with rules and no invoker throws
/// <see cref="InvalidOperationException"/> like one with computed fields.</para>
/// </summary>
public sealed class RecordService(IDialectProvider dialect, AppModel model, IExtensionInvoker? extensions = null, Karu.Data.Approvals.ApprovalRuntimeContext? approvals = null, TimeProvider? time = null)
{
    private readonly SavePipeline _pipeline = new(dialect, model, extensions, time);
    private readonly RowFilterSource _rowFilters = new(model, extensions);

    // Boundary observation only; production still acquires the real provider gate before any actor/target reads.
    internal Action<DbConnection>? BeforeGate { get; init; }
    internal Action<DbConnection, DbTransaction>? AfterGate { get; init; }

    /// <summary>The calculation steps for this service's invoker (the pipeline's).</summary>
    internal RecordCalculations Calculations => _pipeline.Calculations;

    /// <summary>The row filter of <paramref name="entity"/> for <paramref name="caller"/> (add-conditions-audit-row-filter
    /// D9): null when the entity declares none or the filter does not restrict the caller.</summary>
    /// <exception cref="ExtensionFailedException">The filter failed or returned an invalid condition.</exception>
    internal ConditionDef? RowFilterFor(EntityDef entity, Caller caller) => _rowFilters.For(entity, caller);

    /// <summary>
    /// A page of live records of <paramref name="entity"/>, NOT narrowed by the entity's row filter: for platform code
    /// and tests. The API uses <see cref="List(EntityDef, ListRequest, Caller)"/>.
    /// </summary>
    public ListResult List(EntityDef entity, ListRequest request) => ListCore(entity, request, null);

    /// <summary>A page of the live records of <paramref name="entity"/> that <paramref name="caller"/>'s row filter shows (the
    /// total counts the same records).</summary>
    /// <exception cref="ExtensionFailedException">The entity's row filter failed; no rows are read.</exception>
    public ListResult List(EntityDef entity, ListRequest request, Caller caller) => ListCore(entity, request, caller);

    private ListResult ListCore(EntityDef entity, ListRequest request, Caller? caller)
    {
        Calculations.Require(entity);
        var rowFilter = caller is null ? null : _rowFilters.For(entity, caller);
        var resolution = QueryResolver.ListQuery(model, entity, request, rowFilter, dialect.Values);
        if (!resolution.IsValid)
            return new ListResult([], 0, resolution.Page, resolution.Size, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = rows.Select(r => Calculated(entity, _pipeline.Reader.ToRecord(entity, compiled, r))).ToList();
        return new ListResult(items, total, resolution.Page, resolution.Size, []);
    }

    /// <summary>A named query (named-queries spec): rows keyed by path, a reference as <see cref="RefValue"/>. NOT
    /// narrowed by a row filter; the API uses <see cref="Query(QueryDef, ListRequest, Caller)"/>.</summary>
    public QueryResult Query(QueryDef query, ListRequest request) => QueryCore(query, request, null);

    /// <summary>A named query whose source entity's row filter for <paramref name="caller"/> is ANDed into the query and
    /// its total.</summary>
    /// <exception cref="ExtensionFailedException">The source entity's row filter failed; no rows are read.</exception>
    public QueryResult Query(QueryDef query, ListRequest request, Caller caller) => QueryCore(query, request, caller);

    private QueryResult QueryCore(QueryDef query, ListRequest request, Caller? caller)
    {
        ConditionDef? rowFilter = null;
        if (caller is not null && model.FindEntity(query.From) is { } source)
            rowFilter = _rowFilters.For(source, caller);
        var resolution = QueryResolver.NamedQuery(model, query, request, dialect.Values, rowFilter);
        if (!resolution.IsValid)
            return new QueryResult([], 0, resolution.Page, resolution.Size, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = rows.Select(r => _pipeline.Reader.ToQueryRow(compiled, r)).ToList();
        return new QueryResult(items, total, resolution.Page, resolution.Size, []);
    }

    /// <summary>Live records of <paramref name="entity"/> for a picker (entity-references spec, Lookup endpoint), NOT
    /// narrowed by a row filter; the API uses <see cref="Lookup(EntityDef, string?, string?, Caller)"/>.</summary>
    public LookupResult Lookup(EntityDef entity, string? q, string? size) => LookupCore(entity, q, size, null);

    /// <summary>The live records of <paramref name="entity"/> that <paramref name="caller"/>'s row filter shows.</summary>
    /// <exception cref="ExtensionFailedException">The entity's row filter failed; no rows are read.</exception>
    public LookupResult Lookup(EntityDef entity, string? q, string? size, Caller caller) => LookupCore(entity, q, size, caller);

    private LookupResult LookupCore(EntityDef entity, string? q, string? size, Caller? caller)
    {
        var resolution = QueryResolver.Lookup(model, entity, q, size, caller is null ? null : _rowFilters.For(entity, caller), dialect.Values);
        if (!resolution.IsValid) return new LookupResult([], 0, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = new List<RefValue>();
        foreach (var row in rows)
        {
            RecordKey? id = null;
            string? display = null;
            foreach (var (field, stored) in compiled.Values(row))
            {
                if (field.DisplayOf is null) id = KeyValues.KeyOf(entity.Key, dialect.Values.FromDb(field.Field, stored)!);
                else display = Text(dialect.Values.FromDb(field.Field, stored));
            }
            items.Add(new RefValue(id!, display ?? id!.Text));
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
                var newId = outcome.Id!;
                var record = Get(connection, entity, newId) ?? throw new InvalidOperationException($"Created {entity.Name} {newId} could not be read back.");
                return new CreateResult(record, []);
            }, BeforeGate, AfterGate);

    /// <summary>The live record <paramref name="id"/> of <paramref name="entity"/>, or null when it is missing or soft-deleted.
    /// NOT narrowed by a row filter (platform code, tests and the read-back of a write); the API uses
    /// <see cref="Get(EntityDef, RecordKey, Caller)"/>.</summary>
    public Record? Get(EntityDef entity, RecordKey id)
    {
        Calculations.Require(entity);
        if (SavePipeline.NormalizeKey(entity, id) is not { } key) return null;
        using var connection = dialect.Connections.Open();
        return Get(connection, entity, key);
    }

    /// <summary>As <see cref="Get(EntityDef, RecordKey)"/>, but null also when <paramref name="caller"/>'s row filter hides the record.</summary>
    /// <exception cref="ExtensionFailedException">The entity's row filter failed.</exception>
    public Record? Get(EntityDef entity, RecordKey id, Caller caller)
    {
        Calculations.Require(entity);
        var rowFilter = _rowFilters.For(entity, caller);
        if (SavePipeline.NormalizeKey(entity, id) is not { } key) return null;
        using var connection = dialect.Connections.Open();
        if (rowFilter is not null && !Visible(connection, null, entity, key, rowFilter)) return null;
        return Get(connection, entity, key);
    }

    /// <summary>True when the live record <paramref name="id"/> matches <paramref name="rowFilter"/> (a count through the
    /// filtered by-id query).</summary>
    private bool Visible(DbConnection connection, DbTransaction? tx, EntityDef entity, RecordKey id, ConditionDef rowFilter)
    {
        if (SavePipeline.NormalizeKey(entity, id) is not { } key) return false;
        id = key;
        var count = dialect.QueryCompiler.Compile(QueryResolver.ByKey(model, entity, id, rowFilter, dialect.Values)).Count;
        return Convert.ToInt64(connection.ExecuteScalar(count.Sql, Params(count), tx), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>
    /// Inside a write's transaction and before its core: true when <paramref name="scope"/>'s caller has a row filter for
    /// <paramref name="entity"/> that does not show the live record <paramref name="id"/> (also when it is missing). The
    /// write then answers as for a missing record and writes nothing, not even an audit entry.
    /// </summary>
    internal bool Hidden(SaveScope scope, EntityDef entity, RecordKey id) =>
        _rowFilters.For(entity, scope.Caller) is { } rowFilter && !Visible(scope.Connection, scope.Transaction, entity, id, rowFilter);

    /// <summary>
    /// Replace every declared field of the live record <paramref name="id"/> except its state fields with the create
    /// rules: a field left out is null, and <c>required</c> still applies (design D6). A state field in the body is a
    /// <c>readOnly</c> error, and the stored state is kept. When the entity's <c>readonlyWhen</c> holds for the record,
    /// or an explicit <c>kind: update</c> command's <c>availableWhen</c> does not, the result is
    /// <see cref="UpdateResult.NotAvailable"/>. Validation, the live check, the availability check, reference checks,
    /// the write and the unique mapping share one transaction; nothing is written unless the result is valid.
    /// </summary>
    /// <param name="caller">The request's caller, for nested writes and its row filter (a record the filter hides is
    /// <see cref="UpdateResult.Missing"/>, before anything is written); <see cref="Caller.Unrestricted"/> when null.</param>
    public UpdateResult Update(EntityDef entity, RecordKey id, JsonElement body, Caller? caller = null)
    {
        // A key from the wire is typed by guessing; the entity's own key type decides (a key that does not parse is a missing record).
        if (SavePipeline.NormalizeKey(entity, id) is not { } key) return UpdateResult.Missing;
        return RootSave.Execute(dialect, _pipeline, approvals, caller ?? Caller.Unrestricted,
            scope => Hidden(scope, entity, key) ? WriteOutcome.Failed(WriteStatus.NotFound, []) : _pipeline.Update(scope, entity, key, body), (connection, outcome) =>
            {
                if (!outcome.IsOk) return outcome.Status switch
                {
                    WriteStatus.NotFound => UpdateResult.Missing,
                    WriteStatus.NotAvailable => UpdateResult.Refused(outcome.Errors[0]),
                    _ => new UpdateResult(null, outcome.Errors, false),
                };
                var record = Get(connection, entity, key) ?? throw new InvalidOperationException($"Updated {entity.Name} {key} could not be read back.");
                return new UpdateResult(record, [], false);
            }, BeforeGate, AfterGate);
    }

    /// <summary>
    /// Soft-delete the live record <paramref name="id"/> (design D6), in one transaction: the live check
    /// (<see cref="DeleteStatus.Missing"/>), an explicit <c>kind: delete</c> command's <c>availableWhen</c>
    /// (<see cref="DeleteStatus.NotAvailable"/>), the live records of every entity that reference it through a reference
    /// field, a self reference by the same id left out (<see cref="DeleteStatus.Referenced"/>, one error per referencing
    /// entity in model order), then the explicit <c>kind: delete</c> command's handler (its refusal is
    /// <see cref="DeleteStatus.Invalid"/>), then <c>deleted_at</c> = now (UTC, truncated to milliseconds). Nothing is
    /// written unless the result is <see cref="DeleteStatus.Deleted"/>.
    /// </summary>
    /// <param name="caller">The request's caller, for nested writes and its row filter (a record the filter hides is
    /// <see cref="DeleteStatus.Missing"/>, before anything is written); <see cref="Caller.Unrestricted"/> when null.</param>
    public DeleteResult Delete(EntityDef entity, RecordKey id, Caller? caller = null)
    {
        if (SavePipeline.NormalizeKey(entity, id) is not { } key) return DeleteResult.Missing;
        return RootSave.Execute(dialect, _pipeline, approvals, caller ?? Caller.Unrestricted,
            scope => Hidden(scope, entity, key) ? WriteOutcome.Failed(WriteStatus.NotFound, []) : _pipeline.Delete(scope, entity, key), (_, outcome) => outcome.Status switch
            {
                WriteStatus.Ok => DeleteResult.Deleted,
                WriteStatus.NotFound => DeleteResult.Missing,
                WriteStatus.NotAvailable => new DeleteResult(DeleteStatus.NotAvailable, outcome.Errors),
                WriteStatus.Referenced => new DeleteResult(DeleteStatus.Referenced, outcome.Errors),
                WriteStatus.Invalid => new DeleteResult(DeleteStatus.Invalid, outcome.Errors),
                WriteStatus.Disabled => new DeleteResult(DeleteStatus.Disabled, outcome.Errors),
                _ => throw new InvalidOperationException($"A delete ended as {outcome.Status}."),
            }, BeforeGate, AfterGate);
    }

    /// <summary>The live record with, for an aggregate root, each child collection (its live children ordered by id) under
    /// the collection's name as <see cref="ChildRecords"/>.</summary>
    private Record? Get(DbConnection connection, EntityDef entity, RecordKey id)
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
