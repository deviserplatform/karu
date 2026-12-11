using System.Globalization;
using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>
/// The base class of a scheduled job (scheduled-jobs spec, design D5). A job class is public, non-abstract, has a public
/// parameterless constructor and is named like its contract in <c>infra/jobs.yaml</c>; the platform creates a new
/// instance per run and calls <see cref="Run"/> once.
/// </summary>
public abstract class ScheduledJob
{
    /// <summary>Does the job's work. An exception fails the run; the platform records it and never retries it early.</summary>
    public abstract Task Run(JobContext context);
}

/// <summary>
/// What a job sees of the platform: its names, a clock, a cancellation token, a paged query and a command run. It exposes
/// no connection, service or model. Only the queries and commands the job's contract lists may be used; any other name
/// throws <see cref="JobUsageException"/> (see <see cref="JobUsageException.Unlisted"/>). Commands run as the built-in
/// role System, each in its own transaction.
/// </summary>
public abstract class JobContext
{
    /// <summary>The largest page size of <see cref="Query"/>.</summary>
    public const int MaxPageSize = 100;

    /// <summary>The job's name in infra/jobs.yaml, e.g. <c>NightlyPremiumRefresh</c>.</summary>
    public abstract string Job { get; }

    /// <summary>The job contract's name, e.g. <c>RefreshPremiumFlags</c>.</summary>
    public abstract string Contract { get; }

    /// <summary>The run's id (the <c>karu_job_run</c> row); 0 in test helpers unless set.</summary>
    public abstract long RunId { get; }

    /// <summary>The platform clock, with <see cref="DateTimeKind.Utc"/>.</summary>
    public abstract DateTime UtcNow { get; }

    /// <summary>Fires when the host stops.</summary>
    public abstract CancellationToken CancellationToken { get; }

    /// <summary>Reads one page of a listed query by qualified name (<c>Catalogue.ActiveProducts</c>). <paramref name="page"/>
    /// starts at 1; <paramref name="size"/> is 1 to 100.</summary>
    public abstract JobQueryPage Query(string query, int page = 1, int size = 100);

    /// <summary>Runs a listed command by qualified name on the record with <paramref name="id"/> as System, in one
    /// transaction. <paramref name="input"/> holds CLR values by input field name (converted with the command's input
    /// fields, like an HTTP body). A refused run is a result that is not <see cref="JobCommandResult.Ok"/>, not an
    /// exception.</summary>
    public abstract JobCommandResult Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null);

    /// <summary>As <see cref="Run(string, long, IReadOnlyDictionary{string, object?})"/>, for an int id (an overload of its own, so that
    /// an int argument is not ambiguous between the <see cref="long"/> and <see cref="RecordKey"/> overloads).</summary>
    public JobCommandResult Run(string command, int id, IReadOnlyDictionary<string, object?>? input = null) => Run(command, (long)id, input);

    /// <summary>As <see cref="Run(string, long, IReadOnlyDictionary{string, object?})"/>, on the record with this key (an
    /// integer, uuid or string key). The default runs an integer key through the <see cref="long"/> overload and throws
    /// <see cref="InvalidCastException"/> for another; a host that serves non-integer keys overrides it.</summary>
    public virtual JobCommandResult Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Run(command, key.AsInt64(), input);
    }

    /// <summary>For implementations: throws <see cref="JobUsageException"/> unless the page and size are in range
    /// (<c>Page size must be from 1 to 100.</c>).</summary>
    protected static void CheckPaging(int page, int size)
    {
        if (size < 1 || size > MaxPageSize) throw new JobUsageException(JobUsageException.PageSizeMessage);
        if (page < 1) throw new JobUsageException(JobUsageException.PageMessage);
    }
}

