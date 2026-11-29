using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>State machine and command rules (add-commands-and-state-machines group 5, design D3): one test per
/// commands and model-loading scenario. Each test writes a temporary model with its own catalogue.app.yaml.</summary>
public class CommandRuleTests
{
    const string AppFile = "features/catalogue/catalogue.app.yaml";
    const string UiFile = "features/catalogue/catalogue.ui.yaml";

    /// <summary>A temporary model folder: app.yaml (optionally with roles), the catalogue feature and a SQLite data
    /// source, plus optional other files (relative path to text).</summary>
    sealed class TempModel : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-cmd-rules-" + Guid.NewGuid().ToString("N"));

        public TempModel(string feature, string app, string? roles, params (string Path, string Text)[] files)
        {
            Write("app.yaml", $"schemaVersion: 1\nname: shop\nfeatures: [{feature}]\n" + (roles != null ? $"roles: [{roles}]\n" : ""));
            Write("infra/datasources.yaml", "default: { dialect: sqlite, file: data/app.db }\n");
            Write($"features/{feature}/{feature}.app.yaml", app);
            foreach (var (rel, text) in files) Write(rel, text);
        }

        void Write(string rel, string text)
        {
            var to = Path.Combine(Dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllText(to, text);
        }

        public LoadedModel Load() => ModelLoader.Load(Dir);

        public void Dispose()
        {
            try { Directory.Delete(Dir, recursive: true); } catch (IOException) { }
        }
    }

    static IReadOnlyList<Diagnostic> Diagnostics(string app, string? roles = null, params (string, string)[] files)
    {
        using var m = new TempModel("catalogue", app, roles, files);
        return m.Load().Diagnostics;
    }

