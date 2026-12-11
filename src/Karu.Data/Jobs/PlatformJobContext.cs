using System.Globalization;
using System.Text.Json;
using Karu.Data.Commands;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Data.Jobs;

/// <summary>
/// What a running job sees of the platform (scheduled-jobs "Job context runs only listed names", design D8): the listed
/// queries and commands of its contract and nothing else. Queries go through <see cref="RecordService"/> with the row filter of
/// <see cref="JobCaller"/>; commands through <see cref="CommandService.RunForJob"/>, each in its own transaction, as System.
/// One context per run; calls are synchronous and run on the caller's thread, outside any transaction of the job's own.
/// </summary>
public sealed class PlatformJobContext : JobContext
{
    /// <summary>The caller of every job read and write: no name, the single role <c>System</c>. It holds no permission entry;
    /// the contract's lists are the grant, and row filters still apply to it.</summary>
    public static Caller JobCaller { get; } = new(null, new HashSet<string>(StringComparer.Ordinal) { "System" });

    private readonly JobDef _job;
    private readonly JobContractDef _contract;
    private readonly AppModel _model;
    private readonly RecordService _records;
    private readonly CommandService _commands;
    private readonly TimeProvider _time;

    /// <param name="job">The job being run.</param>
    /// <param name="contract">The job's contract (the lists of queries and commands it may use).</param>
    /// <param name="model">The running model; listed names are resolved in it.</param>
    /// <param name="records">The record service built with the runtime approval context (audit on).</param>
    /// <param name="commands">The command service built with the runtime approval context.</param>
    /// <param name="runId">The <c>karu_job_run</c> id of this run.</param>
    /// <param name="time">The platform clock; <see cref="TimeProvider.System"/> when null.</param>
    /// <param name="cancellationToken">Fires when the host stops.</param>
    public PlatformJobContext(JobDef job, JobContractDef contract, AppModel model, RecordService records, CommandService commands,
        long runId, TimeProvider? time = null, CancellationToken cancellationToken = default)
    {
        _job = job ?? throw new ArgumentNullException(nameof(job));
        _contract = contract ?? throw new ArgumentNullException(nameof(contract));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _records = records ?? throw new ArgumentNullException(nameof(records));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        RunId = runId;
        _time = time ?? TimeProvider.System;
        CancellationToken = cancellationToken;
    }

    public override string Job => _job.Name;
    public override string Contract => _contract.Name;
    public override long RunId { get; }
    public override DateTime UtcNow => _time.GetUtcNow().UtcDateTime;
    public override CancellationToken CancellationToken { get; }

    public override JobQueryPage Query(string query, int page = 1, int size = MaxPageSize)
    {
        ArgumentNullException.ThrowIfNull(query);
        CheckPaging(page, size);
        if (!_contract.Queries.Contains(query, StringComparer.Ordinal))
            throw JobUsageException.Unlisted(_contract.Name, JobNameKind.Query, query, _contract.Queries);
        var def = _model.Queries.FirstOrDefault(q => q.QualifiedName == query)
            ?? throw new JobUsageException($"{_contract.Name} lists the query {query}, which the model does not declare.");
        var result = _records.Query(def, new ListRequest(page.ToString(CultureInfo.InvariantCulture), size.ToString(CultureInfo.InvariantCulture)), JobCaller);
        if (!result.IsValid)
            throw new JobUsageException($"Query {query} refused the request: {string.Join(" ", result.Errors.Select(e => e.Message))}");
        return new JobQueryPage([.. result.Items.Select(ToRow)], result.Total, result.Page, result.Size);
    }

    public override JobCommandResult Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null) =>
        RunCore(command, id, null, input);

    /// <summary>Runs the listed command on the record with <paramref name="key"/> of any key type. The engine parses the key
    /// again as the command entity's key type (a key from a job is typed by guessing); one that does not parse is
    /// <see cref="JobCommandStatus.NotFound"/>.</summary>
    public override JobCommandResult Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        return RunCore(command, 0, key, input);
    }

    private JobCommandResult RunCore(string command, long id, RecordKey? key, IReadOnlyDictionary<string, object?>? input)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!_contract.Commands.Contains(command, StringComparer.Ordinal))
            throw JobUsageException.Unlisted(_contract.Name, JobNameKind.Command, command, _contract.Commands);
        var def = _model.Commands.FirstOrDefault(c => c.QualifiedName == command)
            ?? throw new JobUsageException($"{_contract.Name} lists the command {command}, which the model does not declare.");
        var body = input is null ? JsonSerializer.SerializeToElement(new Dictionary<string, object?>()) : JsonSerializer.SerializeToElement(input);
        return key is null ? _commands.RunForJob(def, id, body, _job.Name) : _commands.RunForJob(def, key, body, _job.Name);
    }

    private static JobRow ToRow(QueryRow row)
    {
        var id = row.Fields.TryGetValue("id", out var idField) && idField.KeyType != KeyType.Int
            ? KeyValues.KeyOf(idField.KeyType, row["id"]!)
            : RecordKey.Of(Convert.ToInt64(row["id"], CultureInfo.InvariantCulture));
        var values = new List<KeyValuePair<string, object?>>();
        foreach (var (path, value) in row)
        {
            if (path == "id") continue;
            row.Fields.TryGetValue(path, out var field);
            values.Add(new(path, CellValue(field, value)));
        }
        return new JobRow(id, values);
    }

    private static object? CellValue(FieldDef? field, object? value) => value switch
    {
        null => null,
        RefValue reference => KeyValues.ToJson(reference.Id),
        _ when field?.Type == FieldType.Int => System.Convert.ToInt32(value, CultureInfo.InvariantCulture),
        _ when field is { Type: FieldType.Id } && KeyValues.KeyTypeOf(field) is KeyType.Uuid or KeyType.String => value.ToString(),
        _ when field?.Type is FieldType.Id or FieldType.Ref => System.Convert.ToInt64(value, CultureInfo.InvariantCulture),
        _ => value,
    };
}
