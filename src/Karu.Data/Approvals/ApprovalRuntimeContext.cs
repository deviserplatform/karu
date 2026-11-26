using System.Data.Common;
using Karu.Data.Commands;
using Karu.Data.Notifications;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Data.Approvals;

/// <summary>Optional runtime collaborators. Presence enables the database-wide root write gate even if the
/// current model declares no approvals, since historical runs may still exist. This is configuration, not authority.
/// Standalone consumers which omit it retain ordinary transaction behavior.</summary>
public sealed class ApprovalRuntimeContext(PlatformUserStore users, IApproverDirectory directory, string modelCommit,
    Func<string, string> subjectForName, NotificationBindingDef? notifications = null, INotificationSignal? signal = null)
{
    /// <summary>The notification binding (null: the default binding, in-app only).</summary>
    public NotificationBindingDef Notifications { get; } = notifications ?? NotificationBindingDef.Default;
    /// <summary>Wakes the delivery worker after a commit (group 9); null until then.</summary>
    public INotificationSignal? Signal { get; } = signal;
    private NotificationService? _service;

    public string ModelCommit { get; } = modelCommit;
    public IApproverDirectory Directory { get; } = directory;
    public PlatformUserStore Users { get; } = users;
    public static TimeSpan GateTimeout => TimeSpan.FromSeconds(5);

    internal SaveScope Scope(DbConnection connection, DbTransaction transaction, Caller caller, SavePipeline pipeline)
    {
        pipeline.ApprovalAudit ??= new ApprovalAuditWriter(pipeline.Dialect);
        pipeline.Audit ??= new Karu.Data.Audit.AuditTrailWriter(pipeline.Dialect);
        pipeline.Requests ??= new CommandRequestStore(pipeline.Dialect);
        pipeline.ApprovalHooks ??= new ApprovalStateHooks(new ApprovalRepository(pipeline.Dialect), pipeline.ApprovalAudit);
        pipeline.Notifications ??= _service ??= new NotificationService(pipeline.Dialect, Notifications);
        pipeline.ApprovalUsers = Users;
        pipeline.ApproverDirectory = Directory;
        var subject = caller.IsUnrestricted ? null : caller.Subject ?? (caller.Name is { } name ? subjectForName(name) : null);
        var actor = subject is not null && Directory.Find(subject, connection, transaction) is not null
            ? Users.Find(subject, connection, transaction) : null;
        return new SaveScope(connection, transaction, caller, pipeline, ModelCommit, actor);
    }
}