    /// <summary>1-based line and column of the <paramref name="occurrence"/>-th <paramref name="token"/> in the text.</summary>
    static (int Line, int Col) At(string text, string token, int occurrence = 1)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var seen = 0;
        for (var i = 0; i < lines.Length; i++)
            for (var col = lines[i].IndexOf(token, StringComparison.Ordinal); col >= 0; col = lines[i].IndexOf(token, col + 1, StringComparison.Ordinal))
                if (++seen == occurrence) return (i + 1, col + 1);
        throw new ArgumentException($"'{token}' not found");
    }

    /// <summary>Asserts exactly one diagnostic, an error in the application file at <paramref name="token"/> with the
    /// code and message text.</summary>
    static Diagnostic SingleError(string app, string token, string code, string text, int occurrence = 1, string? roles = null)
    {
        var d = Assert.Single(Diagnostics(app, roles));
        Assert.Equal((Severity.Error, AppFile, code), (d.Severity, d.File, d.Code));
        Assert.Equal(At(app, token, occurrence), (d.Line, d.Col));
        Assert.Contains(text, d.Message);
        return d;
    }

    const string Entities = """
        entities:
          Product:
            fields:
              name:           { type: string, required: true, max: 200 }
              price:          { type: decimal, required: true, min: 0, precision: 12, scale: 2 }
              decisionReason: { type: string, max: 200 }
              decidedAt:      { type: datetime }
              decidedBy:      { type: string, max: 100 }
              brand:          { ref: Brand }
              status:         { type: enum, required: true, values: [Draft, Active, Discontinued], default: Draft }
          Brand:
            fields:
              name: { type: string, required: true, max: 100 }

        """;

    const string Machine = """
        stateMachines:
          Product.status:
            Draft:  [Active]
            Active: [Discontinued]

        """;

    const string Lifecycle = Entities + Machine + """
        commands:
          PublishProduct:
            on: Product
            transition: { from: Draft, to: Active }
          DiscontinueProduct:
            on: Product
            transition: { from: Active, to: Discontinued }

        """;

    /// <summary>The Product lifecycle plus more commands (indented as entries of <c>commands</c>).</summary>
    static string With(string commands) => Lifecycle + commands;

    [Fact]
    public void Product_lifecycle_loads() => Assert.Empty(Diagnostics(Lifecycle));

    // ---- 5.1 state machines and defaults ----

    [Fact]
    public void Unknown_state()
    {
        var app = Entities + "stateMachines:\n  Product.status:\n    Draft: [Live]\n";
        var d = SingleError(app, "Live", Codes.StateValue, "'Live' is not a value of 'Product.status'");
        Assert.Contains("Draft, Active, Discontinued", d.Message);
    }

    [Fact]
    public void State_field_without_default()
    {
        var app = Lifecycle.Replace(", default: Draft", "");
        SingleError(app, "Product.status:", Codes.StateDefault, "a state field needs a 'default'");
    }

    [Fact]
    public void Not_an_enum_field()
    {
        var app = Entities + "stateMachines:\n  Product.name:\n    Draft: [Active]\n";
        SingleError(app, "Product.name:", Codes.StateMachineTarget, "a state machine needs an enum field");
    }

    [Fact]
    public void State_machine_on_an_unknown_field()
    {
        var app = Entities + "stateMachines:\n  Product.stauts:\n    Draft: [Active]\n";
        SingleError(app, "Product.stauts:", Codes.StateMachineTarget, "did you mean 'Product.status'?");
    }

    [Fact]
    public void Enum_default() =>
        Assert.Empty(Diagnostics("entities:\n  Product:\n    fields:\n      status: { type: enum, values: [Draft, Active], default: Draft }\n"));

    [Fact]
    public void Default_not_a_value()
    {
        var app = "entities:\n  Product:\n    fields:\n      status: { type: enum, values: [Draft, Active], default: Live }\n";
        var d = SingleError(app, "Live", Codes.DefaultValue, "is not one of its values: Draft, Active");
        Assert.Contains("'Live'", d.Message);
    }

    [Fact]
    public void Default_on_another_type()
    {
        var app = "entities:\n  Product:\n    fields:\n      warrantyMonths: { type: int, default: \"12\" }\n";
        SingleError(app, "default", Codes.DefaultValue, "'default' applies to enum fields only for now");
    }

    [Fact]
    public void Default_on_another_type_with_a_number_also_reports_the_schema_type()
    {
        // The schema declares default as text, so the verbatim scenario value 12 is also a KARU203 at the value.
        var app = "entities:\n  Product:\n    fields:\n      warrantyMonths: { type: int, default: 12 }\n";
        var diags = Diagnostics(app);
        var rule = Assert.Single(diags, d => d.Code == Codes.DefaultValue);
        Assert.Equal(At(app, "default"), (rule.Line, rule.Col));
        Assert.Contains("applies to enum fields only for now", rule.Message);
        Assert.All(diags.Where(d => d != rule), d => Assert.Equal(Codes.WrongType, d.Code));
    }

    [Fact]
    public void Default_on_a_reference() =>
        SingleError("entities:\n  Product:\n    fields:\n      brand: { ref: Brand, default: Acme }\n  Brand:\n    fields:\n      name: { type: string }\n",
            "default", Codes.DefaultValue, "applies to enum fields only");

    // ---- 5.2 commands ----

    [Fact]
    public void Unknown_entity()
    {
        var app = Lifecycle.Replace("PublishProduct:\n    on: Product", "PublishProduct:\n    on: Prodct");
        SingleError(app, "Prodct", Codes.ReferenceUnresolved, "did you mean 'Product'?");
    }

    [Fact]
    public void Command_on_a_query()
    {
        var app = Lifecycle.Replace("stateMachines:", "queries:\n  AllProducts: { from: Product, select: [name] }\n\nstateMachines:")
            + "  Touch:\n    on: AllProducts\n    sets: { decidedAt: $now }\n";
        SingleError(app, "AllProducts", Codes.ReferenceNotEntity, "'AllProducts' is a query", occurrence: 2);
    }

    [Fact]
    public void Command_that_does_nothing()
    {
        var app = With("  Touch:\n    on: Product\n");
        SingleError(app, "Touch", Codes.CommandShape, "a command declares 'transition', 'sets', 'handler', 'collection' or 'kind'");
    }

    [Fact]
    public void Command_named_like_an_entity()
    {
        var app = With("  Product:\n    on: Product\n    sets: { decidedAt: $now }\n");
        var d = SingleError(app, "Product:", Codes.DuplicateElementName, "'Product' is already an entity in this feature", occurrence: 4);
        Assert.Contains("rename the command", d.Message);
    }

    [Fact]
    public void Command_name_casing()
    {
        var app = With("  touchProduct:\n    on: Product\n    sets: { decidedAt: $now }\n");
        SingleError(app, "touchProduct", Codes.NameCasing, "command name 'touchProduct' must be PascalCase, e.g. TouchProduct");
    }

    [Fact]
    public void Page_named_like_a_command()
    {
        const string ui = "pages:\n  PublishProduct:\n    template: detail\n    form: { entity: Product }\n";
        var d = Assert.Single(Diagnostics(Lifecycle, null, (UiFile, ui)));
        Assert.Equal((Severity.Error, UiFile, Codes.DuplicateElementName, 2, 3), (d.Severity, d.File, d.Code, d.Line, d.Col));
        Assert.StartsWith("'PublishProduct' is already a command in this feature", d.Message);
    }

    [Fact]
    public void Move_not_allowed()
    {
        var app = With("  ReviveProduct:\n    on: Product\n    transition: { from: Discontinued, to: Active }\n");
        SingleError(app, "transition", Codes.MoveNotAllowed, "Discontinued → Active is not an allowed move of 'Product.status'", occurrence: 3);
    }

    [Fact]
    public void Move_without_a_command()
    {
        var app = Entities + Machine + "commands:\n  PublishProduct:\n    on: Product\n    transition: { from: Draft, to: Active }\n";
        SingleError(app, "Discontinued", Codes.MoveWithoutCommand, "no command makes the move Active → Discontinued", occurrence: 2);
    }

    [Fact]
    public void Transition_state_not_a_value()
    {
        var app = With("  ReviveProduct:\n    on: Product\n    transition: { from: Retired, to: Active }\n");
        SingleError(app, "Retired", Codes.StateValue, "'Retired' is not a value of 'Product.status'");
    }

    [Fact]
    public void Transition_without_a_state_machine()
    {
        var app = With("  RenameBrand:\n    on: Brand\n    transition: { from: Draft, to: Active }\n");
        SingleError(app, "transition", Codes.TransitionTarget, "'Brand' has no state machine", occurrence: 3);
    }

    [Fact]
    public void Field_without_a_state_machine()
    {
        var app = With("  Rename:\n    on: Product\n    field: name\n    transition: { from: Draft, to: Active }\n");
        var d = Assert.Single(Diagnostics(app));
        var (line, col) = At(app, "field: name");
        Assert.Equal((Codes.TransitionTarget, line, col + "field: ".Length), (d.Code, d.Line, d.Col));
        Assert.Contains("'Product' has no state machine on it", d.Message);
    }

    [Fact]
    public void Several_state_machines_need_a_field()
    {
        var app = Entities.Replace("      status:", "      stock:          { type: enum, values: [InStock, Out], default: InStock }\n      status:")
            + Machine + "  Product.stock:\n    InStock: [Out]\n\ncommands:\n  PublishProduct:\n    on: Product\n    transition: { from: Draft, to: Active }\n";
        SingleError(app, "transition", Codes.TransitionTarget, "'Product' has several state machines (status, stock); add field: <name>");
    }

    [Fact]
    public void Field_picks_one_of_several_state_machines()
    {
        var app = Entities.Replace("      status:", "      stock:          { type: enum, values: [InStock, Out], default: InStock }\n      status:")
            + Machine + "  Product.stock:\n    InStock: [Out]\n\ncommands:\n"
            + "  PublishProduct:\n    on: Product\n    field: status\n    transition: { from: Draft, to: Active }\n"
            + "  DiscontinueProduct:\n    on: Product\n    field: status\n    transition: { from: Active, to: Discontinued }\n"
            + "  SellOut:\n    on: Product\n    field: stock\n    transition: { from: InStock, to: Out }\n";
        Assert.Empty(Diagnostics(app));
    }

    [Fact]
    public void Several_sources() =>
        Assert.Empty(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "cmd-several-sources")).Diagnostics);

    [Fact]
    public void Several_sources_cover_every_move()
    {
        // Without CancelOrder, both moves to Cancelled lack a command.
        var app = File.ReadAllText(Path.Combine(TestPaths.Fixtures, "cmd-several-sources", "features", "orders", "orders.app.yaml"));
        var cut = app[..app.IndexOf("  CancelOrder:", StringComparison.Ordinal)] + app[app.IndexOf("  DeleteOrder:", StringComparison.Ordinal)..];
        using var m = new TempModel("orders", cut, null);
        var diags = m.Load().Diagnostics;
        Assert.Equal(2, diags.Count);
        Assert.All(diags, d => Assert.Equal(Codes.MoveWithoutCommand, d.Code));
        Assert.Contains(diags, d => d.Message.Contains("Draft → Cancelled"));
        Assert.Contains(diags, d => d.Message.Contains("Submitted → Cancelled"));
    }

    const string Decide = "  DecideProduct:\n    on: Product\n    input: { reason: { type: string, required: true, max: 200 } }\n";

    [Fact]
    public void Valid_sets() =>
        Assert.Empty(Diagnostics(With(Decide + "    sets: { decisionReason: $input.reason, decidedAt: $now }\n")));

    [Fact]
    public void Unknown_token()
    {
        // The sets pattern of the schema (design D2) rejects $today before the rules run.
        var app = With("  DecideProduct:\n    on: Product\n    sets: { decidedAt: $today }\n");
        var d = SingleError(app, "$today", Codes.BadPattern, "'$today' does not match the required pattern");
        Assert.Contains("now|user|input", d.Message);
    }

    [Fact]
    public void Undeclared_input()
    {
        var app = With(Decide + "    sets: { decisionReason: $input.reson }\n");
        SingleError(app, "$input.reson", Codes.SetsValue, "declares no input 'reson'; did you mean 'reason'?");
    }

    [Fact]
    public void Input_without_any_inputs()
    {
        var app = With("  DecideProduct:\n    on: Product\n    sets: { decisionReason: $input.reason }\n");
        SingleError(app, "$input.reason", Codes.SetsValue, "declares no input 'reason'; declare it under input");
    }

    [Fact]
    public void Setting_the_state_field()
    {
        var app = With("  SetStatus:\n    on: Product\n    input: { status: { type: enum, values: [Draft, Active, Discontinued] } }\n    sets: { status: $input.status }\n");
        SingleError(app, "status: $input", Codes.SetsTarget, "a state field changes only through 'transition'");
    }

    [Fact]
    public void Setting_an_undeclared_field()
    {
        var app = With("  DecideProduct:\n    on: Product\n    sets: { decidedOn: $now }\n");
        SingleError(app, "decidedOn", Codes.SetsTarget, "has no declared field 'decidedOn'; did you mean 'decidedAt'?");
    }

    [Fact]
    public void Type_mismatch()
    {
        var app = With("  Reprice:\n    on: Product\n    sets: { price: $now }\n");
        SingleError(app, "$now", Codes.SetsValue, "$now sets date or datetime fields only");
    }

    [Theory]
    [InlineData("{ type: int }", "decisionReason", "the input is an int and the field is a string")]
    [InlineData("{ type: string }", "decisionReason", "the field allows at most 200 characters and the input has no max")]
    [InlineData("{ type: string, max: 300 }", "decisionReason", "the input allows 300 characters and the field at most 200")]
    [InlineData("{ type: decimal, precision: 14, scale: 2 }", "price", "the input has precision 14 and scale 2")]
    [InlineData("{ type: decimal, precision: 12, scale: 3 }", "price", "do not fit the field's precision 12 and scale 2")]
    [InlineData("{ type: enum, values: [Draft, Retired] }", "status2", "the input allows Retired, which the field does not")]
    [InlineData("{ ref: Product }", "brand", "the input refers to Catalogue.Product and the field to Catalogue.Brand")]
    public void Input_type_mismatch(string input, string target, string text)
    {
        var app = With($"  Change:\n    on: Product\n    input: {{ x: {input} }}\n    sets: {{ {target}: $input.x }}\n")
            .Replace("      status:", "      status2:        { type: enum, values: [Draft, Active] }\n      status:");
        SingleError(app, "$input.x", Codes.SetsValue, text);
    }

    [Theory]
    [InlineData("{ type: string, max: 150 }", "decisionReason")]
    [InlineData("{ type: decimal, precision: 10, scale: 1 }", "price")]
    [InlineData("{ type: enum, values: [Draft] }", "status2")]
    [InlineData("{ ref: Brand }", "brand")]
    [InlineData("{ type: string }", "name2")]
    public void Input_types_that_fit(string input, string target)
    {
        var app = With($"  Change:\n    on: Product\n    input: {{ x: {input} }}\n    sets: {{ {target}: $input.x }}\n")
            .Replace("      status:", "      status2:        { type: enum, values: [Draft, Active] }\n      name2:          { type: string }\n      status:");
        Assert.Empty(Diagnostics(app));
    }

    [Fact]
    public void Input_fields_use_the_field_rules()
    {
        var app = With("  Decide:\n    on: Product\n    input: { reason: { type: int, scale: 2 } }\n    sets: { decidedAt: $now }\n");
        SingleError(app, "scale: 2 } }", Codes.DecimalOnly, "'scale' applies to decimal fields only");
    }

    [Fact]
    public void Input_reference_is_resolved()
    {
        var app = With("  Decide:\n    on: Product\n    input: { other: { ref: Brnd } }\n    sets: { decidedAt: $now }\n");
        SingleError(app, "Brnd", Codes.ReferenceUnresolved, "did you mean 'Brand'?");
    }

    [Fact]
    public void User_without_roles()
    {
        var app = With("  Decide:\n    on: Product\n    sets: { decidedBy: $user }\n");
        SingleError(app, "$user", Codes.SetsValue, "app.yaml declares no roles");
    }

    const string Identity = "devIdentity:\n  users:\n    - { name: manager.dev, roles: [Manager] }\n";
    const string Permissions = "\npermissions:\n  PublishProduct: [Manager]\n  DiscontinueProduct: [Manager]\n  Decide: [Manager]\n";

    [Fact]
    public void User_with_roles()
    {
        var app = With("  Decide:\n    on: Product\n    sets: { decidedBy: $user }\n") + Permissions;
        var errors = Diagnostics(app, "Manager", ("infra/identity.yaml", Identity)).Where(d => d.Severity == Severity.Error);
        Assert.Empty(errors);
    }

    [Fact]
    public void User_sets_string_fields_only()
    {
        var app = With("  Decide:\n    on: Product\n    sets: { decidedAt: $user }\n") + Permissions;
        var errors = Diagnostics(app, "Manager", ("infra/identity.yaml", Identity)).Where(d => d.Severity == Severity.Error).ToList();
        var d = Assert.Single(errors);
        Assert.Equal((Codes.SetsValue, At(app, "$user")), (d.Code, (d.Line, d.Col)));
        Assert.Contains("$user sets string fields only", d.Message);
    }

    [Fact]
    public void Delete_only_for_drafts() =>
        Assert.Empty(Diagnostics(With("  DeleteProduct:\n    on: Product\n    kind: delete\n    availableWhen: { status: Draft }\n")));

    [Fact]
    public void Transition_on_a_kind_command()
    {
        var app = With("  EditProduct:\n    on: Product\n    kind: update\n    transition: { from: Draft, to: Active }\n");
        SingleError(app, "transition", Codes.CommandShape, "a standard command cannot change state", occurrence: 3);
    }

    [Fact]
    public void Sets_on_a_kind_command()
    {
        var app = With("  EditProduct:\n    on: Product\n    kind: update\n    sets: { decidedAt: $now }\n");
        SingleError(app, "sets", Codes.CommandShape, "declares no 'sets'");
    }

    [Fact]
    public void Available_when_on_kind_create()
    {
        var app = With("  CreateProduct:\n    on: Product\n    kind: create\n    availableWhen: { status: Draft }\n");
        SingleError(app, "availableWhen", Codes.CommandShape, "kind: create");
    }

    [Fact]
    public void Two_delete_commands()
    {
        var app = With("  DeleteProduct:\n    on: Product\n    kind: delete\n  RemoveProduct:\n    on: Product\n    kind: delete\n");
        SingleError(app, "RemoveProduct", Codes.CommandShape, "'Product' already has the delete command 'DeleteProduct'");
    }

    [Fact]
    public void Field_without_a_transition()
    {
        var app = With("  Decide:\n    on: Product\n    field: status\n    sets: { decidedAt: $now }\n");
        SingleError(app, "field: status", Codes.CommandShape, "has no 'transition'");
    }

    [Fact]
    public void Misspelt_path()
    {
        var app = Lifecycle.Replace("      status:         { type: enum, required: true, values: [Draft, Active, Discontinued], default: Draft }\n",
            "      status:         { type: enum, required: true, values: [Draft, Active, Discontinued], default: Draft }\n    readonlyWhen: { stauts: Discontinued }\n");
        SingleError(app, "stauts", Codes.QueryPathUnresolved, "did you mean 'status'?");
    }

    [Fact]
    public void Value_of_the_wrong_type()
    {
        var app = Lifecycle.Replace("transition: { from: Draft, to: Active }", "transition: { from: Draft, to: Active }\n    availableWhen: { status: Live }");
        var d = SingleError(app, "Live", Codes.ConditionValue, "Draft, Active, Discontinued");
        Assert.StartsWith("command 'PublishProduct' availableWhen", d.Message);
    }

    [Fact]
    public void Condition_path_through_a_reference()
    {
        var app = Lifecycle.Replace("transition: { from: Draft, to: Active }", "transition: { from: Draft, to: Active }\n    availableWhen: { brand.nme: Acme }");
        SingleError(app, "brand.nme", Codes.QueryPathUnresolved, "did you mean 'name'?");
    }

    [Fact]
    public void Param_in_a_condition()
    {
        var app = Lifecycle.Replace("transition: { from: Draft, to: Active }", "transition: { from: Draft, to: Active }\n    availableWhen: { name: { param: n } }");
        var d = SingleError(app, "param", Codes.QueryParamNotSupported, "conditions take no parameters");
        Assert.DoesNotContain("query parameters", d.Message);
    }

    // ---- 5.3 no cascade from schema errors ----

    [Fact]
    public void Misspelt_command_key_reports_only_its_schema_error()
    {
        var app = Lifecycle.Replace("    transition: { from: Draft, to: Active }", "    transtion: { from: Draft, to: Active }");
        SingleError(app, "transtion", Codes.UnknownKey, "unknown key 'transtion'");
    }

    [Fact]
    public void Temp_models_are_removed()
    {
        string dir;
        using (var m = new TempModel("catalogue", Lifecycle, null)) dir = m.Dir;
        Assert.False(Directory.Exists(dir));
    }
}
