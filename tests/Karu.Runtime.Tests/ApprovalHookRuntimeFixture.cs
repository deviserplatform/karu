using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Karu.Data.Dialect;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;

namespace Karu.Runtime.Tests;

/// <summary>Independent migrated approval model, never the shared sample. Every connection variable/model/DB is
/// fixture-owned; runtime reloads share only this fixture's database to exercise real old-commit cancellation.</summary>
internal sealed class ApprovalHookRuntimeFixture : IDisposable
{
    private readonly PgSchema? schema;
    private readonly string connectionVariable = TestSupport.NewConnectionVariable();
    public string Root { get; }
    public IDialectProvider Provider { get; }
    public bool Postgres => schema is not null;

    public ApprovalHookRuntimeFixture(bool postgres, string role = "Manager", bool skipped = false,
        bool required = false, bool unavailable = false)
    {
        if (postgres) schema = new PgSchema();
        Root = TestSupport.CopyFixture("catalogue-access", root =>
        {
            if (postgres)
            {
                var sources = Path.Combine(root, "infra/datasources.yaml"); var declarations = File.ReadAllText(sources);
                if (declarations.Contains("postgres:")) File.WriteAllText(sources, declarations.Replace("KARU_POSTGRES_CONNECTION", connectionVariable));
                else TestSupport.AddPostgresDataSource(root, connectionVariable);
            }
            var feature = Path.Combine(root, "features/catalogue/catalogue.app.yaml");
            var text = File.ReadAllText(feature);
            const string brand = "  Brand:\n    fields:\n      name: { type: string, required: true, unique: true, max: 100 }";
            Assert.Contains(brand, text);
            text = text.Replace(brand, brand + "\n      status: { type: enum, values: [Draft, Active], required: true, default: Draft }\n      note: { type: string, max: 2000 }");
            const string permission = "Brand:    { read: [Sales, Manager], create: [Manager], update: [Manager] }";
            Assert.Contains(permission, text);
            text = text.Replace(permission, "Brand:    { read: [Sales, Manager], create: [Manager], update: [Manager], delete: [Manager] }");
            text += "\n  CompleteBrand: [System]\n  RejectBrand: [System]\n  ExitBrand: [Manager]\n  ReenterBrand: [Manager]\n";
            text += """

            stateMachines:
              Brand.status:
                Draft: [Active]
                Active: [Draft]
            commands:
              CompleteBrand:
                on: Brand
                transition: { from: Draft, to: Active }
                input:
                  reason: { type: string, max: 2000, required: REQUIRED }
                sets: { note: $input.reason }
              RejectBrand:
                on: Brand
                input: { reason: { type: string, max: 2000 } }
                sets: { note: $input.reason }
              ExitBrand:
                on: Brand
                transition: { from: Draft, to: Active }
              ReenterBrand:
                on: Brand
                transition: { from: Active, to: Draft }
            approvals:
              ReviewBrand:
                on: Brand
                trigger: { enters: Draft }
                steps:
                  - name: Review
                    approvers: { role: ROLE }
                    rule: any
                    WHEN
                onApproved: { command: CompleteBrand, input: { reason: $comment } }
                onRejected: { command: RejectBrand, input: { reason: $comment } }
            """.Replace("REQUIRED", required ? "true" : "false").Replace("ROLE", role)
                .Replace("WHEN", skipped ? "when: { field: name, op: eq, value: never }" : "");
            if (unavailable) text = text.Replace("    input:\n      reason:", "    availableWhen: { name: never }\n    input:\n      reason:");
            File.WriteAllText(feature, text);
            // These are generated copies, not committed snapshot/script changes.
            var migrations = Path.Combine(root, "migrations"); if (Directory.Exists(migrations)) Directory.Delete(migrations, true);
        });
        Provider = postgres ? new PostgreSqlProvider(schema!.ConnectionString) : new SqliteProvider(TestSupport.DatabaseOf(Root));
        Provider.RegisterTypeHandlers();
        if (postgres) TestSupport.MigratePostgres(Root, schema!.ConnectionString); else TestSupport.Migrate(Root);
    }

    public WebApplication Build(string commit = RuntimeFactory.Commit) => RuntimeHost.Build(new(Root, DataSource: Postgres ? "postgres" : null),
        TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
        name => name == connectionVariable ? schema?.ConnectionString : name == "KARU_MODEL_COMMIT" ? commit : null);
    public void RemoveDefinitions()
    {
        var path = Path.Combine(Root, "features/catalogue/catalogue.app.yaml"); var text = File.ReadAllText(path);
        var start = text.IndexOf("\napprovals:", StringComparison.Ordinal); Assert.True(start > 0); File.WriteAllText(path, text[..start]);
    }
    public void Dispose()
    {
        (Provider as IDisposable)?.Dispose(); schema?.Dispose(); Directory.Delete(Path.GetDirectoryName(Root)!, true);
    }
}
