using System.Collections;
using System.Data;
using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Query.SqlQueries;

/// <summary>One result row: the declared columns' converted values, in declaration order, readable by column name.</summary>
public sealed class SqlRow : IReadOnlyDictionary<string, object?>
{
    private readonly string[] _names;
    private readonly object?[] _values;

    public SqlRow(IReadOnlyList<string> names, IReadOnlyList<object?> values)
    {
        if (names.Count != values.Count) throw new ArgumentException("names and values differ in length", nameof(values));
        _names = [.. names];
        _values = [.. values];
    }

    public int Count => _names.Length;

    public IEnumerable<string> Keys => _names;

    public IEnumerable<object?> Values => _values;

    /// <exception cref="KeyNotFoundException">No column of that exact name.</exception>
    public object? this[string key] =>
        Array.IndexOf(_names, key) is var i and >= 0 ? _values[i] : throw new KeyNotFoundException(key);

    public bool ContainsKey(string key) => Array.IndexOf(_names, key) >= 0;

    public bool TryGetValue(string key, out object? value)
    {
        var i = Array.IndexOf(_names, key);
        value = i >= 0 ? _values[i] : null;
        return i >= 0;
    }

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
    {
        for (var i = 0; i < _names.Length; i++) yield return new(_names[i], _values[i]);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>The rows of a sql query run (at most <c>MaxRows</c>) and whether the SQL held more.</summary>
public sealed record SqlQueryResult(IReadOnlyList<SqlRow> Items, bool Truncated);

/// <summary>Runs sql queries in a read-only session (design D10).</summary>
public sealed class SqlQueryService(IDialectProvider provider)
{
    /// <summary>The database command timeout of a sql query, in seconds.</summary>
    public const int CommandTimeoutSeconds = 30;

    /// <summary>
    /// The active dialect's file text unchanged, and one parameter per declared parameter: the stored form of the value
    /// in <paramref name="values"/> (<c>Values.ToQueryParameter</c>), or null when the key is absent.
    /// </summary>
    /// <exception cref="InvalidOperationException">The query has no file for the active dialect.</exception>
    /// <exception cref="ValueConversionException">A value does not fit its parameter's type.</exception>
    public CompiledSql Prepare(SqlQueryDef query, IReadOnlyDictionary<string, object> values)
    {
        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var p in query.Params)
            parameters[p.Name] = values.TryGetValue(p.Name, out var v) ? provider.Values.ToQueryParameter(p.Field, v) : null;
        return new CompiledSql(FileFor(query).Text, parameters);
    }

    /// <summary>
    /// Runs the query in a read-only session that is always rolled back. Reads at most <c>MaxRows + 1</c> rows; the extra
    /// one only sets <c>Truncated</c>.
    /// </summary>
    /// <exception cref="SqlQueryFailedException">The database failed or refused, or a value does not fit its column.</exception>
    public SqlQueryResult Run(SqlQueryDef query, IReadOnlyDictionary<string, object> values)
    {
        string? column = null;
        try
        {
            var compiled = Prepare(query, values);
            using var session = provider.OpenReadOnlySession();
            var arguments = new DynamicParameters();
            foreach (var p in query.Params)
            {
                var dbType = provider.Values.ParameterType(p.Field.Type);
                var value = compiled.Parameters[p.Name];
                // Npgsql writes an Int64 parameter from a long only.
                if (dbType == DbType.Int64 && value is int i) value = (long)i;
                arguments.Add(p.Name, value, dbType);
            }

            using var reader = session.Connection.ExecuteReader(new CommandDefinition(
                compiled.Sql, arguments, session.Transaction, commandTimeout: CommandTimeoutSeconds));

            var ordinals = new int[query.Columns.Count];
            var names = new string[query.Columns.Count];
            for (var c = 0; c < ordinals.Length; c++)
            {
                names[c] = query.Columns[c].Name;
                ordinals[c] = FindOrdinal(reader, names[c]);
                if (ordinals[c] < 0)
                {
                    column = names[c];
                    throw new ValueConversionException($"The query returned no column named '{names[c]}'.");
                }
            }

            var items = new List<SqlRow>();
            var truncated = false;
            while (reader.Read())
            {
                if (items.Count == query.MaxRows) { truncated = true; break; }
                var row = new object?[ordinals.Length];
                for (var c = 0; c < row.Length; c++)
                {
                    column = names[c];
                    row[c] = SqlValues.Convert(query.Columns[c], reader.GetValue(ordinals[c]), provider.Values);
                }
                column = null;
                items.Add(new SqlRow(names, row));
            }
            return new SqlQueryResult(items, truncated);
        }
        catch (Exception ex) when (ex is DbException or ValueConversionException)
        {
            throw new SqlQueryFailedException(query, column, ex);
        }
    }

    private SqlFileDef FileFor(SqlQueryDef query) =>
        query.Files.TryGetValue(provider.Name, out var file)
            ? file
            : throw new InvalidOperationException($"Sql query '{query.QualifiedName}' has no file for dialect '{provider.Name}'.");

    private static int FindOrdinal(IDataReader reader, string name)
    {
        for (var i = 0; i < reader.FieldCount; i++)
            if (string.Equals(reader.GetName(i), name, StringComparison.Ordinal)) return i;
        return -1;
    }
}
