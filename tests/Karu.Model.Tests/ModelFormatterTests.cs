using Karu.Model.Format;
using Karu.Shared;

namespace Karu.Model.Tests;

/// <summary>add-model-format group 2: the model style (design D2), comments kept (D3) and stable formatting.</summary>
public sealed class ModelFormatterTests
{
    static string App(string text) => ModelFormatter.Format(text, ModelFileKind.Application);
    static string Other(string text) => ModelFormatter.Format(text, ModelFileKind.Ui);

    static string Lines(params string[] lines) => string.Join("\n", lines) + "\n";

    // ---- model-format spec scenarios ----

    [Fact]
    public void A_field_on_one_line()
    {
        var text = Lines(
            "entities:",
            "  Cart:",
            "    fields:",
            "      owner:",
            "        type: string",
            "        max: 300",
            "        unique: true");
        Assert.Equal(Lines(
            "entities:",
            "  Cart:",
            "    fields:",
            "      owner: { type: string, max: 300, unique: true }"), App(text));
    }

    [Fact]
    public void A_commented_field_stays_a_block()
    {
        var text = Lines(
            "entities:",
            "  Cart:",
            "    fields:",
            "      owner:",
            "        type: string",
            "        max: 300  # the identity provider's longest subject",
            "        unique: true");
        Assert.Equal(Lines(
            "entities:",
            "  Cart:",
            "    fields:",
            "      owner:",
            "        type: string",
            "        max: 300 # the identity provider's longest subject",
            "        unique: true"), App(text));
    }

    [Fact]
    public void Short_reference()
    {
        var text = Lines(
            "entities:",
            "  Order:",
            "    fields:",
            "      customer: { ref: Customers.Customer, required: true }",
            "      replaces: { ref: Order }",
            "      total: { type: Money, required: true }",
            "      note: { type: string, required: false }",
            "      shipping: { value: Address, required: true }");
        Assert.Equal(Lines(
            "entities:",
            "  Order:",
            "    fields:",
            "      customer: Customers.Customer",
            "      replaces: Order?",
            "      total: Money",
            "      note: string?",
            "      shipping: Address"), App(text));
    }

    [Fact]
    public void Unneeded_quotes()
    {
        var text = Lines(
            "commands:",
            "  Seal:",
            "    'on': Cart",
            "    label: \"Seal the cart\"");
        Assert.Equal(Lines(
            "commands:",
            "  Seal:",
            "    on: Cart",
            "    label: Seal the cart"), App(text));
    }

    // ---- the rest of design D2 ----

    [Fact]
    public void Short_fields_are_for_application_files_and_field_maps_only()
    {
        var text = Lines(
            "types:",
            "  Code: { type: string }",
            "entities:",
            "  Order:",
            "    fields:",
            "      code: { type: string, max: 10 }",
            "      kind: { type: enum, values: [A, B] }");
        Assert.Equal(text, App(text));
        var field = Lines("entities:", "  Order:", "    fields:", "      code: { type: string }");
        Assert.Equal(field, Other(field));
        Assert.Equal(Lines("entities:", "  Order:", "    fields:", "      code: string?"), App(field));
    }

    [Fact]
    public void A_value_object_part_is_shortened_only_from_type()
    {
        var text = Lines(
            "valueObjects:",
            "  Address:",
            "    fields:",
            "      city: { type: string, required: true }",
            "      zip: { type: string }");
        Assert.Equal(Lines("valueObjects:", "  Address:", "    fields:", "      city: string", "      zip: string?"), App(text));
    }

    [Fact]
    public void Command_input_fields_are_shortened()
    {
        var text = Lines("commands:", "  Ship:", "    on: Order", "    input:", "      carrier: { type: string, required: true }");
        Assert.Equal(Lines("commands:", "  Ship:", "    on: Order", "    input:", "      carrier: string"), App(text));
    }

    [Fact]
    public void Structural_maps_are_block_style()
    {
        var text = Lines(
            "entities: { Order: { fields: { a: string }, access: { read: [Sales] } } }",
            "queries:",
            "  Open: { entity: Order, where: { status: Open } }");
        Assert.Equal(Lines(
            "entities:",
            "  Order:",
            "    fields:",
            "      a: string",
            "    access: { read: [Sales] }",
            "queries:",
            "  Open:",
            "    entity: Order",
            "    where:",
            "      status: Open"), App(text));
    }

