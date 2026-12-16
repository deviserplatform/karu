namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>How long the write gate may be awaited once its holder has rolled back: 60 ms on this provider.</summary>
    public static TimeSpan ReleasedGateTimeout => TimeSpan.FromMilliseconds(60);

    /// <summary>True when a reader on another connection waits for an open write transaction to commit instead of seeing the
    /// committed state at once.</summary>
    public static bool ReaderBlocksUntilCommit => true;

    /// <summary>The column type of a hand-made decimal field (<c>price</c>) that the record reader accepts.</summary>
    public const string ApprovalDecimalColumn = "NUMERIC(12,2)";
}