/// <summary>
/// One row of a query page: the record key and the selected values in select order, keyed by path (<c>price</c>,
/// <c>brand.name</c>). Values follow the wire format's CLR types: string (string and enum), int, decimal (exact),
/// bool, <see cref="DateOnly"/>, <see cref="DateTime"/> (UTC), long (ids and references as the target id) or null.
/// <para>JSON (<see cref="ToJson"/>/<see cref="FromJson"/>): <c>{"id":7,"values":[{"path":"price","type":"decimal","value":1299.00},
/// {"path":"note","value":null}]}</c>; <c>type</c> is string, int, decimal, bool, date, datetime or long, and is left out
/// for null. The row's <c>id</c> is a JSON number for an integer key and a string for a uuid or string key
/// (<c>"id":"EU/WEST"</c>); read back, a string that is a canonical uuid is a uuid key and any other string a string key.</para>
/// </summary>
public sealed class JobRow
{
    readonly object?[] _values;
    readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    /// <summary>A row of <paramref name="id"/> with <paramref name="values"/> in select order. A value of another CLR
    /// type than the wire format's throws <see cref="FieldTypeException"/>; a path twice throws
    /// <see cref="ArgumentException"/>. A <see cref="DateTimeOffset"/> or non-UTC <see cref="DateTime"/> becomes UTC.</summary>
    public JobRow(long id, IEnumerable<KeyValuePair<string, object?>> values)
        : this(RecordKey.Of(id), values) { }

    /// <summary>As the <see cref="long"/> constructor, for an int id.</summary>
    public JobRow(int id, IEnumerable<KeyValuePair<string, object?>> values)
        : this(RecordKey.Of((long)id), values) { }

