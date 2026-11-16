using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Task 5.2 (add-sql-queries design D8, access-control): the permission entry of a sql query (KARU823, KARU810,
/// KARU811).</summary>
public class SqlPermissionRuleTests
{
    const string App = ExtFixture.App;

    [Fact]
    public void A_role_list_entry_is_accepted_and_is_the_queries_roles()
    {
        Assert.Empty(ExtFixture.Load("sql-query-report"));
        var model = ExtFixture.Build("sql-query-report");
        Assert.Equal(["Manager"], model.FindSqlQuery("catalogue", "BrandSummary")!.Roles);
        Assert.Equal(["Manager", "Sales"], model.FindSqlQuery("catalogue", "BrandCount")!.Roles);
    }

    [Fact]
    public void A_block_entry_for_a_sql_query_is_KARU810() =>
        ExtFixture.Single("sql-query-permission-block", App, 19, 3, Codes.PermissionTarget,
            "permissions entry 'BrandSummary' is a { read, create, update, delete } block, but 'BrandSummary' is a sql query, and a sql query takes a role list, e.g. BrandSummary: [Manager]");

    [Fact]
    public void An_entry_for_a_YAML_query_keeps_todays_text() =>
        ExtFixture.Single("sql-query-permission-yaml-query", App, 23, 3, Codes.PermissionTarget,
            "permissions entry 'AllProducts' names a query; permissions name entities and commands, and a query is read with the read list of its source entity");

    [Fact]
    public void Missing_entry_is_KARU823_at_the_query() =>
        ExtFixture.Single("sql-query-permission-missing", App, 11, 3, Codes.SqlPermission,
            "sql query 'BrandSummary' has no permissions entry; a sql query needs an explicit entry such as BrandSummary: [Manager]");

    [Fact]
    public void An_entry_that_lists_no_role_is_KARU823_at_the_query() =>
        ExtFixture.Single("sql-query-permission-empty", App, 11, 3, Codes.SqlPermission,
            "sql query 'BrandSummary' has a permissions entry that lists no role; list the roles that may run it, e.g. BrandSummary: [Manager]");

    [Fact]
    public void A_model_without_roles_cannot_declare_a_sql_query() =>
        ExtFixture.Single("sql-query-no-roles", App, 11, 3, Codes.SqlPermission,
            "sql query 'BrandSummary' cannot be declared: sql queries need declared roles and a permission entry; add roles to app.yaml and BrandSummary: [<Role>] under permissions");

    [Fact]
    public void System_on_a_sql_query_is_KARU823_at_System_and_not_the_generic_code() =>
        ExtFixture.Single("sql-query-permission-system", App, 19, 18, Codes.SqlPermission,
            "System runs no sql queries; list the declared roles that may run 'BrandSummary', e.g. BrandSummary: [Manager]");

    [Fact]
    public void An_undeclared_role_is_KARU811_at_the_role() =>
        ExtFixture.Single("sql-query-permission-undeclared-role", App, 19, 27, Codes.UndeclaredRole,
            "role 'Buyer' in the permissions of sql query 'BrandSummary' is not declared in app.yaml. Declared roles: Manager, Sales");
}
