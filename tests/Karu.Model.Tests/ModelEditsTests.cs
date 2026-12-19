using Karu.Model.Format;

namespace Karu.Model.Tests;

/// <summary>add-db-import 3.1: <see cref="ModelEdits"/> keeps every other line byte for byte and returns fixed points of
/// <see cref="ModelFormatter.Format"/>.</summary>
public sealed class ModelEditsTests
{
    static string Lines(params IEnumerable<string> lines) => string.Join("\n", lines) + "\n";

    static string App(params string[] features) =>
        Lines([.. new[] { "schemaVersion: 1", "name: shop", "label: Shop" }, .. features, "roles: [Clerk]"]);

    static void AssertFeature(string before, string feature, string expected)
    {
        var after = ModelEdits.AddFeature(before, feature);
        Assert.Equal(expected, after);
        Assert.Equal(after, ModelFormatter.Format(after, ModelFileKind.Application));
        // every line of the input is still there, in order, byte for byte
        var kept = before.Split('\n').Where(l => !l.StartsWith("features:", StringComparison.Ordinal)).ToList();
        var rest = after.Split('\n').Where(l => !l.StartsWith("features:", StringComparison.Ordinal)).ToList();
        Assert.Equal(kept.Where(l => !l.TrimStart().StartsWith("- ", StringComparison.Ordinal)), rest.Where(l => !l.TrimStart().StartsWith("- ", StringComparison.Ordinal)));
    }

    [Fact]
    public void AddFeature_on_an_empty_flow_list() =>
        AssertFeature(App("features: []"), "sales", App("features: [sales]"));

    [Fact]
    public void AddFeature_on_a_flow_list()
    {
        AssertFeature(App("features: [a]"), "sales", App("features: [a, sales]"));
        AssertFeature(App("features: [a, b]"), "sales", App("features: [a, b, sales]"));
    }

    [Fact]
    public void AddFeature_on_a_block_list_with_a_comment()
    {
        AssertFeature(
            App("features:", "  # the shop", "  - a", "  - b # last"),
            "sales",
            App("features:", "  # the shop", "  - a", "  - b # last", "  - sales"));
        // Without a comment the formatter writes the short list in flow style.
        AssertFeature(App("features:", "- a"), "sales", App("features: [a, sales]"));
    }

    [Fact]
    public void AddFeature_leaves_a_listed_feature_alone()
    {
        var flow = App("features: [a, sales]");
        Assert.Equal(flow, ModelEdits.AddFeature(flow, "sales"));
        var block = App("features:", "  - sales # here");
        Assert.Equal(block, ModelEdits.AddFeature(block, "sales"));
    }

    [Fact]
    public void AddFeature_adds_a_missing_key_after_the_label() =>
        AssertFeature(Lines("schemaVersion: 1", "name: shop", "label: Shop", "roles: [Clerk]"), "sales", App("features: [sales]"));

    [Fact]
    public void AddFeature_returns_text_that_does_not_parse_unchanged()
    {
        Assert.Equal("features: [a", ModelEdits.AddFeature("features: [a", "sales"));
        Assert.Equal("", ModelEdits.AddFeature("", "sales"));
    }

    [Fact]
    public void AddFeature_keeps_line_endings_of_other_lines_after_formatting()
    {
        // The formatter writes \n; the edit itself must not damage the text before that.
        var after = ModelEdits.AddFeature("schemaVersion: 1\r\nname: shop\r\nfeatures:\r\n  - a\r\n", "sales");
        Assert.Equal(Lines("schemaVersion: 1", "name: shop", "features: [a, sales]"), after);
    }

    static string Sources(params string[] lines) => Lines(lines);

    static void AssertSchema(string before, string name, string expected)
    {
        var after = ModelEdits.AddPlatformSchema(before, name, "karu_platform");
        Assert.Equal(expected, after);
        Assert.Equal(after, ModelFormatter.Format(after, ModelFileKind.Infrastructure));
    }