    [Fact]
    public void Condition_trees_are_block_style_with_flow_leaves()
    {
        var text = Lines(
            "commands:",
            "  Pay:",
            "    on: Order",
            "    availableWhen: { all: [ { status: Open }, { total: { gt: 0 } } ] }",
            "    readonlyWhen: { not: { status: Draft } }",
            "    visibleWhen: { status: { in: [Open, Paid] } }");
        Assert.Equal(Lines(
            "commands:",
            "  Pay:",
            "    on: Order",
            "    availableWhen:",
            "      all:",
            "        - status: Open",
            "        - total: { gt: 0 }",
            "    readonlyWhen:",
            "      not:",
            "        status: Draft",
            "    visibleWhen:",
            "      status: { in: [Open, Paid] }"), App(text));
    }

    [Fact]
    public void A_flow_map_longer_than_the_line_limit_is_a_block()
    {
        var label = new string('x', 90);
        var text = Lines("pages:", "  Home:", $"    header: {{ title: {label}, subtitle: short }}");
        Assert.Equal(Lines("pages:", "  Home:", "    header:", $"      title: {label}", "      subtitle: short"), Other(text));
        var fits = Lines("pages:", "  Home:", "    header: { title: abc, subtitle: short }");
        Assert.Equal(fits, Other(fits));
    }

    [Fact]
    public void Lists_of_maps_are_block_lists_indented_under_their_key()
    {
        var text = Lines(
            "approvals:",
            "  Big:",
            "    steps:",
            "    - name: first",
            "      role: Manager",
            "      label: { en: First }",
            "    - { name: second }");
        Assert.Equal(Lines(
            "approvals:",
            "  Big:",
            "    steps:",
            "      - name: first",
            "        role: Manager",
            "        label: { en: First }",
            "      - { name: second }"), Other(text));
    }

    [Fact]
    public void Scalars_are_quoted_only_when_YAML_1_2_needs_it()
    {
        var text = Lines(
            "a: 'yes'",
            "b: 'on'",
            "c: '1'",
            "d: 'true'",
            "e: ''",
            "f: ' padded'",
            "g: 'a: b'",
            "h: 'a #b'",
            "i: \"it's\"",
            "i2: \"'quoted'\"",
            "j: \"line\\nbreak\"",
            "k: '*star'",
            "l: 'null'",
            "m: \"0 0 2 * * ?\"",
            "n: [ 'a,b', plain ]",
            "o: 12.5",
            "p: ~");
        Assert.Equal(Lines(
            "a: yes",
            "b: on",
            "c: '1'",
            "d: 'true'",
            "e: ''",
            "f: ' padded'",
            "g: 'a: b'",
            "h: 'a #b'",
            "i: it's",
            "i2: \"'quoted'\"",
            "j: \"line\\nbreak\"",
            "k: '*star'",
            "l: 'null'",
            "m: 0 0 2 * * ?",
            "n: ['a,b', plain]",
            "o: 12.5",
            "p: ~"), Other(text));
    }

    [Fact]
    public void Comments_and_blank_lines_are_kept_in_place()
    {
        var text = Lines(
            "# The sales feature.",
            "",
            "",
            "entities:",
            "",
            "  # An order of a customer.",
            "  Order:",
            "    fields:",
            "      a: string   # first",
            "      # b: string (later)",
            "",
            "  Customer: # people",
            "    fields:",
            "      name: string",
            "",
            "# trailing words");
        Assert.Equal(Lines(
            "# The sales feature.",
            "",
            "entities:",
            "  # An order of a customer.",
            "  Order:",
            "    fields:",
            "      a: string # first",
            "      # b: string (later)",
            "",
            "  Customer: # people",
            "    fields:",
            "      name: string",
            "",
            "# trailing words"), App(text));
    }

    [Fact]
    public void Comments_in_lists_are_kept_and_stable()
    {
        var text = Lines(
            "scenarios:",
            "  # first case",
            "  - name: one # the name",
            "    note: |",
            "      # not a comment",
            "    steps:",
            "    - # an item comment",
            "      run: A",
            "      with: { x: B }",
            "    # before the second item",
            "    - run: C",
            "      # inside the item, at the end",
            "    # at the end of the steps",
            "  - name: two",
            "# the end");
        var once = Other(text);
        Assert.Equal(Lines(
            "scenarios:",
            "  # first case",
            "  - name: one # the name",
            "    note: |",
            "      # not a comment",
            "    steps:",
            "      - # an item comment",
            "        run: A",
            "        with: { x: B }",
            "      # before the second item",
            "      - run: C",
            "        # inside the item, at the end",
            "      # at the end of the steps",
            "  - name: two",
            "# the end"), once);
        Assert.Equal(once, Other(once));
        Assert.Equal(Comments(text), Comments(once));
        Assert.Equal(Tree(text), Tree(once));
    }

