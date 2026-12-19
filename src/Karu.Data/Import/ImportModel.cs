namespace Karu.Data.Import;

/// <summary>What to import (add-db-import design D2).</summary>
/// <param name="Feature">The feature name; it must match the feature folder pattern.</param>
/// <param name="Dialect">The dialect of the data source: <c>postgresql</c>, <c>sqlite</c> or <c>sqlserver</c>.</param>
/// <param name="Schema">The schema read (<c>--schema</c>), or null.</param>
/// <param name="TableGlobs">The <c>--table</c> patterns; empty selects every table and view.</param>
public sealed record ImportOptions(string Feature, string Dialect, string? Schema, IReadOnlyList<string> TableGlobs);

/// <summary>The generated files and findings of one import.</summary>
/// <param name="AppText">The feature application file.</param>
/// <param name="StorageText">The storage file.</param>
/// <param name="Entities">The imported entity names in file order.</param>
/// <param name="Diagnostics">The findings in output order.</param>
public sealed record ImportResult(
    string AppText, string StorageText, IReadOnlyList<string> Entities, IReadOnlyList<ImportDiagnostic> Diagnostics);

public enum ImportSeverity { Warning, Note }

/// <summary>A finding about the database. Not a model diagnostic: it has no KARU code.</summary>
/// <param name="Table">The table or view the finding is about.</param>
/// <param name="Column">The column, or null when the finding is about the whole table.</param>
public sealed record ImportDiagnostic(ImportSeverity Severity, string Table, string? Column, string Message)
{
    /// <summary><c>warning: Orders.CustomerID: message</c>, <c>note: Orders: message</c>.</summary>
    public override string ToString()
    {
        var kind = Severity == ImportSeverity.Note ? "note" : "warning";
        var where = Column is null ? Table : $"{Table}.{Column}";
        return $"{kind}: {where}: {Message}";
    }
}
