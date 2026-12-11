using Dapper;
using Karu.Data.Audit;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.AuditTrailFixture;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>
/// add-conditions-audit-row-filter group 11 (audit spec "One entry per written record", "Changed fields", "Actors",
/// "Erasure-ready layout", "Audit on every provider"). The PostgreSQL project's AuditTrailTests holds the same
/// scenarios on its provider; keep the copies in step.
/// </summary>
[Collection("Approval writer gate")]
public sealed class AuditTrailTests
{
    internal static string[] Changes(AuditRecord record) => [.. record.Changes.Select(c => $"{c.Field}: {c.OldValue ?? "null"} -> {c.NewValue ?? "null"}")];

    [PostgresFact]
    public void Create_a_product_writes_one_entry_with_a_change_for_each_field_with_a_value()
    {
        using var f = new AuditTrailFixture();
        var before = DateTime.UtcNow.AddSeconds(-1);
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        var entry = Assert.Single(f.Entries(f.Product, id));
        Assert.Equal(new AuditEntry("Catalogue.Product", id, "Created", null, "User", f.Manager.Id, null, Commit, entry.Entry.OccurredAt), entry.Entry);
        Assert.Equal(DateTimeKind.Utc, entry.Entry.OccurredAt.Kind);
        Assert.InRange(entry.Entry.OccurredAt, before, DateTime.UtcNow.AddSeconds(1));
        Assert.Equal(0, entry.Entry.OccurredAt.Ticks % TimeSpan.TicksPerMillisecond);
        // The state field's default is stored, so it is recorded; stock has no value; id and deletedAt never appear.
        Assert.Equal(["name: null -> \"Lamp\"", "price: null -> \"500.00\"", "status: null -> \"Draft\""], Changes(entry));
    }

    [PostgresFact]
    public void Update_changes_two_fields_and_records_exactly_those()
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        var result = f.Records.Update(f.Product, id, Json(new { name = "Desk lamp", price = "450.00", stock = (int?)null }), f.AsManager);
        Assert.True(result.IsValid);
        var entries = f.Entries(f.Product, id);
        Assert.Equal(2, entries.Count);
        var update = entries[1];
        Assert.Equal(("Updated", (string?)null, "User", (long?)f.Manager.Id, (long?)null), (update.Entry.Action, update.Entry.Command, update.Entry.ActorKind, update.Entry.ActorId, update.Entry.CauseEntryId));
        Assert.Equal(["name: \"Lamp\" -> \"Desk lamp\"", "price: \"500.00\" -> \"450.00\""], Changes(update));

