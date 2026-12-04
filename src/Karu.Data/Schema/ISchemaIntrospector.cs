using System.Data.Common;

namespace Karu.Data.Schema;

/// <summary>
/// Reads the schema of a live database into <see cref="DatabaseSchema"/> using fixed catalog statements with every name
/// bound as a parameter (ADR-0042). Reading never writes and works in a read-only session.
/// </summary>
public interface ISchemaIntrospector
{
    /// <param name="connection">An open connection.</param>
    /// <param name="filter">Schemas and tables to read; null reads the current schema.</param>
    /// <param name="transaction">The transaction the connection is in, if any (a read-only session has one).</param>
    DatabaseSchema Read(DbConnection connection, SchemaFilter? filter = null, DbTransaction? transaction = null);
}
