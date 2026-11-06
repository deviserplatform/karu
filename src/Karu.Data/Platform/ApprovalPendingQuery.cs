using Karu.Metamodel;

namespace Karu.Data.Platform;

/// <summary>Neutral owned-assignment lookup. Current roles and readable, real application entities are supplied by
/// the authenticated service, never by HTTP input. The compiler applies identical status/source/live/read filters to
/// count and page. Application entities are used only for real live-target EXISTS predicates, not platform row models.</summary>
public sealed record ApprovalPendingQuery(long ApproverId, IReadOnlyList<string> CurrentRoles,
    IReadOnlyList<EntityDef> ReadableEntities, int Page, int Size, bool Count = false);
