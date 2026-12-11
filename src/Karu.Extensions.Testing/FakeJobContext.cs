using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing;

/// <summary>
/// The <see cref="JobContext"/> of a job under test (design D13), made by <see cref="ExtensionTestHost.JobContext"/> from
/// the contract in <c>infra/jobs.yaml</c>. Queries answer the canned rows set with <c>OnQuery</c>, paged by the fake as
/// the platform pages them; commands answer ok unless <see cref="OnRun"/> says otherwise, and every command run is
/// recorded in <see cref="Calls"/>. A query or command the contract does not list throws <see cref="JobUsageException"/>
/// with the runtime's text (<see cref="JobUsageException.Unlisted"/>); so does a bad page or size
/// (<c>CheckPaging</c>). Nothing touches a database.
/// </summary>
public sealed class FakeJobContext : JobContext
{
    /// <summary>The clock of a new fake: 2026-01-01T00:00:00Z.</summary>
    public static readonly DateTime DefaultClock = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    readonly string _job;
    readonly string _contract;
    readonly IReadOnlyList<string> _queries;
    readonly IReadOnlyList<string> _commands;
    readonly Dictionary<string, JobRow[]> _rows = new(StringComparer.Ordinal);
    readonly Dictionary<string, Func<RecordKey, IReadOnlyDictionary<string, object?>?, JobCommandResult>> _answers = new(StringComparer.Ordinal);
    readonly List<(string Command, long Id, IReadOnlyDictionary<string, object?>? Input)> _calls = [];
    readonly List<(string Command, RecordKey Key, IReadOnlyDictionary<string, object?>? Input)> _keyCalls = [];
    readonly List<(string Query, int Page, int Size)> _queryCalls = [];
    DateTime _clock = DefaultClock;

    /// <summary>A fake for <paramref name="contract"/> (listing <paramref name="queries"/> and <paramref name="commands"/>,
    /// qualified names) run as job <paramref name="job"/>. Normally made with <see cref="ExtensionTestHost.JobContext"/>.</summary>
    public FakeJobContext(string job, string contract, IEnumerable<string> queries, IEnumerable<string> commands)
    {
        _job = job ?? throw new ArgumentNullException(nameof(job));
        _contract = contract ?? throw new ArgumentNullException(nameof(contract));
        _queries = [.. queries ?? throw new ArgumentNullException(nameof(queries))];
        _commands = [.. commands ?? throw new ArgumentNullException(nameof(commands))];
    }

    public override string Job => _job;

    public override string Contract => _contract;

    /// <summary>The run id the job sees (<see cref="JobContext.RunId"/>); 0 unless set.</summary>
    public long Id { get; set; }

    public override long RunId => Id;

    /// <summary>The clock the job sees (<see cref="JobContext.UtcNow"/>), settable; always UTC (a local time is converted,
    /// an unspecified one taken as UTC).</summary>
    public DateTime Clock
    {
        get => _clock;
        set => _clock = value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }

    public override DateTime UtcNow => _clock;

    /// <summary>The token the job sees (<see cref="JobContext.CancellationToken"/>), settable; none by default.</summary>
    public CancellationToken Cancellation { get; set; }

    public override CancellationToken CancellationToken => Cancellation;

    /// <summary>The commands the job ran on integer-keyed records, in order, with the id and the input it gave (null when
    /// none). A command whose name is not listed throws before it is recorded. <see cref="KeyCalls"/> holds every run.</summary>
    public IReadOnlyList<(string Command, long Id, IReadOnlyDictionary<string, object?>? Input)> Calls => _calls;

    /// <summary>Every command the job ran, in order, with the key of the record (an integer, uuid or string key) and the
    /// input it gave (null when none).</summary>
    public IReadOnlyList<(string Command, RecordKey Key, IReadOnlyDictionary<string, object?>? Input)> KeyCalls => _keyCalls;

    /// <summary>The query pages the job read, in order (name, page, size); a refused call (unlisted name, bad paging) is not recorded.</summary>
    public IReadOnlyList<(string Query, int Page, int Size)> QueryCalls => _queryCalls;

