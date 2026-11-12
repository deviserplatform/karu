using System.Data.Common;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Notifications;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-notifications group 6 (D6): the service on a code-built model, called in a scope of the runtime context.</summary>
public sealed class NotificationServiceTests
{
    static readonly NotificationBindingDef Binding = new(
        [new ChannelBindingDef("inApp", NotificationBindingDef.InAppAdapter), new ChannelBindingDef("log", NotificationBindingDef.LogAdapter)],
        ["inApp", "log"]);

    static FieldDef F(string name, FieldType type) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), precision: 12, scale: 2);

    static readonly EntityDef Product = new("catalogue", "Product", [F("sku", FieldType.String), F("name", FieldType.String), F("price", FieldType.Decimal)]);

    static NotificationDef Rule(NotificationRecipientDef to, NotificationTriggerDef? trigger = null, string name = "ProductAwaitsApproval") => new(name, "catalogue",
        trigger ?? new(NotificationTriggerKind.Approval, "Catalogue.ProductApproval", ApprovalNotificationEvent.Requested), to,
        new Label("catalogue.notifications.productAwaitsApproval", "Product {sku} ({name}) costs {price}"), ["sku", "name", "price"]);

    static readonly NotificationDef ToManagers = Rule(new(NotificationRecipientKind.Role, "Manager"));
    static readonly NotificationDef ToApprovers = Rule(new(NotificationRecipientKind.Approvers));
    static readonly NotificationDef ToRequester = Rule(new(NotificationRecipientKind.Requester));

    static readonly Dictionary<string, object?> Record = new() { ["id"] = 7L, ["sku"] = "NT-1", ["name"] = "Lamp", ["price"] = 1299.5m };

    sealed class Directory : IApproverDirectory
    {
        public ApproverIdentity? Find(string subject) => ForRole("Manager").FirstOrDefault(i => i.Subject == subject);
        // dev:ghost is configured but never signed in; dev:manager is listed twice.
        public IReadOnlyList<ApproverIdentity> ForRole(string role) => role == "Manager"
            ? [new("dev:other", "Other", ["Manager"]), new("dev:manager", "Manager", ["Manager"]), new("dev:ghost", "Ghost", ["Manager"]), new("dev:manager", "Manager", ["Manager"])]
            : [];
        public bool HasRole(string subject, string role) => ForRole(role).Any(i => i.Subject == subject);
    }

    static (ApprovalRuntimeContext Context, SavePipeline Pipeline) Setup(NotificationFixture f, NotificationDef rule)
    {
        var model = new AppModel("t", "T", [new FeatureDef("catalogue", "Catalogue", [Product]) { Notifications = [rule] }],
            new DataSourceDef("default", "sqlite", "unused.db"));
        var context = new ApprovalRuntimeContext(new PlatformUserStore(f.Provider), new Directory(), "commit", n => "dev:" + n, Binding);
        return (context, new SavePipeline(f.Provider, model));
    }

    static (SaveScope Scope, SavePipeline Pipeline) Scope(NotificationFixture f, NotificationDef rule, DbConnection c, DbTransaction t)
    {
        var (context, pipeline) = Setup(f, rule);
        return (context.Scope(c, t, Caller.Unrestricted, pipeline), pipeline);
    }

    static IReadOnlyList<NotificationRow> Rows(NotificationFixture f, long recipient) =>
        f.Run((c, t) => f.Notifications.List(c, t, recipient, 1, 100));

    static PlatformUser User(long id) => new(id, "s" + id, "u", null, DateTime.UtcNow, DateTime.UtcNow);

    [PostgresFact]
    public void Role_recipients_are_the_signed_in_members_once_each()
    {
        using var f = new NotificationFixture();
        f.Run((c, t) => { var (s, p) = Scope(f, ToManagers, c, t); p.Notifications!.Fire(s, ToManagers, Product, 7, Record, null, null); return 0; });
        var first = Rows(f, f.UserId);
        var second = Rows(f, f.OtherUserId);
        Assert.Single(first);
        Assert.Single(second); // the ghost never signed in and has no row; the duplicate directory entry gives one row
        Assert.Equal(2, f.Run((c, t) => (int)f.Notifications.Count(c, t, f.UserId) + (int)f.Notifications.Count(c, t, f.OtherUserId)));
    }

    [PostgresFact]
    public void Row_carries_key_text_link_and_one_created_at()
    {
        using var f = new NotificationFixture();
        f.Run((c, t) => { var (s, p) = Scope(f, ToManagers, c, t); p.Notifications!.Fire(s, ToManagers, Product, 7, Record, null, null); return 0; });
        var a = Rows(f, f.UserId).Single();
        var b = Rows(f, f.OtherUserId).Single();
        Assert.Equal("catalogue.notifications.productAwaitsApproval", a.MessageKey);
        Assert.Equal("Product NT-1 (Lamp) costs 1299.50", a.MessageText);
        Assert.Equal("Catalogue.ProductAwaitsApproval", a.Definition);
        Assert.Equal("Catalogue.Product", a.Entity);
        Assert.Equal(7, a.RecordId);
        Assert.Equal(f.EntityTypeId, a.EntityTypeId);
        Assert.Equal(DateTimeKind.Utc, a.CreatedAt.Kind);
        Assert.Equal(a.CreatedAt, b.CreatedAt);
        Assert.Null(a.ReadAt);
    }

    [PostgresFact]
    public void Sample_deliveries_in_app_sent_with_one_attempt_and_log_pending()
    {
        using var f = new NotificationFixture();
        f.Run((c, t) => { var (s, p) = Scope(f, ToRequester, c, t); p.Notifications!.Fire(s, ToRequester, Product, 7, Record, null, f.UserId); return 0; });
        var row = Rows(f, f.UserId).Single();
        var deliveries = f.Run((c, t) => f.Deliveries.ForNotification(c, t, row.Id));
        Assert.Equal(["inApp", "log"], deliveries.Select(d => d.Channel));
        var inApp = deliveries[0];
        Assert.Equal((DeliveryStatus.Sent, 1, row.CreatedAt, (DateTime?)null), (inApp.Status, inApp.Attempts, inApp.SentAt, inApp.NextAttemptAt));
        var log = deliveries[1];
        Assert.Equal((DeliveryStatus.Pending, 0, (DateTime?)null, (DateTime?)row.CreatedAt), (log.Status, log.Attempts, log.SentAt, log.NextAttemptAt));
        Assert.Empty(Rows(f, f.OtherUserId));
    }

    [PostgresFact]
    public void Nobody_to_tell_writes_nothing()
    {
        using var f = new NotificationFixture();
        var other = Rule(new(NotificationRecipientKind.Role, "Auditor"));
        f.Run((c, t) =>
        {
            var (s, p) = Scope(f, other, c, t);
            p.Notifications!.Fire(s, other, Product, 7, Record, null, null);          // no member
            p.Notifications!.Fire(s, ToApprovers, Product, 7, Record, [], null);      // no approvers
            p.Notifications!.Fire(s, ToApprovers, Product, 7, Record, null, null);
            p.Notifications!.Fire(s, ToRequester, Product, 7, Record, null, null);    // no requester
            return 0;
        });
        Assert.Empty(Rows(f, f.UserId));
        Assert.Empty(Rows(f, f.OtherUserId));
    }

    [PostgresFact]
    public void Approvers_are_distinct_users_in_id_order()
    {
        using var f = new NotificationFixture();
        f.Run((c, t) =>
        {
            var (s, p) = Scope(f, ToApprovers, c, t);
            p.Notifications!.Fire(s, ToApprovers, Product, 7, Record, [User(f.OtherUserId), User(f.UserId), User(f.OtherUserId)], null);
            return 0;
        });
        var a = Rows(f, f.UserId).Single();
        var b = Rows(f, f.OtherUserId).Single();
        Assert.True(Math.Min(f.UserId, f.OtherUserId) == (a.Id < b.Id ? a.RecipientId : b.RecipientId)); // inserted in id order
    }

    [PostgresFact]
    public void Requester_is_told_by_id()
    {
        using var f = new NotificationFixture();
        f.Run((c, t) => { var (s, p) = Scope(f, ToRequester, c, t); p.Notifications!.Fire(s, ToRequester, Product, 7, Record, null, f.OtherUserId); return 0; });
        Assert.Empty(Rows(f, f.UserId));
        Assert.Single(Rows(f, f.OtherUserId));
    }

    [PostgresFact]
    public void Unknown_definition_or_channel_is_a_platform_fault()
    {
        using var f = new NotificationFixture();
        var unknown = Rule(new(NotificationRecipientKind.Requester), name: "NotSynced");
        var error = Assert.Throws<InvalidOperationException>(() => f.Run((c, t) =>
        { var (s, p) = Scope(f, unknown, c, t); p.Notifications!.Fire(s, unknown, Product, 7, Record, null, f.UserId); return 0; }));
        Assert.Contains("Catalogue.NotSynced", error.Message);

        var pipeline = new SavePipeline(f.Provider, Setup(f, ToRequester).Pipeline.Model);
        var badBinding = new NotificationBindingDef([new ChannelBindingDef("inApp", NotificationBindingDef.InAppAdapter), new ChannelBindingDef("mail", "MailChannel")], ["inApp", "mail"]);
        var context = new ApprovalRuntimeContext(new PlatformUserStore(f.Provider), new Directory(), "commit", n => "dev:" + n, badBinding);
        error = Assert.Throws<InvalidOperationException>(() => f.Run((c, t) =>
        { var s = context.Scope(c, t, Caller.Unrestricted, pipeline); pipeline.Notifications!.Fire(s, ToRequester, Product, 7, Record, null, f.UserId); return 0; }));
        Assert.Contains("'mail'", error.Message);
        Assert.Empty(Rows(f, f.UserId));
    }

    [PostgresFact]
    public void Insert_failure_propagates_and_the_caller_rolls_back()
    {
        using var f = new NotificationFixture();
        using var connection = f.Open();
        using var transaction = connection.BeginTransaction();
        var (s, p) = Scope(f, ToApprovers, connection, transaction);
        // The first recipient inserts, the second violates the user foreign key.
        Assert.ThrowsAny<DbException>(() => p.Notifications!.Fire(s, ToApprovers, Product, 7, Record, [User(f.UserId), User(987654321)], null));
        transaction.Rollback();
        Assert.Empty(Rows(f, f.UserId));
    }

    [PostgresFact]
    public void Runtime_context_attaches_the_service_and_standalone_pipelines_have_none()
    {
        using var f = new NotificationFixture();
        var (context, pipeline) = Setup(f, ToManagers);
        Assert.Null(pipeline.Notifications);
        Assert.Same(Binding, context.Notifications);
        Assert.Null(context.Signal);
        using var connection = f.Open();
        using var transaction = connection.BeginTransaction();
        context.Scope(connection, transaction, Caller.Unrestricted, pipeline);
        Assert.NotNull(pipeline.Notifications);
        var service = pipeline.Notifications;
        context.Scope(connection, transaction, Caller.Unrestricted, pipeline);
        Assert.Same(service, pipeline.Notifications);
        Assert.Same(Binding, service!.Binding);
        // Without a binding the context uses the default (in-app only).
        Assert.Same(NotificationBindingDef.Default, new ApprovalRuntimeContext(new PlatformUserStore(f.Provider), new Directory(), "c", n => n).Notifications);
        // A scope built outside the context writes no notification rows.
        _ = new SaveScope(connection, transaction, Caller.Unrestricted, new SavePipeline(f.Provider, pipeline.Model));
        Assert.Equal(0, connection.QuerySingle<int>("SELECT count(*) FROM karu_notification", transaction: transaction));
    }
}
