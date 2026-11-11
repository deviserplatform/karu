using System.Data.Common;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.AuditTrailFixture;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// add-conditions-audit-row-filter group 11, audit spec "Audit in the write's transaction": a refused, invalid or
/// failed write leaves no entry, and a failing audit insert rolls the whole write back. The PostgreSQL project holds the
/// same scenarios; keep the copies in step.
/// </summary>
[Collection("Approval writer gate")]
public sealed class AuditRollbackTests
{
    private static void InstallFailure(AuditTrailFixture f, string table, string? action = null)
    {
        using var c = f.Open();
        c.Execute("CREATE FUNCTION fail_audit_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'private injected audit'; END; $$; " +
            $"CREATE TRIGGER fail_audit BEFORE INSERT ON {table} FOR EACH ROW {(action is null ? "" : $"WHEN (NEW.action='{action}')")} EXECUTE FUNCTION fail_audit_fn();");
    }

    [PostgresFact]
    public void A_refused_update_leaves_no_new_entry()
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        f.SetState(id, "Active");
        var entries = f.Count("karu_audit_entry");
        var changes = f.Count("karu_audit_change");

        var refused = f.Records.Update(f.Product, id, Json(new { name = "Lamp", price = "450.00" }), f.AsManager);

        Assert.True(refused.NotAvailable);
        Assert.Equal("notAvailable", Assert.Single(refused.Errors).Code);
        Assert.Single(f.Entries(f.Product, id));
        Assert.Equal((entries, changes), (f.Count("karu_audit_entry"), f.Count("karu_audit_change")));
    }

    [PostgresFact]
    public void Invalid_missing_and_unavailable_writes_leave_no_entry()
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp" });
        var entries = f.Count("karu_audit_entry");

        Assert.False(f.Records.Create(f.Product, Json(new { price = "1.00" }), f.AsManager).IsValid);      // name is required
        Assert.False(f.Records.Update(f.Product, id, Json(new { name = "" }), f.AsManager).IsValid);          // blank name
        Assert.True(f.Records.Update(f.Product, 99, Json(new { name = "x" }), f.AsManager).NotFound);
        Assert.Equal(DeleteStatus.Missing, f.Records.Delete(f.Product, 99, f.AsManager).Status);
        Assert.Equal(CommandStatus.NotAvailable, f.Commands.Run(f.Discontinue, id, default, f.AsManager).Status); // Draft, not Active
        Assert.Equal(CommandStatus.Invalid, f.Commands.Run(f.Reprice, id, Json(new { price = "abc" }), f.AsManager).Status);

        Assert.Equal(entries, f.Count("karu_audit_entry"));
    }

    [PostgresFact]
    public void A_refusing_subscriber_leaves_neither_the_command_s_entry_nor_the_subscriber_s()
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        var entries = f.Count("karu_audit_entry");
        f.RefuseSubscriber = true;

        var result = f.Commands.Run(f.Reprice, id, Json(new { price = "450.00" }), f.AsManager);

        Assert.Equal(CommandStatus.Invalid, result.Status);
        Assert.Equal("subscriber", Assert.Single(result.Errors).Code);
        Assert.Equal(entries, f.Count("karu_audit_entry"));
        Assert.Empty(f.Entries(f.PriceChange, 1));
        Assert.Equal(0, f.Count("catalogue_price_change"));
        Assert.Single(f.Entries(f.Product, id));
        Assert.Equal(500.00m, f.Records.Get(f.Product, id)!["price"]);
    }

    [PostgresTheory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("command")]
    [InlineData("subscriber")]
    [InlineData("delete")]
    public void A_failing_audit_insert_rolls_the_whole_write_back(string kind)
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        var customer = f.CreateRecord(f.Customer, new { number = "C-1", name = "Ana", addresses = new[] { new { label = "Home", address = new { line1 = "1", city = "A" } } } });
        var (entries, changes) = (f.Count("karu_audit_entry"), f.Count("karu_audit_change"));
        // Subscriber: the entry of the PriceChange fails after the command's own entry was appended.
        if (kind == "subscriber") InstallFailure(f, "karu_audit_entry", "Created");
        else if (kind == "delete") InstallFailure(f, "karu_audit_entry", "Deleted");
        else InstallFailure(f, "karu_audit_change");

        var error = Xunit.Record.Exception(() =>
        {
            switch (kind)
            {
                case "create": f.Records.Create(f.Product, Json(new { name = "Second" }), f.AsManager); break;
                case "update": f.Records.Update(f.Product, id, Json(new { name = "Renamed", price = "500.00" }), f.AsManager); break;
                case "command": f.Commands.Run(f.Reprice, id, Json(new { price = "450.00" }), f.AsManager); break;
                case "subscriber": f.Commands.Run(f.Reprice, id, Json(new { price = "450.00" }), f.AsManager); break;
                default: f.Records.Delete(f.Customer, customer, f.AsAdmin); break;
            }
        });

        var failed = Assert.IsType<ApprovalFailedException>(error);
        Assert.IsAssignableFrom<DbException>(failed.InnerException);
        Assert.DoesNotContain("private injected", failed.Message);
        using var c = f.Open();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_product"));
        Assert.Equal("Lamp", c.ExecuteScalar<string>("SELECT name FROM catalogue_product"));
        Assert.Equal(500.00m, Convert.ToDecimal(c.ExecuteScalar("SELECT price FROM catalogue_product"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_price_change"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM customers_customer WHERE deleted_at IS NOT NULL"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT count(*) FROM customers_customer_address WHERE deleted_at IS NOT NULL"));
        Assert.Equal((entries, changes), (f.Count("karu_audit_entry"), f.Count("karu_audit_change")));
    }
}
