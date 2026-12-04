using System.Net;
using Karu.Data.Migrations;
using Karu.Data.Providers;
using Karu.Model;
using Microsoft.AspNetCore.Hosting;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over fixtures/readonly-entities: mapped read-only Employee and delete-disabled Customer, with roles.
/// The tables are plain SQL in the SQLite database; the 405 paths answer before any SQL.</summary>
public sealed class ReadOnlyEntityRuntimeFactory : RuntimeFactory
{
    public ReadOnlyEntityRuntimeFactory() : base(null, "readonly-entities", Prepare) { }

    /// <summary>The tables are plain SQL, delivered as the one migration script (the snapshot is the model's own, so the
    /// startup migration check passes today and after group 11 makes it mapped-aware).</summary>
    private static void Prepare(string folder)
    {
        var build = MetamodelBuilder.Build(folder, DataSources.Known);
        Assert.False(build.HasErrors, string.Join(Environment.NewLine, build.Diagnostics));
        var migrations = Path.Combine(folder, "migrations");
        Directory.CreateDirectory(Path.Combine(migrations, "sqlite"));
        File.WriteAllText(Path.Combine(migrations, "sqlite", "0001_legacy_tables.sql"), """
            -- Plain SQL of the legacy tables (add-storage-mapping 8.1).

            CREATE TABLE Customers (CustomerID integer PRIMARY KEY AUTOINCREMENT, CompanyName text NOT NULL);
            CREATE TABLE employees (employee_id integer PRIMARY KEY, last_name text NOT NULL);
            INSERT INTO Customers (CustomerID, CompanyName) VALUES (4, 'Acme');
            INSERT INTO employees (employee_id, last_name) VALUES (2, 'Smith');

            """);
        ScriptWriter.WriteSnapshot(Path.Combine(migrations, ModelSnapshot.FileName), ModelSnapshot.From(build.Model!.Entities));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Development");
}

/// <summary>Add-storage-mapping 8.1 (data-api "Read-only entities refuse writes", "Disabled deletes refused"; design D1
/// items 6 and 14).</summary>
public class ReadOnlyEntityApiTests(ReadOnlyEntityRuntimeFactory factory) : IClassFixture<ReadOnlyEntityRuntimeFactory>
{
    private const string Clerk = "clerk.dev", Guest = "guest.dev";
    private readonly CommandsApi _api = CommandsApi.For(factory);

    private static string Count(string folder, string sql)
    {
        using var c = new Karu.Data.Sqlite.SqliteProvider(TestSupport.DatabaseOf(folder)).Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    [Fact]
    public async Task Create_a_read_only_employee()
    {
        var r = await _api.Send(HttpMethod.Post, "/api/data/sales/Employee", Clerk, new { lastName = "New" });
        Assert.Equal("Employee is read-only.", r.Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
        Assert.Equal("1", Count(factory.ModelFolder, "SELECT count(*) FROM employees"));
    }

    [Fact]
    public async Task Put_and_delete_of_a_read_only_employee_are_405()
    {
        var put = await _api.Send(HttpMethod.Put, "/api/data/sales/Employee/2", Clerk, new { lastName = "Changed" });
        Assert.Equal("Employee is read-only.", put.Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
        var del = await _api.Send(HttpMethod.Delete, "/api/data/sales/Employee/2", Clerk);
        Assert.Equal("Employee is read-only.", del.Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
        Assert.Equal("Smith", Count(factory.ModelFolder, "SELECT last_name FROM employees WHERE employee_id = 2"));
    }

    [Fact]
    public async Task Delete_a_customer()
    {
        var r = await _api.Send(HttpMethod.Delete, "/api/data/sales/Customer/4", Clerk);
        Assert.Equal("Customer cannot be deleted.", r.Error(HttpStatusCode.MethodNotAllowed, "deleteDisabled"));
        Assert.Equal("Acme", Count(factory.ModelFolder, "SELECT CompanyName FROM Customers WHERE CustomerID = 4"));
    }

    [Fact]
    public async Task Update_of_a_customer_is_still_behind_permissions()
    {
        var r = await _api.Send(HttpMethod.Put, "/api/data/sales/Customer/4", Guest, new { companyName = "X" });
        Assert.Equal(HttpStatusCode.Forbidden, r.Status); // permissions still apply to what storage allows
    }

    [Fact]
    public async Task The_405_comes_before_the_403()
    {
        Assert.Equal("Employee is read-only.",
            (await _api.Send(HttpMethod.Post, "/api/data/sales/Employee", Guest, new { lastName = "x" })).Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
        Assert.Equal("Employee is read-only.",
            (await _api.Send(HttpMethod.Put, "/api/data/sales/Employee/2", Guest, new { lastName = "x" })).Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
        Assert.Equal("Employee is read-only.",
            (await _api.Send(HttpMethod.Delete, "/api/data/sales/Employee/2", Guest)).Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
        Assert.Equal("Customer cannot be deleted.",
            (await _api.Send(HttpMethod.Delete, "/api/data/sales/Customer/4", Guest)).Error(HttpStatusCode.MethodNotAllowed, "deleteDisabled"));
        // Reads stay behind permissions (the 403 answers before any SQL).
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Get("/api/data/sales/Employee/2", Guest)).Status);
    }

    [Fact]
    public async Task The_body_is_not_read()
    {
        var post = await _api.Send(HttpMethod.Post, "/api/data/sales/Employee", Clerk, raw: "{ not json");
        Assert.Equal("Employee is read-only.", post.Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
        var put = await _api.Send(HttpMethod.Put, "/api/data/sales/Employee/2", Clerk, raw: "[[[");
        Assert.Equal("Employee is read-only.", put.Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
        var badId = await _api.Send(HttpMethod.Delete, "/api/data/sales/Employee/abc", Clerk);
        Assert.Equal("Employee is read-only.", badId.Error(HttpStatusCode.MethodNotAllowed, "readOnlyEntity"));
    }
}
