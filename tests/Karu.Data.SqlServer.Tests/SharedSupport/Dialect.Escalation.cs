using Karu.Data.SqlKata;

namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>Every query dialect whose compiled SQL a server-free test checks, on each provider. SQL Server is not listed: the
    /// shared test asserts double-quoted names and the SQL Server compiler brackets its names (the established
    /// <c>*.sqlserver.sql</c> goldens of the SQLite test project pin that), so <c>ApprovalPendingSqlTests</c> of this project checks
    /// <see cref="KataDialect.SqlServer"/> in its own form.</summary>
    public static IReadOnlyList<KataDialect> EscalationQueryDialects { get; } = new[] { KataDialect.Sqlite, KataDialect.PostgreSql };
}
