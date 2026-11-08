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

    /// <summary>The catalogue text without the approval additions; asserts each one is present exactly as added.</summary>
    public static string Remove(string catalogue)
    {
        foreach (var (added, before) in Changes)
        {
            Assert.Contains(added, catalogue);
            catalogue = catalogue.Replace(added, before);
        }
        return catalogue;
    }
}
