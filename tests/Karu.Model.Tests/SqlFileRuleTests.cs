using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>KARU327 for the .sql files of sql queries and the KARU604 warnings for unused files (design D5, D7).</summary>
public class SqlFileRuleTests
{
    static List<Diagnostic> Load(string fixture) => ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture)).Diagnostics;

    static Diagnostic Single(string fixture, string code, Severity severity)
    {
        var d = Assert.Single(Load(fixture), x => x.Code == code);
        Assert.Equal(severity, d.Severity);
        return d;
    }

    [Theory]
    [InlineData("sql-file-dialects-declared")]
    [InlineData("sql-file-sqlite-only")]
    [InlineData("sql-file-semicolon-in-text")]
    public void Valid_files_give_no_diagnostic(string fixture) => Assert.Empty(Load(fixture));

    [Fact]
    public void A_missing_postgresql_file_is_an_error_at_the_sql_value_naming_the_data_source()
    {
        var d = Single("sql-file-postgresql-missing", Codes.SqlFile, Severity.Error);
        Assert.Equal(("features/catalogue/catalogue.app.yaml", 12, 10), (d.File, d.Line, d.Col));
        Assert.Contains("features/catalogue/BrandSummary.postgresql.sql is missing for data source 'postgres'", d.Message);
    }

    [Fact]
    public void A_second_statement_is_an_error_at_its_line_in_the_sql_file()
    {
        var d = Single("sql-file-second-statement", Codes.SqlFile, Severity.Error);
        Assert.Equal(("features/catalogue/BrandSummary.sqlite.sql", 6, 1), (d.File, d.Line, d.Col));
        Assert.Contains("holds more than one statement", d.Message);
    }

    [Fact]
    public void A_write_statement_is_an_error_at_line_one()
    {
        var d = Single("sql-file-write", Codes.SqlFile, Severity.Error);
        Assert.Equal(("features/catalogue/BrandSummary.sqlite.sql", 1, 1), (d.File, d.Line, d.Col));
        Assert.Contains("a sql query starts with select or with", d.Message);
    }

    [Fact]
    public void An_undeclared_parameter_is_an_error_at_its_line_with_a_suggestion()
    {
        var d = Single("sql-file-undeclared-param", Codes.SqlFile, Severity.Error);
        Assert.Equal(("features/catalogue/BrandSummary.postgresql.sql", 4, 18), (d.File, d.Line, d.Col));
        Assert.Contains("'minPrize' is not a parameter of 'BrandSummary'; did you mean 'minPrice'?", d.Message);
    }

    [Fact]
    public void An_unused_parameter_is_an_error_at_the_parameter_key_naming_the_file()
    {
        var d = Single("sql-file-unused-param", Codes.SqlFile, Severity.Error);
        Assert.Equal(("features/catalogue/catalogue.app.yaml", 13, 60), (d.File, d.Line, d.Col));
        Assert.Contains("BrandSummary.sqlite.sql does not use the parameter 'brand'", d.Message);
    }

    [Fact]
    public void A_table_missing_from_reads_is_an_error_at_its_line_naming_table_and_entity()
    {
        var d = Single("sql-file-table-not-declared", Codes.SqlFile, Severity.Error);
        Assert.Equal(("features/catalogue/BrandSummary.sqlite.sql", 2, 31), (d.File, d.Line, d.Col));
        Assert.Contains("reads 'catalogue_brand' (entity 'Catalogue.Brand'), which reads of 'BrandSummary' does not list", d.Message);
    }

    [Fact]
    public void A_platform_table_is_an_error_at_its_line()
    {
        var d = Single("sql-file-platform-table", Codes.SqlFile, Severity.Error);
        Assert.Equal(("features/catalogue/BrandSummary.sqlite.sql", 3, 64), (d.File, d.Line, d.Col));
        Assert.Contains("a sql query does not read platform tables", d.Message);
    }

    [Fact]
    public void A_reads_entity_no_file_names_is_a_warning_at_the_reads_item()
    {
        var d = Single("sql-file-unused-reads", Codes.SqlFile, Severity.Warning);
        Assert.Equal(("features/catalogue/catalogue.app.yaml", 15, 22), (d.File, d.Line, d.Col));
        Assert.Contains("'Catalogue.Brand'", d.Message);
        Assert.Contains("catalogue_brand", d.Message);
    }

    [Fact]
    public void An_orphan_file_is_a_KARU604_warning_at_the_file()
    {
        var d = Single("sql-file-orphan", Codes.StrayFile, Severity.Warning);
        Assert.Equal(("features/catalogue/OldReport.sqlite.sql", 1, 1), (d.File, d.Line, d.Col));
        Assert.Contains("no sql query names 'OldReport'", d.Message);
    }

    [Fact]
    public void A_file_of_an_unknown_dialect_is_a_KARU604_warning_naming_the_dialect()
    {
        var d = Single("sql-file-unknown-dialect", Codes.StrayFile, Severity.Warning);
        Assert.Equal(("features/catalogue/BrandSummary.mssql.sql", 1, 1), (d.File, d.Line, d.Col));
        Assert.Contains("'mssql' is not a dialect that infra/datasources.yaml declares", d.Message);
    }

    [Fact]
    public void The_files_of_a_sql_query_give_no_KARU604()
    {
        Assert.DoesNotContain(Load("sql-file-dialects-declared"), d => d.Code == Codes.StrayFile);
        Assert.DoesNotContain(Load("sql-files-loaded"), d => d.Code == Codes.StrayFile);
    }

    [Fact]
    public void The_wave_one_fixtures_get_no_sql_file_diagnostic()
    {
        foreach (var f in new[] { "sql-files-loaded", "sql-files-stray", "sql-shape-yaml-key" })
            Assert.DoesNotContain(Load(f), d => d.Code == Codes.SqlFile);
    }

    [Fact]
    public void A_sql_query_without_reads_gets_no_table_errors_from_its_files()
    {
        // The sql query rules report the missing reads (KARU326); the file rules must not repeat it per table.
        var dir = Path.Combine(Path.GetTempPath(), "karu-sqlfile-noreads-" + Guid.NewGuid().ToString("N"));
        try
        {
            Copy(Path.Combine(TestPaths.Fixtures, "sql-file-sqlite-only"), dir);
            var app = Path.Combine(dir, "features", "catalogue", "catalogue.app.yaml");
            File.WriteAllLines(app, File.ReadAllLines(app).Where(l => !l.TrimStart().StartsWith("reads:")));
            var diags = ModelLoader.Load(dir).Diagnostics;
            Assert.DoesNotContain(diags, d => d.Code == Codes.SqlFile);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(from)) Copy(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }
}