    [Fact]
    public void A_comment_inside_a_flow_map_makes_it_a_block()
    {
        var text = Lines("ports:", "  Pay:", "    input: { amount: decimal, # in cents", "             currency: string }");
        Assert.Equal(Lines("ports:", "  Pay:", "    input:", "      amount: decimal # in cents", "      currency: string"), Other(text));
    }

    [Fact]
    public void A_trailing_comment_on_a_flow_map_stays_after_it()
    {
        var text = Lines("channels:", "  log:   { adapter: LogChannel }     # development only");
        Assert.Equal(Lines("channels:", "  log: { adapter: LogChannel } # development only"), Other(text));
    }

    [Fact]
    public void A_literal_block_scalar_is_kept()
    {
        var text = Lines("scenarios:", "  - name: notes", "    note: |", "      line one", "", "        indented", "    then: done");
        Assert.Equal(text, Other(text));
        Assert.Equal("line one\n\n  indented\n", Value(Other(text), "scenarios", 0, "note"));
    }

    [Fact]
    public void A_file_ends_with_one_newline()
    {
        Assert.Equal("a: 1\n", Other("a: 1"));
        Assert.Equal("a: 1\n", Other("a: 1\n\n\n"));
        Assert.Equal("", Other(""));
        Assert.Equal("# only a comment\n", Other("# only a comment\n\n"));
    }

    [Fact]
    public void Infrastructure_files_keep_named_leaf_maps_on_one_line()
    {
        var text = Lines("default:", "  dialect: sqlite", "  file: data/shop.db");
        Assert.Equal(Lines("default: { dialect: sqlite, file: data/shop.db }"), ModelFormatter.Format(text, ModelFileKind.Infrastructure));
        Assert.Equal(text, ModelFormatter.Format(text, ModelFileKind.Ui));
    }

    [Theory]
    [InlineData("app.yaml", ModelFileKind.Application)]
    [InlineData("features/sales/sales.app.yaml", ModelFileKind.Application)]
    [InlineData("features/sales/sales.ui.yaml", ModelFileKind.Ui)]
    [InlineData("features/sales/sales.scenarios.yaml", ModelFileKind.Scenarios)]
    [InlineData("infra/datasources.yaml", ModelFileKind.Infrastructure)]
    [InlineData("infra/storage/sales.yaml", ModelFileKind.Storage)]
    [InlineData("infra/storage/notes.txt", null)]
    [InlineData("infra/storage/sub/sales.yaml", null)]
    [InlineData("features/sales/other.app.yaml", null)]
    [InlineData("migrations/sqlite/0001.sql", null)]
    [InlineData("themes/x/theme.yaml", null)]
    public void The_files_of_karu_fmt(string path, ModelFileKind? kind) => Assert.Equal(kind, ModelFormatter.KindOf(path));

    // add-storage-mapping "Unformatted storage file": columns over flow lines go to one entry per line; id, softDelete and
    // { column, type } stay on one line; comments are kept.
    [Fact]
    public void Storage_files_have_one_column_per_line_and_flow_leaf_maps_and_keep_comments()
    {
        var text = Lines(
            "# Orders of the legacy database.",
            "entities:",
            "  Order:",
            "    mode: mapped",
            "    table: Orders",
            "    id:",
            "      column: OrderID",
            "      generate: identity",
            "    columns: { number: OrderNumber, orderDate: { column: OrderDate, type: timestamp }, shipTo: { line1: ShipAddress, city: ShipCity } }   # all columns",
            "    softDelete:",
            "      column: CancelledAt",
            "      kind: timestamp",
            "    ignore:",
            "      - RowVersion");
        var formatted = Lines(
            "# Orders of the legacy database.",
            "entities:",
            "  Order:",
            "    mode: mapped",
            "    table: Orders",
            "    id: { column: OrderID, generate: identity }",
            "    columns: # all columns",
            "      number: OrderNumber",
            "      orderDate: { column: OrderDate, type: timestamp }",
            "      shipTo: { line1: ShipAddress, city: ShipCity }",
            "    softDelete: { column: CancelledAt, kind: timestamp }",
            "    ignore: [RowVersion]");
        Assert.Equal(formatted, ModelFormatter.Format(text, ModelFileKind.Storage));
        Assert.Equal(formatted, ModelFormatter.Format(formatted, ModelFileKind.Storage));
    }