    [Fact]
    public void AddPlatformSchema_on_a_flow_entry_with_a_comment_above_it() =>
        AssertSchema(
            Sources("default: { dialect: sqlite, file: data/app.db }", "# the legacy database", "postgres: { dialect: postgresql, connectionEnv: LEGACY_DB }"),
            "postgres",
            Sources("default: { dialect: sqlite, file: data/app.db }", "# the legacy database", "postgres: { dialect: postgresql, connectionEnv: LEGACY_DB, platformSchema: karu_platform }"));

    [Fact]
    public void AddPlatformSchema_on_a_block_entry() =>
        AssertSchema(
            Sources("default: { dialect: sqlite }", "postgres:", "  # where it lives", "  dialect: postgresql", "  connectionEnv: LEGACY_DB # variable", "other: { dialect: sqlite }"),
            "postgres",
            Sources("default: { dialect: sqlite }", "postgres:", "  # where it lives", "  dialect: postgresql", "  connectionEnv: LEGACY_DB # variable", "  platformSchema: karu_platform", "other: { dialect: sqlite }"));

    [Fact]
    public void AddPlatformSchema_on_the_last_block_entry_without_a_final_newline()
    {
        var after = ModelEdits.AddPlatformSchema("postgres:\n  # c\n  dialect: postgresql\n  connectionEnv: DB", "postgres", "karu_platform");
        Assert.Equal(Sources("postgres:", "  # c", "  dialect: postgresql", "  connectionEnv: DB", "  platformSchema: karu_platform"), after);
    }

    [Fact]
    public void AddPlatformSchema_on_a_sqlserver_flow_entry_with_a_comment_above_it() =>
        AssertSchema(
            Sources("default: { dialect: sqlite, file: data/app.db }", "# the legacy database", "mssql: { dialect: sqlserver, connectionEnv: LEGACY_DB }"),
            "mssql",
            Sources("default: { dialect: sqlite, file: data/app.db }", "# the legacy database", "mssql: { dialect: sqlserver, connectionEnv: LEGACY_DB, platformSchema: karu_platform }"));

    [Fact]
    public void AddPlatformSchema_on_a_sqlserver_block_entry() =>
        AssertSchema(
            Sources("mssql:", "  dialect: sqlserver", "  connectionEnv: LEGACY_DB # variable", "other: { dialect: sqlite }"),
            "mssql",
            Sources("mssql:", "  dialect: sqlserver", "  connectionEnv: LEGACY_DB # variable", "  platformSchema: karu_platform", "other: { dialect: sqlite }"));

    [Fact]
    public void AddPlatformSchema_leaves_a_sqlserver_entry_that_has_one_alone()
    {
        var flow = Sources("mssql: { dialect: sqlserver, connectionEnv: DB, platformSchema: mine }");
        Assert.Equal(flow, ModelEdits.AddPlatformSchema(flow, "mssql", "karu_platform"));
    }

    [Fact]
    public void AddPlatformSchema_leaves_an_entry_that_has_one_alone()
    {
        var flow = Sources("postgres: { dialect: postgresql, connectionEnv: DB, platformSchema: mine }");
        Assert.Equal(flow, ModelEdits.AddPlatformSchema(flow, "postgres", "karu_platform"));
        var block = Sources("postgres:", "  # c", "  dialect: postgresql", "  platformSchema: mine", "  connectionEnv: DB");
        Assert.Equal(block, ModelEdits.AddPlatformSchema(block, "postgres", "karu_platform"));
    }

    [Fact]
    public void AddPlatformSchema_leaves_a_sqlite_entry_alone()
    {
        var flow = Sources("default: { dialect: sqlite, file: data/app.db }");
        Assert.Equal(flow, ModelEdits.AddPlatformSchema(flow, "default", "karu_platform"));
        var block = Sources("default:", "  # c", "  dialect: sqlite", "  file: data/app.db");
        Assert.Equal(block, ModelEdits.AddPlatformSchema(block, "default", "karu_platform"));
    }

    [Fact]
    public void AddPlatformSchema_leaves_an_undeclared_name_and_bad_text_alone()
    {
        var text = Sources("postgres: { dialect: postgresql, connectionEnv: DB }");
        Assert.Equal(text, ModelEdits.AddPlatformSchema(text, "legacy", "karu_platform"));
        Assert.Equal("a: [", ModelEdits.AddPlatformSchema("a: [", "a", "karu_platform"));
    }
}
