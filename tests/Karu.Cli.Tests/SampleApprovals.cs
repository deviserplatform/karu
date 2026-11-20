namespace Karu.Cli.Tests;

/// <summary>What add-approvals-engine (group 15) added to the sample catalogue: the ProductApproval, the [System]
/// RejectPublication with its RecordRejection handler contract, and PublishProduct moved from [Manager] to [System].
/// None of it changes the application schema (platform tables are runtime-owned), so the committed scripts and
/// snapshot stay as they are; tests that rewind a sample copy to an earlier migration take these out first, so the
/// copy matches the sample as it was at that migration and the goldens stay byte-identical.</summary>
internal static class SampleApprovals
{
    private static readonly (string Added, string Before)[] Changes =
    [
        // add-jobs-and-escalation group 14: the escalation, its notification, the RefreshPremium command and its handler
        // contract go first (the notification and the step refer to ProductApproval, the command to the contract).
        ("\n  # Tells the approvers when the approval has waited too long and the step was escalated (change add-jobs-and-escalation).\n" +
         "  ProductApprovalOverdue:\n    trigger: { approval: ProductApproval, event: escalated }\n    to: { approvers: true }\n" +
         "    message: { key: catalogue.notifications.productApprovalOverdue, text: 'Product {sku} ({name}) is overdue for approval' }\n", ""),
        ("        escalate: { after: P2D, to: { role: Admin } }\n", ""),
        ("  # Platform-only: run nightly by the job RefreshPremiumFlags (infra/jobs.yaml) so the stored premium flag follows\n" +
         "  # the current IsPremium code.\n  RefreshPremium:\n    on: Product\n    handler: RecalculatePremium\n", ""),
        ("  RecalculatePremium:   { kind: commandHandler, input: Product }\n", ""),
        ("  RefreshPremium:     [System]\n", ""),
        ("read: [Sales, Warehouse, Support, Manager, Admin], create", "read: [Sales, Warehouse, Support, Manager], create"),
        // add-notifications group 10: the rule refers to ProductApproval, so it goes first.
        ("\n# Tells the signed-in Managers when a product awaits their decision (change add-notifications). In-app notifications\n" +
         "# reach users who have signed in once; the log channel (infra/notifications.yaml) is Development only.\n" +
         "notifications:\n  ProductAwaitsApproval:\n    trigger: { approval: ProductApproval, event: requested }\n    to: { approvers: true }\n" +
         "    message: { key: catalogue.notifications.productAwaitsApproval, text: 'Product {sku} ({name}) awaits your approval' }\n", ""),
        ("  RecordRejection:      { kind: commandHandler, input: Product }\n", ""),
        ("  # Platform-only: run by ProductApproval's onApproved, never by a user (permission [System] below).\n", ""),
        ("  # Platform-only onRejected completion: the product stays Draft; the approval audit keeps the rejection comment.\n" +
         "  RejectPublication:\n    on: Product\n    input: { reason: { type: string, max: 2000 } }\n    handler: RecordRejection\n", ""),
        ("\n# A new product enters its default Draft state and waits for one signed-in Manager (design D11). The Manager must have\n" +
         "# signed in (POST /api/session) before products can be created. Decide via GET /api/approvals/pending and\n" +
         "# POST /api/approvals/{assignmentId}/decision; an Admin soft delete cancels a stuck run.\n" +
         "approvals:\n  ProductApproval:\n    on: Product\n    trigger: { enters: Draft }\n    steps:\n" +
         "      - name: ManagerReview\n        approvers: { role: Manager }\n        rule: any\n" +
         "    onApproved: PublishProduct\n    onRejected: { command: RejectPublication, input: { reason: $comment } }\n", ""),
        ("  PublishProduct:     [System]\n  RejectPublication:  [System]\n", "  PublishProduct:     [Manager]\n"),
    ];

    /// <summary>Deletes infra/jobs.yaml from a model copy rewound with <see cref="Remove"/>: the job names the sample's
    /// RefreshPremium command and ActiveProducts query, which the rewound copy does not hold (KARU710).</summary>
    public static void RemoveJobs(string modelFolder)
    {
        RemoveScenarios(modelFolder);
        var jobs = Path.Combine(modelFolder, "infra", "jobs.yaml");
        Assert.True(File.Exists(jobs), "the sample declares infra/jobs.yaml");
        File.Delete(jobs);
    }

    internal static void RemoveScenarios(string model)
    {
        foreach (var file in Directory.GetFiles(model, "*.scenarios.yaml", SearchOption.AllDirectories)) File.Delete(file);
    }

    /// <summary>The catalogue text without the approval additions; asserts each one is present exactly as added.</summary>
    public static string Remove(string catalogue)
    {
        // Comments describe the current sample; historical goldens describe declarations and storage.
        var start = catalogue.IndexOf("\n# A new product enters ", StringComparison.Ordinal);
        var end = catalogue.IndexOf("\napprovals:", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        catalogue = catalogue[..start] +
            "\n# A new product enters its default Draft state and waits for one signed-in Manager (design D11). The Manager must have\n" +
            "# signed in (POST /api/session) before products can be created. Decide via GET /api/approvals/pending and\n" +
            "# POST /api/approvals/{assignmentId}/decision; an Admin soft delete cancels a stuck run." + catalogue[end..];
        catalogue = catalogue.Replace("      - name: FinanceReview\n        approvers: { role: Finance }\n        rule: any\n", "")
            .Replace("read: [Sales, Warehouse, Support, Manager, Admin, Finance]", "read: [Sales, Warehouse, Support, Manager, Admin]");
        foreach (var (added, before) in Changes)
        {
            Assert.Contains(added, catalogue);
            catalogue = catalogue.Replace(added, before);
        }
        return catalogue;
    }
}