    [Fact]
    public void Anchors_are_refused()
    {
        var ex = Assert.Throws<ModelFormatException>(() => Other("a: &x 1\nb: *x\n"));
        Assert.Equal(1, ex.Line);
        Assert.Throws<ModelFormatException>(() => Other("a: [1, 2\n"));
    }

    // ---- every fixture and the backoffice sample ----

    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        var roots = new[] { TestPaths.Fixtures, Path.GetFullPath(Path.Combine(TestPaths.Schemas, "..", "samples", "backoffice")) };
        foreach (var root in roots)
            foreach (var file in Directory.GetFiles(root, "*.yaml", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                if (!file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && Readable(File.ReadAllText(file)))
                    data.Add(Path.GetRelativePath(Path.Combine(TestPaths.Schemas, ".."), file).Replace('\\', '/'));
        return data;
    }

    static bool Readable(string text)
    {
        var parsed = ModelYamlReader.Parse(text, "x");
        return parsed.Root != null && parsed.Diagnostics.Count == 0;
    }

    static ModelFileKind KindOf(string path) =>
        Path.GetFileName(path) == "app.yaml" || path.EndsWith(".app.yaml", StringComparison.Ordinal) ? ModelFileKind.Application
        : path.Contains("/infra/storage/") ? ModelFileKind.Storage
        : path.Contains("/infra/") ? ModelFileKind.Infrastructure : ModelFileKind.Ui;

    [Theory]
    [MemberData(nameof(Files))]
    public void Formatting_is_stable_keeps_comments_and_meaning(string path)
    {
        var text = File.ReadAllText(Path.Combine(TestPaths.Schemas, "..", path)).Replace("\r\n", "\n");
        var once = ModelFormatter.Format(text, KindOf(path));
        Assert.Equal(once, ModelFormatter.Format(once, KindOf(path)));
        Assert.Equal(Comments(text), Comments(once));
        // Without short fields the tree is the same, value for value and kind for kind.
        Assert.Equal(Tree(text), Tree(ModelFormatter.Format(text, KindOf(path) == ModelFileKind.Application ? ModelFileKind.Ui : KindOf(path))));
        Assert.True(Readable(once), once);
    }

    static List<string> Comments(string text) =>
        CommentScanner.Scan(text, text.Split('\n')).Select(c => c.Text).Order(StringComparer.Ordinal).ToList();

    static string Tree(string text)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(ModelYamlNode n)
        {
            switch (n.Kind)
            {
                case ModelYamlNodeKind.Scalar: sb.Append(n.ScalarKind).Append(':').Append(n.Value.Replace("\n", "\\n")).Append(';'); break;
                case ModelYamlNodeKind.Mapping:
                    sb.Append('{');
                    foreach (var (k, v) in n.Entries) { Walk(k); sb.Append('='); Walk(v); }
                    sb.Append('}');
                    break;
                default:
                    sb.Append('[');
                    foreach (var i in n.Items) Walk(i);
                    sb.Append(']');
                    break;
            }
        }
        Walk(ModelYamlReader.Parse(text, "x").Root!);
        return sb.ToString();
    }

    static string Value(string text, params object[] path)
    {
        var n = ModelYamlReader.Parse(text, "x").Root!;
        foreach (var step in path)
            n = step is int i ? n.Items[i] : n.Entries.Single(e => e.Key.Value == (string)step).Value;
        return n.Value;
    }

    // add-yaml-row-filters: the map form of rowFilter is accepted and formatted in the model style (where is a structural map).
    [Fact]
    public void A_YAML_row_filter_is_block_style_with_a_flow_staff_list_and_formats_stably()
    {
        var text = Lines(
            "entities:",
            "  Product:",
            "    fields:",
            "      status: { type: enum, values: [Draft, Active] }",
            "    rowFilter: { where: { status: Active }, staff: [CatalogueManager, Warehouse, Support, Admin] }");
        var formatted = Lines(
            "entities:",
            "  Product:",
            "    fields:",
            "      status: { type: enum, values: [Draft, Active] }",
            "    rowFilter:",
            "      where:",
            "        status: Active",
            "      staff: [CatalogueManager, Warehouse, Support, Admin]");
        Assert.Equal(formatted, App(text));
        Assert.Equal(formatted, App(formatted));
    }
}