    /// <summary>Sets the canned rows of a listed query. Each row is a dictionary of path to value; the entry <c>id</c>
    /// (a <see cref="long"/>, <see cref="int"/>, <see cref="Guid"/> or <see cref="RecordKey"/>; give a string key as
    /// <c>RecordKey.Of("EU/WEST")</c>) is the
    /// record key (rows without one are numbered from 1), the other
    /// entries are the values in the order given (the types of <see cref="JobRow"/>). An unlisted name throws
    /// <see cref="JobUsageException"/>.</summary>
    public FakeJobContext OnQuery(string query, params IReadOnlyDictionary<string, object?>[] rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var made = new JobRow[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i] ?? throw new ArgumentNullException(nameof(rows), $"Row {i} is null.");
            var id = RecordKey.Of(i + 1);
            var values = new List<KeyValuePair<string, object?>>();
            foreach (var pair in row)
            {
                if (pair.Key == "id")
                    id = pair.Value switch
                    {
                        long l => RecordKey.Of(l),
                        int n => RecordKey.Of(n),
                        Guid g => RecordKey.Of(g),
                        RecordKey k => k,
                        _ => throw new ArgumentException($"The id of row {i} must be a long, an int, a Guid or a RecordKey.", nameof(rows)),
                    };
                else values.Add(pair);
            }
            made[i] = new JobRow(id, values);
        }
        return OnQuery(query, made);
    }

    /// <summary>Sets the canned rows of a listed query from ready <see cref="JobRow"/>s. An unlisted name throws
    /// <see cref="JobUsageException"/>.</summary>
    public FakeJobContext OnQuery(string query, IEnumerable<JobRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        RequireListed(query, JobNameKind.Query);
        _rows[query] = [.. rows];
        return this;
    }

    /// <summary>Sets the answer of a listed command: called with the id and the input of each run (the result replaces
    /// the default <see cref="JobCommandResult.Success"/>), for example a refusal
    /// <c>new JobCommandResult(JobCommandStatus.Invalid, [new JobFieldError("price", "min", "...")])</c>. A run on a record
    /// whose key is not an integer throws <see cref="InvalidCastException"/>: use the <see cref="RecordKey"/> overload. An
    /// unlisted name throws <see cref="JobUsageException"/>.</summary>
    public FakeJobContext OnRun(string command, Func<long, IReadOnlyDictionary<string, object?>?, JobCommandResult> answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        RequireListed(command, JobNameKind.Command);
        _answers[command] = (key, input) => answer(key.AsInt64(), input);
        return this;
    }

    /// <summary>As <see cref="OnRun(string, Func{long, IReadOnlyDictionary{string, object?}?, JobCommandResult})"/>, with the
    /// key of the record (an integer, uuid or string key). It has its own name because a lambda would be ambiguous between
    /// the two <c>OnRun</c> delegate types.</summary>
    public FakeJobContext OnRunKey(string command, Func<RecordKey, IReadOnlyDictionary<string, object?>?, JobCommandResult> answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        RequireListed(command, JobNameKind.Command);
        _answers[command] = answer;
        return this;
    }

    public override JobQueryPage Query(string query, int page = 1, int size = MaxPageSize)
    {
        RequireListed(query, JobNameKind.Query);
        CheckPaging(page, size);
        _queryCalls.Add((query, page, size));
        var all = _rows.TryGetValue(query, out var rows) ? rows : [];
        var slice = all.Skip((page - 1) * size).Take(size).ToArray();
        return new JobQueryPage(slice, all.Length, page, size);
    }

    public override JobCommandResult Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null) =>
        Run(command, RecordKey.Of(id), input);

    public override JobCommandResult Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        RequireListed(command, JobNameKind.Command);
        _keyCalls.Add((command, key, input));
        if (key.Types is [RecordKeyPartType.Integer]) _calls.Add((command, (long)key.Parts[0], input));
        return _answers.TryGetValue(command, out var answer) ? answer(key, input) : JobCommandResult.Success();
    }

    void RequireListed(string name, JobNameKind kind)
    {
        ArgumentNullException.ThrowIfNull(name);
        var listed = kind == JobNameKind.Command ? _commands : _queries;
        if (!listed.Contains(name, StringComparer.Ordinal))
            throw JobUsageException.Unlisted(_contract, kind, name, listed);
    }
}
