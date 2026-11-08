using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using Karu.Data.Approvals;
using Microsoft.AspNetCore.Builder;
using static Karu.Runtime.Tests.ApprovalPendingApiFixture;

namespace Karu.Runtime.Tests;

internal sealed class ApprovalDecisionApiFixture : IDisposable
{
    public ApprovalPendingApiFixture Pending { get; }
    public ApprovalHookRuntimeFixture Storage => Pending.Storage;
    public ApprovalDecisionApiFixture(bool postgres, bool extensions = false)
    {
        Pending = new(postgres);
        if (!extensions) return;
        var source = Path.Combine(TestSupport.RepoRoot, "tests/Karu.Runtime.Tests/fixtures/approval-extensions/extensions/Runtime.Approvals");
        var target = Path.Combine(Storage.Root, "extensions/Runtime.Approvals");
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file); if (relative.StartsWith("obj" + Path.DirectorySeparatorChar)) continue;
            var output = Path.Combine(target, relative); Directory.CreateDirectory(Path.GetDirectoryName(output)!); File.Copy(file, output);
        }
        ExtensionFixture.SourcesBeforeBuild(Storage.Root);
        var text = File.ReadAllText(Pending.Feature);
        foreach (var command in new[] { "CompleteBrand", "RejectBrand" })
            text = text.Replace("  " + command + ":\n    on: Brand\n", "  " + command + ":\n    on: Brand\n    handler: BrandHandler\n    rules: [BrandRule]\n    emits: BrandDone\n");
        text = text.Replace("  CompleteBrand: [System]", "  StampBrand: [System]\n  CompleteBrand: [System]");
        text = text.Replace("commands:\n", "commands:\n  StampBrand:\n    on: Brand\n    sets: { note: $user }\n");
        text += """

        contracts:
          BrandRule: { kind: rule, input: Brand }
          BrandHandler: { kind: commandHandler, input: Brand }
          BrandEffects: { kind: eventHandler, event: BrandDone }
          BrandAfter: { kind: eventHandler, event: BrandDone }
        events:
          BrandDone: { fields: { name: string, note: string } }
        subscribers:
          - { on: BrandDone, handler: BrandEffects }
          - { on: BrandDone, handler: BrandAfter }
        """;
        File.WriteAllText(Pending.Feature, text);
    }
    public WebApplication Build(string commit = RuntimeFactory.Commit) => Pending.Build(commit);
    public HttpClient Client(WebApplication app, bool cookies = true) => Pending.Client(app, cookies);
    public static async Task<(long Record, long Request, long Assignment)> Start(HttpClient client, string name = "new")
    {
        var record = await Create(client, name); var page = await List(client);
        var item = page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("recordId").GetInt64() == record);
        return (record, item.GetProperty("requestId").GetInt64(), item.GetProperty("assignmentId").GetInt64());
    }
    public static Task<HttpResponseMessage> Post(HttpClient client, long assignment, string decision = "Approved", string? comment = "ok") =>
        client.PostAsJsonAsync($"/api/approvals/{assignment}/decision", new { decision, comment });
    public static Task<HttpResponseMessage> Raw(HttpClient client, string assignment, string body) =>
        client.PostAsync($"/api/approvals/{assignment}/decision", new StringContent(body, Encoding.UTF8, "application/json"));
    public string Snapshot(long request, long record)
    {
        using var c = Storage.Provider.Connections.Open(); using var t = Storage.Provider.BeginReadTransaction(c);
        var repo = new ApprovalRepository(Storage.Provider); var steps = repo.Steps(c, t, request);
        var assignments = steps.SelectMany(s => repo.Assignments(c, t, s.Id)).ToArray();
        var row = c.QuerySingle("SELECT status,note FROM catalogue_brand WHERE id=@record", new { record }, t);
        return JsonSerializer.Serialize(new { Request = repo.GetRequest(c, t, request), Steps = steps, Assignments = assignments,
            Audit = new ApprovalAuditWriter(Storage.Provider).ReadForRequest(c, t, request),
            Status = (string)row.status, Note = (string?)row.note, Effects = c.ExecuteScalar<int>("SELECT count(*) FROM catalogue_category", transaction: t) });
    }
    public ApprovalAuditRecord[] Audit(long request)
    {
        using var c = Storage.Provider.Connections.Open(); using var t = Storage.Provider.BeginReadTransaction(c);
        return new ApprovalAuditWriter(Storage.Provider).ReadForRequest(c, t, request).ToArray();
    }
    public void AuditFailure(bool install)
    {
        using var c = Storage.Provider.Connections.Open();
        c.Execute(install ? Storage.Postgres
            ? "CREATE FUNCTION fail_decision_audit() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.action='Completed' THEN RAISE EXCEPTION 'private audit SQL connection'; END IF; RETURN NEW; END $$; CREATE TRIGGER fail_decision_audit BEFORE INSERT ON karu_approval_audit FOR EACH ROW EXECUTE FUNCTION fail_decision_audit()"
            : "CREATE TRIGGER fail_decision_audit BEFORE INSERT ON karu_approval_audit WHEN NEW.action='Completed' BEGIN SELECT RAISE(ABORT,'private audit SQL connection'); END"
            : Storage.Postgres ? "DROP TRIGGER fail_decision_audit ON karu_approval_audit; DROP FUNCTION fail_decision_audit()" : "DROP TRIGGER fail_decision_audit");
    }
    public void Dispose() => Pending.Dispose();
}
