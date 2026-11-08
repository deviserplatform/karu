using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Role, permission and identity rules (add-commands-and-state-machines group 6, design D3/D4): one test per
/// access-control scenario, plus the identity rules. Each test edits a temporary copy of the cmd-lifecycle fixture
/// (pilot roles, permissions and dev users) or the cmd-several-sources fixture (no roles, an explicit delete).</summary>
public class AccessRuleTests
{
    const string AppFile = "features/catalogue/catalogue.app.yaml";
    const string OrdersFile = "features/orders/orders.app.yaml";
    const string IdentityFile = "infra/identity.yaml";
    const string PilotRoles = "Sales, Warehouse, Support, Manager, Finance, Admin";

    /// <summary>A temporary copy of a fixture; <see cref="Edit"/> replaces text in one of its files.</summary>
    sealed class TempModel : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-access-" + Guid.NewGuid().ToString("N"));

        public TempModel(string fixture)
        {
            var from = Path.Combine(TestPaths.Fixtures, fixture);
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(from, file);
                if (rel is "expected.txt") continue;
                var to = Path.Combine(Dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        }

        public string Text(string rel) => File.ReadAllText(Path.Combine(Dir, rel)).Replace("\r\n", "\n");

        public TempModel Edit(string rel, string oldText, string newText)
        {
            var text = Text(rel);
            Assert.Contains(oldText, text);
            File.WriteAllText(Path.Combine(Dir, rel), text.Replace(oldText, newText));
            return this;
        }

        public TempModel Write(string rel, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Dir, rel))!);
            File.WriteAllText(Path.Combine(Dir, rel), text);
            return this;
        }

        public TempModel Delete(string rel)
        {
            File.Delete(Path.Combine(Dir, rel));
            return this;
        }

        public LoadedModel Load() => ModelLoader.Load(Dir);

        public void Dispose()
        {
            try { Directory.Delete(Dir, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>1-based line and column of the <paramref name="occurrence"/>-th <paramref name="token"/>.</summary>
    static (int Line, int Col) At(string text, string token, int occurrence = 1)
    {
        var lines = text.Split('\n');
        var seen = 0;
        for (var i = 0; i < lines.Length; i++)
            for (var col = lines[i].IndexOf(token, StringComparison.Ordinal); col >= 0; col = lines[i].IndexOf(token, col + 1, StringComparison.Ordinal))
                if (++seen == occurrence) return (i + 1, col + 1);
        throw new ArgumentException($"'{token}' not found");
    }

    /// <summary>Asserts exactly one diagnostic, in <paramref name="file"/> at <paramref name="token"/>.</summary>
    static Diagnostic Single(TempModel m, Severity severity, string file, string token, string code, int occurrence = 1)
    {
        var loaded = m.Load();
        var d = Assert.Single(loaded.Diagnostics);
        Assert.Equal((severity, file, code), (d.Severity, d.File, d.Code));
        Assert.Equal(At(m.Text(file), token, occurrence), (d.Line, d.Col));
        return d;
    }

    /// <summary>cmd-several-sources with pilot roles, a dev user and permissions for every custom command.</summary>
    static TempModel OrdersWithRoles(string permissions)
    {
        var m = new TempModel("cmd-several-sources");
        m.Edit("app.yaml", "features: [orders]", "features: [orders]\nroles: [Sales, Manager, Admin]");
        m.Write(IdentityFile, "devIdentity:\n  users:\n    - { name: admin.dev, roles: [Admin] }\n");
        m.Write(OrdersFile, m.Text(OrdersFile) + "\npermissions:\n" + permissions);
        return m;
    }

    const string OrderPermissions = """
          Order:       { read: [Sales], create: [Sales], update: [Sales], delete: [Admin] }
          SubmitOrder: [Sales]
          CancelOrder: [Manager]

        """;

    [Fact]
    public void The_lifecycle_and_orders_fixtures_load_clean_with_roles()
    {
        using var lifecycle = new TempModel("cmd-lifecycle");
        Assert.Empty(lifecycle.Load().Diagnostics);
        using var orders = OrdersWithRoles(OrderPermissions);
        Assert.Empty(orders.Load().Diagnostics);
    }

    // ---- 6.1 permissions (access-control "Permission entries") ----

    [Fact]
    public void Undeclared_role()
    {
        using var m = new TempModel("cmd-lifecycle")
            .Edit(AppFile, "read: [Sales, Warehouse, Support, Manager]", "read: [Sales, Buyer]");
        var d = Single(m, Severity.Error, AppFile, "Buyer", Codes.UndeclaredRole);
        Assert.Equal($"role 'Buyer' in the read list of 'Product' is not declared in app.yaml. Declared roles: {PilotRoles}", d.Message);
    }

    [Fact]
    public void Undeclared_role_close_to_a_declared_one_gets_a_hint()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(AppFile, "PublishProduct:     [Manager]", "PublishProduct:     [Manger]");
        var d = Single(m, Severity.Error, AppFile, "Manger", Codes.UndeclaredRole);
        Assert.Equal($"role 'Manger' in the permissions of command 'PublishProduct' is not declared in app.yaml; did you mean 'Manager'? Declared roles: {PilotRoles}", d.Message);
    }

    [Fact]
    public void A_role_in_permissions_without_declared_roles_is_undeclared()
    {
        using var m = new TempModel("cmd-several-sources");
        m.Write(OrdersFile, m.Text(OrdersFile) + "\npermissions:\n  SubmitOrder: [Sales]\n");
        var d = Single(m, Severity.Error, OrdersFile, "Sales", Codes.UndeclaredRole);
        Assert.Contains("app.yaml declares no roles, so add 'roles: [Sales]' to app.yaml", d.Message);
    }

    [Fact]
    public void Entry_for_a_standard_command()
    {
        using var m = OrdersWithRoles(OrderPermissions + "  DeleteOrder: [Admin]\n");
        var d = Single(m, Severity.Error, OrdersFile, "DeleteOrder", Codes.PermissionTarget, occurrence: 2);
        Assert.Equal(
            "permissions entry 'DeleteOrder' names a kind: delete command, and the explicit delete command of 'Order' uses the delete entry of 'Order'; remove this entry and list the roles as Order: { delete: [...] }",
            d.Message);
    }

    [Fact]
    public void List_for_an_entity()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(AppFile,
            "Product:            { read: [Sales, Warehouse, Support, Manager], create: [Manager], update: [Manager], delete: [Admin] }",
            "Product:            [Manager]");
        var d = Single(m, Severity.Error, AppFile, "Product:            [", Codes.PermissionTarget);
        Assert.Contains("'Product' is an entity, and an entity takes { read, create, update, delete } role lists", d.Message);
    }

    [Fact]
    public void Block_for_a_command()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(AppFile, "PublishProduct:     [Manager]", "PublishProduct:     { update: [Manager] }");
        var d = Single(m, Severity.Error, AppFile, "PublishProduct:     {", Codes.PermissionTarget);
        Assert.Contains("'PublishProduct' is a command, and a command takes a role list, e.g. PublishProduct: [Sales]", d.Message);
    }

    [Fact]
    public void Entry_for_an_unknown_element_gets_a_did_you_mean()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(AppFile, "  Brand:              {", "  Brnd:               {");
        var d = Single(m, Severity.Error, AppFile, "Brnd", Codes.PermissionTarget);
        Assert.Equal("permissions entry 'Brnd' names no entity or command of feature 'Catalogue'; did you mean 'Brand'?", d.Message);
    }

    [Fact]
    public void Entry_for_a_query_is_refused()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(AppFile, "  DiscontinueProduct: [Manager]", "  DiscontinueProduct: [Manager]\n  AllProducts: [Manager]");
        var d = Single(m, Severity.Error, AppFile, "AllProducts: [", Codes.PermissionTarget);
        Assert.Contains("names a query", d.Message);
    }

    [Fact]
    public void Command_nobody_may_run()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(AppFile, "  PublishProduct:     [Manager]\n", "");
        var loaded = m.Load();
        Assert.False(loaded.HasErrors);
        var d = Single(m, Severity.Warning, AppFile, "PublishProduct", Codes.CommandWithoutRoles);
        Assert.Equal("no role may run command 'PublishProduct': app.yaml declares roles and permissions has no entry 'PublishProduct'; add PublishProduct: [<roles>] under permissions", d.Message);
        var built = MetamodelBuilder.Build(m.Dir);
        Assert.Empty(built.Model!.FindCommand("catalogue", "PublishProduct")!.Roles);
    }

    [Fact]
    public void Commands_need_no_entry_while_access_checks_are_off()
    {
        using var m = new TempModel("cmd-several-sources");
        Assert.Empty(m.Load().Diagnostics);
    }

    [Fact]
    public void A_kind_command_needs_no_entry()
    {
        using var m = OrdersWithRoles(OrderPermissions);
        Assert.DoesNotContain(m.Load().Diagnostics, d => d.Code == Codes.CommandWithoutRoles);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Exact_sole_System_permission_is_distinct_from_roles_even_without_access_checks(bool withRoles)
    {
        using var m = new TempModel("cmd-lifecycle")
            .Edit(AppFile, "PublishProduct:     [Manager]", "PublishProduct:     [System]");
        if (!withRoles)
        {
            m.Edit("app.yaml", $"roles: [{PilotRoles}]", "roles: []");
            m.Delete(IdentityFile);
            // Keep this case focused on the reserved token, not ordinary undeclared roles.
            m.Write(AppFile, m.Text(AppFile)[..m.Text(AppFile).IndexOf("permissions:", StringComparison.Ordinal)]
                + "permissions:\n  PublishProduct: [System]\n");
        }
        var built = MetamodelBuilder.Build(m.Dir);
        Assert.Empty(built.Diagnostics);
        var command = built.Model!.FindCommand("catalogue", "PublishProduct")!;
        Assert.True(command.SystemOnly);
        Assert.Empty(command.Roles);
        Assert.DoesNotContain("System", built.Model.Roles);
    }

    // KARU813 is reserved for invalid uses of the platform-only System permission, not undeclared user roles.
    [Theory]
    [InlineData("[System, Manager]")]
    [InlineData("[Manager, System]")]
    [InlineData("[System, System]")]
    public void System_must_be_the_exact_sole_custom_command_permission(string list)
    {
        using var m = new TempModel("cmd-lifecycle")
            .Edit(AppFile, "PublishProduct:     [Manager]", "PublishProduct:     " + list);
        var errors = m.Load().Diagnostics;
        Assert.NotEmpty(errors);
        Assert.All(errors, d => { Assert.Equal("KARU813", d.Code); Assert.Contains("System", d.Message); });
        Assert.Equal(At(m.Text(AppFile), "System"), (errors[0].Line, errors[0].Col));
        Assert.Null(MetamodelBuilder.Build(m.Dir).Model);
    }

    [Theory]
    [InlineData("read")]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("delete")]
    public void System_is_not_an_entity_CRUD_role(string action)
    {
        using var m = new TempModel("cmd-several-sources");
        m.Write(OrdersFile, m.Text(OrdersFile) + $"\npermissions:\n  Order: {{ {action}: [System] }}\n");
        var d = Single(m, Severity.Error, OrdersFile, "System", "KARU813");
        Assert.Contains("sole permission", d.Message);
    }

    [Fact]
    public void System_cannot_be_declared_as_an_application_role()
    {
        using var m = new TempModel("cmd-lifecycle")
            .Edit("app.yaml", $"roles: [{PilotRoles}]", $"roles: [{PilotRoles}, System]");
        var d = Single(m, Severity.Error, "app.yaml", "System", "KARU813");
        Assert.Contains("application role", d.Message);
    }

    [Fact]
    public void System_cannot_be_granted_to_a_dev_user()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(IdentityFile, "roles: [Finance]", "roles: [System]");
        var d = Single(m, Severity.Error, IdentityFile, "System", "KARU813");
        Assert.Contains("dev user", d.Message);
    }

    [Fact]
    public void System_does_not_legalize_standard_command_permissions()
    {
        using var m = OrdersWithRoles(OrderPermissions + "  DeleteOrder: [System]\n");
        var d = Single(m, Severity.Error, OrdersFile, "DeleteOrder", Codes.PermissionTarget, occurrence: 2);
        Assert.Contains("kind: delete", d.Message);
    }

    // ---- 6.2 identity ----

    [Fact]
    public void Roles_without_identity()
    {
        using var m = new TempModel("cmd-lifecycle").Delete(IdentityFile);
        var d = Assert.Single(m.Load().Diagnostics);
        Assert.Equal((Severity.Error, IdentityFile, Codes.IdentityMissing, 1, 1), (d.Severity, d.File, d.Code, d.Line, d.Col));
        Assert.StartsWith("app.yaml declares roles, so the model needs infra/identity.yaml", d.Message);
    }

    [Fact]
    public void A_model_without_roles_needs_no_identity()
    {
        using var m = new TempModel("cmd-several-sources");
        Assert.False(File.Exists(Path.Combine(m.Dir, IdentityFile)));
        Assert.Empty(m.Load().Diagnostics);
    }

    [Fact]
    public void Undeclared_dev_user_role()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(IdentityFile, "roles: [Finance]", "roles: [Finance, Buyer]");
        var d = Single(m, Severity.Error, IdentityFile, "Buyer", Codes.UndeclaredRole);
        Assert.Equal($"role 'Buyer' in dev user 'finance.dev' is not declared in app.yaml. Declared roles: {PilotRoles}", d.Message);
    }

    [Fact]
    public void Duplicate_dev_user_name()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(IdentityFile, "name: finance.dev", "name: sales.dev");
        var d = Single(m, Severity.Error, IdentityFile, "sales.dev", Codes.DuplicateDevUser, occurrence: 2);
        Assert.Equal("dev user 'sales.dev' is declared twice in infra/identity.yaml; dev user names must be unique, so rename or remove one", d.Message);
    }

    [Fact]
    public void An_identity_file_with_schema_errors_gets_no_identity_rules()
    {
        using var m = new TempModel("cmd-lifecycle").Edit(IdentityFile, "roles: [Finance] }", "roles: [Buyer], password: x }");
        var d = Assert.Single(m.Load().Diagnostics);
        Assert.Equal(Codes.UnknownKey, d.Code);
    }
}
