using Karu.Data.SqlKata;

namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>Every query dialect whose compiled SQL a server-free test checks, on each provider.</summary>
    public static IReadOnlyList<KataDialect> EscalationQueryDialects { get; } = new[] { KataDialect.Sqlite, KataDialect.PostgreSql };
}
