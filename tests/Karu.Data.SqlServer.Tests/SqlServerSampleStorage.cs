namespace Karu.Data.SqlServer.Tests;

/// <summary>
/// The SQL Server form of <c>samples/legacy-orders/infra/storage/sales.yaml</c> (add-sqlserver-existing-databases design D2):
/// the committed text with exactly two replacements, <c>dialect: postgresql</c> to <c>dialect: sqlserver</c> (once) and
/// <c>type: timestamp</c> to <c>type: datetime2</c> (three times). Both counts are asserted, so a later edit of the sample
/// fails loudly. The sample itself is never changed. Other test projects cannot reference this one; they copy the four literals.
/// </summary>
public static class SqlServerSampleStorage
{
    /// <summary>The dialect line of the committed storage file.</summary>
    public const string DialectFrom = "dialect: postgresql";

    /// <summary>The dialect line of the SQL Server form.</summary>
    public const string DialectTo = "dialect: sqlserver";

    /// <summary>The declaration of the three date-time columns in the committed storage file.</summary>
    public const string TimestampFrom = "type: timestamp";

    /// <summary>The declaration of the same columns in the SQL Server form.</summary>
    public const string TimestampTo = "type: datetime2";

    /// <summary>How often <see cref="DialectFrom"/> occurs in the committed file.</summary>
    public const int DialectCount = 1;

    /// <summary>How often <see cref="TimestampFrom"/> occurs in the committed file.</summary>
    public const int TimestampCount = 3;

    /// <summary>The storage file, relative to a copy of the sample.</summary>
    public const string RelativePath = "infra/storage/sales.yaml";

    /// <summary>The sample folder of the repository.</summary>
    public static string SampleFolder => Path.Combine(TestSupport.RepoRoot(), "samples", "legacy-orders");

    /// <summary>The SQL Server form of <paramref name="text"/>, the committed storage file's text.</summary>
    /// <exception cref="InvalidOperationException">A literal does not occur as often as expected.</exception>
    public static string Form(string text)
    {
        Expect(text, DialectFrom, DialectCount);
        Expect(text, TimestampFrom, TimestampCount);
        return text.Replace(DialectFrom, DialectTo, StringComparison.Ordinal).Replace(TimestampFrom, TimestampTo, StringComparison.Ordinal);
    }

    /// <summary>Copies the sample to a new temporary folder, applies <see cref="Form"/> to its storage file and returns the
    /// folder. The caller deletes it.</summary>
    public static string CopyToTemp()
    {
        var folder = Path.Combine(Path.GetTempPath(), "karu-sqlserver-sample-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectory(SampleFolder, folder);
            var file = Path.Combine(folder, RelativePath);
            File.WriteAllText(file, Form(File.ReadAllText(file)));
            return folder;
        }
        catch
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            throw;
        }
    }

    private static void Expect(string text, string literal, int count)
    {
        var found = text.Split(literal).Length - 1;
        if (found != count)
            throw new InvalidOperationException($"the sample storage file holds '{literal}' {found} times, expected {count}");
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