        // A PUT that changes nothing is still a write: an entry without changes.
        Assert.True(f.Records.Update(f.Product, id, Json(new { name = "Desk lamp", price = "450.00", stock = (int?)null }), f.AsManager).IsValid);
        Assert.Empty(f.Entries(f.Product, id)[2].Changes);
        // A value cleared and a number set are recorded in the JSON text form.
        Assert.True(f.Records.Update(f.Product, id, Json(new { name = "Desk lamp", price = (string?)null, stock = 42 }), f.AsManager).IsValid);
        Assert.Equal(["price: \"450.00\" -> null", "stock: null -> 42"], Changes(f.Entries(f.Product, id)[3]));
    }

    [PostgresFact]
    public void A_skipped_update_statement_still_has_an_entry_and_only_the_changes_actually_written()
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        f.SetState(id, "Active"); // price is read-only while Active; name and stock stay writable
        var changed = f.Records.Update(f.Product, id, Json(new { name = "Desk lamp", stock = 3 }), f.AsManager);
        Assert.True(changed.IsValid);
        Assert.Equal(["name: \"Lamp\" -> \"Desk lamp\"", "stock: null -> 3"], Changes(f.Entries(f.Product, id)[1]));
        Assert.Equal("500.00", f.Records.Get(f.Product, id)!["price"] is decimal d ? d.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : null);
    }

    [PostgresFact]
    public void Command_records_the_transition_as_a_Command_entry_with_the_qualified_name()
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        f.SetState(id, "Active");
        var result = f.Commands.Run(f.Discontinue, id, default, f.AsManager);
        Assert.True(result.IsOk);
        var entry = f.Entries(f.Product, id).Single(e => e.Entry.Action == "Command");
        Assert.Equal("Catalogue.DiscontinueProduct", entry.Entry.Command);
        Assert.Equal(["status: \"Active\" -> \"Discontinued\""], Changes(entry));
        Assert.Equal(("User", (long?)f.Manager.Id), (entry.Entry.ActorKind, entry.Entry.ActorId));
    }

    [PostgresFact]
    public void Command_with_sets_records_the_set_fields_and_a_handler_only_command_has_an_entry_without_changes()
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        Assert.True(f.Commands.Run(f.Reprice, id, Json(new { price = "450.00" }), f.AsManager).IsOk);
        Assert.True(f.Commands.Run(f.Reprice, id, Json(new { price = "450.00" }), f.AsManager).IsOk); // same price: nothing differs
        Assert.True(f.Commands.Run(f.Touch, id, default, f.AsManager).IsOk);
        var entries = f.Entries(f.Product, id).Where(e => e.Entry.Action == "Command").ToList();
        Assert.Equal(["Catalogue.RepriceProduct", "Catalogue.RepriceProduct", "Catalogue.TouchProduct"], entries.Select(e => e.Entry.Command));
        Assert.Equal(["price: \"500.00\" -> \"450.00\""], Changes(entries[0]));
        Assert.Empty(entries[1].Changes);
        Assert.Empty(entries[2].Changes);
        Assert.Empty(Changes(entries[2]));
    }

    [PostgresFact]
    public void An_explicit_kind_create_command_names_the_entry_and_a_plain_create_does_not()
    {
        using var f = new AuditTrailFixture(explicitCreate: true);
        var id = f.CreateRecord(f.Product, new { name = "Lamp" });
        var entry = Assert.Single(f.Entries(f.Product, id));
        Assert.Equal(("Created", "Catalogue.CreateProduct"), (entry.Entry.Action, entry.Entry.Command));
    }

    [PostgresFact]
    public void Value_parts_are_recorded_by_part_and_ids_deletedAt_and_owner_fields_never_appear()
    {
        using var f = new AuditTrailFixture();
        var customer = f.CreateRecord(f.Customer, new
        {
            number = "C-1", name = "Ana", email = "ana@example.com",
            billing = new { line1 = "1 Main St", city = "Oslo" },
            addresses = new[] { new { label = "Home", address = new { line1 = "2 Side St", city = "Bergen" } } },
        });
        var create = Assert.Single(f.Entries(f.Customer, customer));
        Assert.Equal(["number: null -> \"C-1\"", "name: null -> \"Ana\"", "email: null -> \"ana@example.com\"",
            "billing.line1: null -> \"1 Main St\"", "billing.city: null -> \"Oslo\""], Changes(create));
        var home = Assert.Single(f.Entries(f.Address, 1));
        Assert.Equal(["label: null -> \"Home\"", "address.line1: null -> \"2 Side St\"", "address.city: null -> \"Bergen\""], Changes(home));
        Assert.Equal(create.Id, home.Entry.CauseEntryId);

        Assert.True(f.Records.Update(f.Customer, customer, Json(new
        {
            number = "C-1", name = "Ana", email = "ana@example.com", billing = new { line1 = "1 Main St", city = "Trondheim" },
            addresses = new[] { new { id = 1, label = "Home", address = new { line1 = "2 Side St", city = "Bergen" } } },
        }), f.AsManager).IsValid);
        Assert.Equal(["billing.city: \"Oslo\" -> \"Trondheim\""], Changes(f.Entries(f.Customer, customer)[1]));
        Assert.Single(f.Entries(f.Address, 1)); // the unchanged child has no entry

        using var c = f.Open();
        var fields = c.Query<string>("SELECT DISTINCT field_name FROM karu_audit_change").ToList();
        Assert.DoesNotContain(fields, n => n is "id" or "deletedAt" or "deleted_at" or "customer" or "billing");
    }

    [PostgresFact]
    public void Deleting_a_customer_writes_one_Deleted_entry_per_record_each_child_caused_by_the_customer_s()
    {
        using var f = new AuditTrailFixture();
        var customer = f.CreateRecord(f.Customer, new
        {
            number = "C-4", name = "Ana",
            addresses = new[] { new { label = "Home", address = new { line1 = "1", city = "A" } }, new { label = "Work", address = new { line1 = "2", city = "B" } } },
        });
        Assert.True(f.Records.Delete(f.Customer, customer, f.AsAdmin).IsDeleted);
        var root = f.Entries(f.Customer, customer)[1];
        Assert.Equal(("Deleted", "User", (long?)f.Admin.Id, (long?)null), (root.Entry.Action, root.Entry.ActorKind, root.Entry.ActorId, root.Entry.CauseEntryId));
        Assert.Empty(root.Changes);
        foreach (var address in new long[] { 1, 2 })
        {
            var entries = f.Entries(f.Address, address);
            Assert.Equal(["Created", "Deleted"], entries.Select(e => e.Entry.Action));
            Assert.Equal(root.Id, entries[1].Entry.CauseEntryId);
            Assert.Empty(entries[1].Changes);
        }
    }

    [PostgresFact]
    public void A_put_that_adds_changes_and_removes_children_has_entries_only_for_those()
    {
        using var f = new AuditTrailFixture();
        var customer = f.CreateRecord(f.Customer, new
        {
            number = "C-5", name = "Ana",
            addresses = new[]
            {
                new { label = "Home", address = new { line1 = "1", city = "A" } },
                new { label = "Work", address = new { line1 = "2", city = "B" } },
                new { label = "Cabin", address = new { line1 = "3", city = "C" } },
            },
        });
        Assert.True(f.Records.Update(f.Customer, customer, Json(new
        {
            number = "C-5", name = "Ana",
            addresses = new object[]
            {
                new { id = 1, label = "Home", address = new { line1 = "1", city = "A" } },   // unchanged
                new { id = 2, label = "Office", address = new { line1 = "2", city = "B" } }, // changed
                new { label = "Boat", address = new { line1 = "4", city = "D" } },           // added; id 3 (Cabin) is removed
            },
        }), f.AsManager).IsValid);
        var root = f.Entries(f.Customer, customer)[1];
        Assert.Equal("Updated", root.Entry.Action);
        Assert.Empty(root.Changes);
        Assert.Single(f.Entries(f.Address, 1));
        var changed = f.Entries(f.Address, 2);
        Assert.Equal(["Created", "Updated"], changed.Select(e => e.Entry.Action));
        Assert.Equal(["label: \"Work\" -> \"Office\""], Changes(changed[1]));
        Assert.Equal(["Created", "Deleted"], f.Entries(f.Address, 3).Select(e => e.Entry.Action));
        var added = Assert.Single(f.Entries(f.Address, 4));
        Assert.Equal("Created", added.Entry.Action);
        Assert.Equal(["label: null -> \"Boat\"", "address.line1: null -> \"4\"", "address.city: null -> \"D\""], Changes(added));
        Assert.All(new[] { changed[1], f.Entries(f.Address, 3)[1], added }, e => Assert.Equal(root.Id, e.Entry.CauseEntryId));
    }

    [PostgresFact]
    public void A_subscriber_write_has_its_own_entry_caused_by_the_command_s()
    {
        using var f = new AuditTrailFixture();
        var id = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        Assert.True(f.Commands.Run(f.Reprice, id, Json(new { price = "450.00" }), f.AsManager).IsOk);
        var command = f.Entries(f.Product, id).Single(e => e.Entry.Action == "Command");
        var change = Assert.Single(f.Entries(f.PriceChange, 1));
        Assert.Equal(("Created", command.Id), (change.Entry.Action, change.Entry.CauseEntryId));
        Assert.Equal(["note: null -> \"repriced\"", "times: null -> 1"], Changes(change));
        // A subscriber write of a signed-in user's command is that user's write (audit-trail spec, Actors): User with
        // the manager's id. System is reserved for approval completions.
        Assert.Equal(("User", (long?)f.Manager.Id), (change.Entry.ActorKind, change.Entry.ActorId));
        Assert.Null(command.Entry.CauseEntryId);
    }

    [PostgresFact]
    public void Approval_completion_is_System_with_the_deciding_user_and_approval_audit_rows_keep_their_shape()
    {
        using var h = new ApprovalDecisionFixture();
        var request = h.Start();
        var assigned = h.Assignments(request).Single(a => a.ApproverId == h.SignedIn[0].Id);
        Assert.Equal(Karu.Data.Approvals.ApprovalDecisionStatus.Approved, h.Service.Decide(assigned.Id, "Approved", "ok", h.CallerFor()).Status);

        var trail = new AuditTrailWriter(h.Provider);
        using var c = h.Open();
        var product = trail.ReadForRecord(c, null, "Catalogue.Product", 1);
        var finish = Assert.Single(product, e => e.Entry.Command == "Catalogue.Finish");
        Assert.Equal(("Command", "System", (long?)h.SignedIn[0].Id, "decision-commit"), (finish.Entry.Action, finish.Entry.ActorKind, finish.Entry.ActorId, finish.Entry.ModelCommit));
        Assert.Contains("status: \"Draft\" -> \"Active\"", AuditTrailTests.Changes(finish));
        // The subscriber's writes of the completion are caused by the Finish entry.
        var stamp = Assert.Single(product, e => e.Entry.Command == "Catalogue.Stamp");
        Assert.Equal(finish.Id, stamp.Entry.CauseEntryId);
        var effect = Assert.Single(trail.ReadForRecord(c, null, "Catalogue.Effect", 1));
        Assert.Equal(("Created", "System", finish.Id), (effect.Entry.Action, effect.Entry.ActorKind, effect.Entry.CauseEntryId));
        // Platform users are never created by the trail, and the approval audit is exactly as before.
        Assert.Equal(h.SignedIn.Count, c.ExecuteScalar<int>("SELECT count(*) FROM karu_user"));
        Assert.Equal(new[] { "Requested", "StepActivated", "Decided", "CommandExecuted", "RecordCreated", "CommandExecuted", "Completed" },
            h.AuditRows(request).Select(r => r.Entry.Action));
    }

    [PostgresFact]
    public void No_signed_in_user_is_recorded_as_Unidentified_and_creates_no_karu_user_row()
    {
        using var f = new AuditTrailFixture();
        var users = f.Count("karu_user");
        var id = f.CreateRecord(f.Product, new { name = "Anonymous" }, Caller.Unrestricted);
        var stranger = f.CreateRecord(f.Product, new { name = "Unknown" }, f.Stranger); // named, but not a persisted user
        foreach (var product in new[] { id, stranger })
        {
            var entry = Assert.Single(f.Entries(f.Product, product)).Entry;
            Assert.Equal(("Unidentified", (long?)null), (entry.ActorKind, entry.ActorId));
        }
        Assert.Equal(users, f.Count("karu_user"));
    }

    [PostgresFact]
    public void Blanking_the_values_of_a_customer_leaves_no_value_in_the_audit_tables()
    {
        using var f = new AuditTrailFixture();
        var customer = f.CreateRecord(f.Customer, new { number = "C-9", name = "Ana", email = "ana@example.com", billing = new { line1 = "1", city = "Oslo" } });
        Assert.True(f.Records.Update(f.Customer, customer, Json(new { number = "C-9", name = "Ana B", email = "ana@example.com", billing = new { line1 = "1", city = "Oslo" } }), f.AsManager).IsValid);
        Assert.True(f.Records.Update(f.Customer, customer, Json(new { number = "C-9", name = "Ana B", email = "ana.b@example.com", billing = new { line1 = "1", city = "Oslo" } }), f.AsManager).IsValid);
        using var c = f.Open();
        var ids = string.Join(",", f.Entries(f.Customer, customer).Select(e => e.Id));
        var names = c.Query<string>($"SELECT field_name FROM karu_audit_change WHERE entry_id IN ({ids}) ORDER BY id").ToList();
        var entries = c.ExecuteScalar<int>("SELECT count(*) FROM karu_audit_entry");
        Assert.Contains(AllText(c), t => t.Contains("ana@example.com"));
        c.Execute($"UPDATE karu_audit_change SET old_value = NULL, new_value = NULL, erased_at = '2026-11-11T00:00:00.000Z' WHERE entry_id IN ({ids})");
        Assert.DoesNotContain(AllText(c), t => t.Contains("ana@example.com") || t.Contains("ana.b@example.com") || t.Contains("Oslo"));
        Assert.Equal(names, c.Query<string>($"SELECT field_name FROM karu_audit_change WHERE entry_id IN ({ids}) ORDER BY id").ToList());
        Assert.Equal(entries, c.ExecuteScalar<int>("SELECT count(*) FROM karu_audit_entry"));
    }

    private static List<string> AllText(System.Data.Common.DbConnection c)
    {
        var text = new List<string>();
        foreach (var (table, columns) in new[] { ("karu_audit_entry", "command_name,actor_kind,action,model_commit,occurred_at,record_key"), ("karu_audit_change", "field_name,old_value,new_value,erased_at") })
            foreach (var row in c.Query($"SELECT {columns} FROM {table}"))
                text.AddRange(((IDictionary<string, object?>)row).Values.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? ""));
        return text;
    }

    [PostgresFact]
    public void Same_trail_for_create_update_command_and_cascade_on_every_provider()
    {
        using var f = new AuditTrailFixture();
        var product = f.CreateRecord(f.Product, new { name = "Lamp", price = "500.00" });
        Assert.True(f.Records.Update(f.Product, product, Json(new { name = "Desk lamp", price = "450.00", stock = 7 }), f.AsManager).IsValid);
        f.SetState(product, "Active");
        Assert.True(f.Commands.Run(f.Discontinue, product, default, f.AsManager).IsOk);
        Assert.True(f.Commands.Run(f.Reprice, product, Json(new { price = "99.50" }), f.AsAdmin).IsOk);
        var customer = f.CreateRecord(f.Customer, new
        {
            number = "C-4", name = "Ana", email = "ana@example.com", billing = new { line1 = "1 Main", city = "Oslo" },
            addresses = new[] { new { label = "Home", address = new { line1 = "2", city = "B" } } },
        });
        Assert.True(f.Records.Delete(f.Customer, customer, f.AsAdmin).IsDeleted);
        // The PostgreSQL project asserts the very same lines.
        string[] expected =
        [
            "0 Catalogue.Product#1 Created - User:manager cause=- audit-commit",
            "    name: null -> \"Lamp\"", "    price: null -> \"500.00\"", "    status: null -> \"Draft\"",
            "1 Catalogue.Product#1 Updated - User:manager cause=- audit-commit",
            "    name: \"Lamp\" -> \"Desk lamp\"", "    price: \"500.00\" -> \"450.00\"", "    stock: null -> 7",
            "2 Catalogue.Product#1 Command Catalogue.DiscontinueProduct User:manager cause=- audit-commit",
            "    status: \"Active\" -> \"Discontinued\"",
            "3 Catalogue.Product#1 Command Catalogue.RepriceProduct User:admin cause=- audit-commit",
            "    price: \"450.00\" -> \"99.50\"",
            "4 Catalogue.PriceChange#1 Created - User:admin cause=3 audit-commit",
            "    note: null -> \"repriced\"", "    times: null -> 1",
            "5 Customers.Customer#1 Created - User:manager cause=- audit-commit",
            "    number: null -> \"C-4\"", "    name: null -> \"Ana\"", "    email: null -> \"ana@example.com\"",
            "    billing.line1: null -> \"1 Main\"", "    billing.city: null -> \"Oslo\"",
            "6 Customers.CustomerAddress#1 Created - User:manager cause=5 audit-commit",
            "    label: null -> \"Home\"", "    address.line1: null -> \"2\"", "    address.city: null -> \"B\"",
            "7 Customers.Customer#1 Deleted - User:admin cause=- audit-commit",
            "8 Customers.CustomerAddress#1 Deleted - User:admin cause=7 audit-commit",
        ];
        Assert.Equal(expected, f.Flatten());
    }
}