    /// <summary>A row of the record with this key (an integer, uuid or string key) with <paramref name="values"/> in
    /// select order; otherwise as the <see cref="long"/> constructor.</summary>
    public JobRow(RecordKey key, IEnumerable<KeyValuePair<string, object?>> values)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(values);
        Key = key;
        var paths = new List<string>();
        var list = new List<object?>();
        foreach (var (path, value) in values)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (_index.ContainsKey(path)) throw new ArgumentException($"Job row path '{path}' is given twice.", nameof(values));
            _index[path] = list.Count;
            paths.Add(path);
            list.Add(Normalise(path, value));
        }
        Paths = paths;
        _values = [.. list];
    }

    /// <summary>The same with (path, value) pairs.</summary>
    public JobRow(long id, params (string Path, object? Value)[] values)
        : this(id, values.Select(v => new KeyValuePair<string, object?>(v.Path, v.Value))) { }

    /// <summary>The same with (path, value) pairs, for an int id.</summary>
    public JobRow(int id, params (string Path, object? Value)[] values)
        : this(RecordKey.Of((long)id), values.Select(v => new KeyValuePair<string, object?>(v.Path, v.Value))) { }

    /// <summary>The same with (path, value) pairs, for the record with this key.</summary>
    public JobRow(RecordKey key, params (string Path, object? Value)[] values)
        : this(key, values.Select(v => new KeyValuePair<string, object?>(v.Path, v.Value))) { }

    /// <summary>The record key.</summary>
    public RecordKey Key { get; }

    /// <summary>The record id of an integer-keyed row; throws <see cref="InvalidOperationException"/> naming
    /// <see cref="Key"/> for a uuid or string key.</summary>
    public long Id => KeyText.AsLong(Key, "row " + Key.Text);

    /// <summary>The selected paths in select order.</summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>The value at a path (null or a CLR value); an unknown path throws <see cref="UnknownFieldException"/>.</summary>
    public object? this[string path] => _values[IndexOf(path)];

    /// <summary>True when the value at the path is null.</summary>
    public bool IsNull(string path) => this[path] is null;

    /// <summary>Reads a value as <typeparamref name="T"/>, which must be the value's own type (or its nullable form).
    /// An unknown path throws <see cref="UnknownFieldException"/>; another type, or a null read as a value type that
    /// cannot be null, throws <see cref="FieldTypeException"/>.</summary>
    public T Get<T>(string path)
    {
        var i = IndexOf(path);
        var value = _values[i];
        var requested = typeof(T);
        var underlying = Nullable.GetUnderlyingType(requested) ?? requested;
        var owner = Owner;
        if (value is null)
        {
            if (requested.IsValueType && Nullable.GetUnderlyingType(requested) is null)
                throw new FieldTypeException(owner, path, $"{owner}.{path} is null; read it as {requested.Name}? instead.");
            return default!;
        }
        if (underlying != value.GetType())
            throw new FieldTypeException(owner, path, $"{owner}.{path} is {TypeName(value)}; read it as {value.GetType().Name}, not as {Display(requested)}.");
        return (T)value;
    }

    string Owner => "row " + Key.Text;

    int IndexOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return _index.TryGetValue(path, out var i)
            ? i
            : throw new UnknownFieldException(Key.Text, path, Paths, "Job row");
    }

    static object? Normalise(string path, object? value) => value switch
    {
        null => null,
        string or int or decimal or bool or DateOnly or long => value,
        DateTime dt => dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc),
        },
        DateTimeOffset o => o.UtcDateTime,
        _ => throw new FieldTypeException("row", path,
            $"row.{path}: {Grammar.A(value.GetType().Name)} value cannot be a job row value; use string, int, decimal, bool, DateOnly, DateTime or long."),
    };

    static string TypeName(object value) => value switch
    {
        string => "string",
        int => "int",
        decimal => "decimal",
        bool => "bool",
        DateOnly => "date",
        DateTime => "datetime",
        _ => "long",
    };

    static string Display(Type t) => Nullable.GetUnderlyingType(t) is { } u ? u.Name + "?" : t.Name;

    static FieldKind KindOf(string type) => type switch
    {
        "string" => FieldKind.String,
        "int" => FieldKind.Int,
        "decimal" => FieldKind.Decimal,
        "bool" => FieldKind.Bool,
        "date" => FieldKind.Date,
        "datetime" => FieldKind.DateTime,
        "long" => FieldKind.Id,
        _ => throw new WireFormatException($"job row type '{type}' is not one of string, int, decimal, bool, date, datetime, long"),
    };

    /// <summary>The row as wire-format JSON (see the type's summary); values keep their exact type and scale.</summary>
    public JsonElement ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions))
        {
            writer.WriteStartObject();
            KeyText.WriteKey(writer, "id", Key);
            writer.WriteStartArray("values");
            for (var i = 0; i < Paths.Count; i++)
            {
                writer.WriteStartObject();
                writer.WriteString("path", Paths[i]);
                if (_values[i] is { } v)
                {
                    var type = TypeName(v);
                    writer.WriteString("type", type);
                    writer.WritePropertyName("value");
                    WireFormat.Write(writer, KindOf(type), v);
                }
                else
                {
                    writer.WriteNull("value");
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    /// <summary>Builds a row from <see cref="ToJson"/>'s format, strictly: anything else throws
    /// <see cref="WireFormatException"/>.</summary>
    public static JobRow FromJson(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object) throw new WireFormatException($"a job row must be a JSON object, not {json.ValueKind}");
        RecordKey? id = null;
        JsonElement? values = null;
        foreach (var p in json.EnumerateObject())
        {
            if (p.Name == "id" && id is null && KeyText.ReadKey(p.Value) is { } key) id = key;
            else if (p.Name == "values" && p.Value.ValueKind == JsonValueKind.Array) values = p.Value;
            else throw new WireFormatException($"a job row is {{ \"id\": <integer or string>, \"values\": [...] }}; property '{p.Name}' is not accepted here");
        }
        if (id is null || values is null) throw new WireFormatException("a job row needs an integer or string 'id' and a 'values' array");
        var pairs = new List<KeyValuePair<string, object?>>();
        foreach (var item in values.Value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new WireFormatException("each job row value must be a JSON object { path, type, value }");
            string? path = null, type = null;
            JsonElement? value = null;
            foreach (var p in item.EnumerateObject())
            {
                if (p.Name == "path" && p.Value.ValueKind == JsonValueKind.String) path = p.Value.GetString();
                else if (p.Name == "type" && p.Value.ValueKind == JsonValueKind.String) type = p.Value.GetString();
                else if (p.Name == "value") value = p.Value;
                else throw new WireFormatException($"a job row value is {{ \"path\", \"type\", \"value\" }}; property '{p.Name}' is not accepted");
            }
            if (path is null || value is null) throw new WireFormatException("a job row value needs a 'path' and a 'value'");
            if (value.Value.ValueKind == JsonValueKind.Null)
            {
                if (type is not null) throw new WireFormatException($"job row value '{path}' is null and must not have a type");
                pairs.Add(new(path, null));
                continue;
            }
            if (type is null) throw new WireFormatException($"job row value '{path}' needs a type");
            try
            {
                pairs.Add(new(path, WireFormat.Read(KindOf(type), value.Value)));
            }
            catch (WireFormatException e)
            {
                throw new WireFormatException($"job row value '{path}': {e.Message}");
            }
        }
        try
        {
            return new JobRow(id, pairs);
        }
        catch (ArgumentException e)
        {
            throw new WireFormatException(e.Message);
        }
    }

    public override string ToString() => $"row {Key.Text}";
}

/// <summary>One page of a query: its rows, the total row count, and the page number and size asked for.</summary>
public sealed record JobQueryPage(IReadOnlyList<JobRow> Rows, int Total, int Page, int Size);

/// <summary>An error of a refused command: the field (null for the record as a whole), a code and a message.</summary>
public sealed record JobFieldError(string? Field, string Code, string Message);

/// <summary>The status words of <see cref="JobCommandResult.Status"/>.</summary>
public static class JobCommandStatus
{
    public const string Ok = "ok";
    public const string Invalid = "invalid";
    public const string NotAvailable = "notAvailable";
    public const string NotFound = "notFound";
    public const string ApprovalUnavailable = "approvalUnavailable";
}

/// <summary>The outcome of <see cref="JobContext.Run"/>: a status (<see cref="JobCommandStatus"/>) and the field errors of
/// a refusal (empty when ok).</summary>
public sealed record JobCommandResult(string Status, IReadOnlyList<JobFieldError> Errors)
{
    public string Status { get; } = Status ?? throw new ArgumentNullException(nameof(Status));
    public IReadOnlyList<JobFieldError> Errors { get; } = Errors ?? throw new ArgumentNullException(nameof(Errors));

    /// <summary>True when the command ran and was saved: <see cref="Status"/> is <c>ok</c>.</summary>
    public bool Ok => Status == JobCommandStatus.Ok;

    /// <summary>The result of a command that ran: status ok, no errors.</summary>
    public static JobCommandResult Success() => new(JobCommandStatus.Ok, []);
}

/// <summary>Thrown when a job uses the context wrongly: a name its contract does not list, or a bad page size. It is a
/// bug in the job, not a refusal; the run fails with this message.</summary>
public sealed class JobUsageException(string message) : Exception(message)
{
    /// <summary>The message of a page size outside 1 to 100.</summary>
    public const string PageSizeMessage = "Page size must be from 1 to 100.";

    /// <summary>The message of a page number below 1.</summary>
    public const string PageMessage = "Page must be 1 or more.";

    /// <summary>The exception for a name the contract does not list; the one place that words it, shared by the runtime
    /// and the test helpers. Commands: <c>RefreshPremiumFlags may not run Catalogue.PublishProduct; its contract lists the
    /// commands Catalogue.RefreshPremium.</c> Queries: <c>RefreshPremiumFlags may not read Catalogue.AllProducts; its
    /// contract lists the queries Catalogue.ActiveProducts.</c> An empty list: <c>... its contract lists no commands.</c>
    /// Several names are joined with ", " in the given order.</summary>
    public static JobUsageException Unlisted(string contract, JobNameKind kind, string name, IEnumerable<string> listed)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(listed);
        var verb = kind == JobNameKind.Command ? "run" : "read";
        var noun = kind == JobNameKind.Command ? "commands" : "queries";
        var names = listed.ToArray();
        var tail = names.Length == 0 ? $"lists no {noun}" : $"lists the {noun} {string.Join(", ", names)}";
        return new JobUsageException($"{contract} may not {verb} {name}; its contract {tail}.");
    }
}

/// <summary>What a name used in a job is: a command to run or a query to read.</summary>
public enum JobNameKind
{
    Command,
    Query,
}
