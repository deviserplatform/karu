using Karu.Metamodel;

namespace Karu.Ui;

/// <summary>Builds the computed approvals metadata shared by the platform page and detail pages.</summary>
internal static class ApprovalsUi
{
    private static readonly (string Value, string Text)[] StatusValues =
    [
        ("Pending", "Pending"), ("Waiting", "Waiting"), ("Active", "Active"),
        ("Approved", "Approved"), ("Rejected", "Rejected"), ("Skipped", "Skipped"), ("Cancelled", "Cancelled"),
    ];

    private static UiLabel Label(string key, string text) => new(key, text);

    private static IReadOnlyList<UiEnumValue> Statuses() => StatusValues
        .Select(s => new UiEnumValue(s.Value, Label($"karu.approvals.status.{s.Value}", s.Text))).ToList();

    private static IReadOnlyList<UiRecordAction> Decisions() =>
    [
        new UiRecordAction { Name = "Approved", Label = Label("karu.approvals.approve", "Approve"), Intent = "primary", Input = CommentInput() },
        new UiRecordAction { Name = "Rejected", Label = Label("karu.approvals.reject", "Reject"), Intent = "danger", Input = CommentInput() },
    ];

    private static IReadOnlyList<UiField> CommentInput() =>
    [new UiField { Field = "comment", Label = Label("karu.approvals.comment", "Comment"), Type = "string", MaxLength = 2000 }];

    private static UiLabel ColumnLabel(string field, string text) => Label($"karu.approvals.columns.{field}", text);

    private static IReadOnlyList<UiField> MyColumns() =>
    [
        new UiField { Field = "record", Label = ColumnLabel("record", "Record"), Type = "string" },
        new UiField { Field = "definition", Label = ColumnLabel("definition", "Approval"), Type = "string" },
        new UiField { Field = "stepName", Label = ColumnLabel("stepName", "Step"), Type = "string" },
        new UiField { Field = "requestedAt", Label = ColumnLabel("requestedAt", "Requested"), Type = "datetime" },
    ];

    private static UiApprovals Block(string endpoint, IEnumerable<ApprovalDef> definitions, AppModel model, Caller caller, bool detailColumns)
    {
        var statuses = Statuses();
        var mappedDefinitions = definitions.Select(d => Definition(d, model, caller)).ToList();
        var columns = detailColumns
            ? (IReadOnlyList<UiField>) new UiField[]
            {
                new() { Field = "approver", Label = ColumnLabel("approver", "Approver"), Type = "string" },
                new() { Field = "status", Label = ColumnLabel("status", "Status"), Type = "enum", Values = statuses },
                new() { Field = "comment", Label = ColumnLabel("comment", "Comment"), Type = "string" },
                new() { Field = "decidedAt", Label = ColumnLabel("decidedAt", "Decided"), Type = "datetime" },
            }
            : MyColumns();
        var title = detailColumns ? Label("karu.approvals.title", "Approvals") : Label("karu.pages.MyApprovals", "My approvals");
        return new UiApprovals(endpoint, title, columns, mappedDefinitions, Decisions(), statuses);
    }

    private static UiApprovalDefinition Definition(ApprovalDef definition, AppModel model, Caller caller)
    {
        var entity = model.FindEntity(definition.Entity)
            ?? throw new ArgumentException($"Approval {definition.QualifiedName} names unknown entity {definition.Entity}");
        var name = definition.QualifiedName;
        return new UiApprovalDefinition(name,
            Label($"{definition.Feature}.approvals.{definition.Name}", Naming.LabelText(definition.Name)),
            entity.QualifiedName,
            definition.Steps.Select(s => new UiApprovalStep(s.Name,
                Label($"{definition.Feature}.approvals.{definition.Name}.steps.{s.Name}", Naming.LabelText(s.Name)))).ToList())
        {
            DetailPage = Access.Allows(model, entity, StandardAction.Read, caller) ? $"{entity.Name}Detail" : null,
        };
    }

    internal static bool Visible(AppModel model, Caller caller) => model.Approvals.Any() &&
        (caller.IsUnrestricted || model.Approvals.SelectMany(a => a.Steps).Any(s =>
            s.Approver.Kind == ApprovalApproverKind.Resolver ||
            caller.Roles.Contains(s.Approver.Name, StringComparer.OrdinalIgnoreCase) ||
            // add-jobs-and-escalation: an escalation role's users become approvers of overdue steps.
            (s.Escalate is { } escalate && caller.Roles.Contains(escalate.Role, StringComparer.OrdinalIgnoreCase))));

    internal static (UiPage Page, UiNavGroup Group) MyApprovals(AppModel model, Caller caller)
    {
        var title = Label("karu.pages.MyApprovals", "My approvals");
        var page = new UiPage
        {
            Name = "karu.MyApprovals", Template = "approvals", Route = "approvals", Title = title,
            IsDefault = true, DataEndpoint = "/api/approvals/pending",
            Approvals = Block("/api/approvals/pending", model.Approvals, model, caller, detailColumns: false),
        };
        var group = new UiNavGroup(Label("karu.navigation.approvals", "Approvals"), [new UiNavItem(title, page.Name)]);
        return (page, group);
    }

    internal static UiApprovals? ForEntity(AppModel model, EntityDef entity, Caller caller)
    {
        var definitions = model.Approvals.Where(a => a.Entity == entity.QualifiedName).ToList();
        if (definitions.Count == 0) return null;
        return Block($"/api/approvals/record/{entity.Feature}/{entity.Name}", definitions, model, caller, detailColumns: true);
    }
}
