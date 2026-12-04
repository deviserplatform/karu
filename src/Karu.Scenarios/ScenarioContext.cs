using System.Globalization;
using System.Collections.Concurrent;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Platform;
using Karu.Data.Query.SqlQueries;
using Karu.Data.Records;
using Karu.Data.Sqlite;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

/// <summary>Owns one migrated file-backed SQLite database and one fresh set of engine/extension collaborators.</summary>
public sealed class ScenarioContext : IDisposable
{
    readonly ScenarioPreparedSuite _suite;
    readonly List<object> _owned = [];
    readonly Dictionary<object, object> _instances = new(ReferenceEqualityComparer.Instance);
    bool _disposed;
    readonly ConcurrentQueue<PortCallLog> _portCalls = new();
    public IReadOnlyList<PortCallLog> PortCalls => _portCalls.ToArray();
    internal void ResetPortCalls() => _portCalls.Clear();
    public ScenarioCase Scenario { get; }
    public ScenarioLocation Location => ScenarioLocation.At(Scenario.Source);
    public AppModel Model => _suite.Model;
    public string Directory { get; private set; } = "";
    public string DatabaseFile => Path.Combine(Directory, "scenario.db");
    public IDialectProvider Provider { get; private set; } = null!;
    public FixedScenarioTimeProvider Clock { get; private set; } = null!;
    public IExtensionInvoker Invoker { get; private set; } = null!;
    public PortGateway Gateway { get; private set; } = null!;
    public PlatformUserStore Users { get; private set; } = null!;
    public PlatformUserDirectory UserDirectory { get; private set; } = null!;
    public ApprovalRuntimeContext Approvals { get; private set; } = null!;
    public IReadOnlyList<ScenarioIdentity> Identities { get; private set; } = [];
    public RecordService Records { get; private set; } = null!;
    public CommandService Commands { get; private set; } = null!;
    public ApprovalDecisionService Decisions { get; private set; } = null!;

    ScenarioContext(ScenarioPreparedSuite suite, ScenarioCase scenario) { _suite = suite; Scenario = scenario; }

    internal static ScenarioContext Create(ScenarioPreparedSuite suite, ScenarioCase scenario, Func<IExtensionInvoker, IExtensionInvoker>? decorate)
    {
        var context = new ScenarioContext(suite, scenario);
        try { context.Initialize(decorate); return context; }
        catch (Exception error)
        {
            var failure = error as ScenarioFailure ?? new ScenarioFailure(ScenarioPhase.Setup,
                new(context.Location, "successful scenario context preparation", "Scenario context preparation failed."));
            try { context.Dispose(); }
            catch { throw new ScenarioFailure(failure.Phase, failure.Problem with { Actual = failure.Problem.Actual + " Resource cleanup also failed." }); }
            throw failure;
        }
    }

    void Initialize(Func<IExtensionInvoker, IExtensionInvoker>? decorate)
    {
        var now = Scenario.Now == null ? (DateTimeOffset?)null : DateTimeOffset.Parse(Scenario.Now.Text, CultureInfo.InvariantCulture, DateTimeStyles.None);
        Clock = new FixedScenarioTimeProvider(now);
        Directory = System.IO.Directory.CreateTempSubdirectory("karu-scenario-case-").FullName;
        // Deliberately never call DataSources.Select or consult deployment datasource/database environment variables.
        Provider = new SqliteProvider(DatabaseFile);
        _owned.Add(Provider);
        Provider.RegisterTypeHandlers();
        var scripts = Path.Combine(_suite.Loaded.Root, "migrations", "sqlite");
        var snapshot = Path.Combine(_suite.Loaded.Root, "migrations", ModelSnapshot.FileName);
        // A model with only mapped entities needs no migrations folder (design D14); a managed entity still does.
        var mappedOnly = MappedEntities.OnlyMapped(Model);
        if (!mappedOnly)
        {
            if (!System.IO.Directory.Exists(scripts) || ScriptFiles.List(scripts).Count == 0)
                Fail("Committed SQLite migrations are required; the runner never generates application schema.", "migrations/sqlite");
            if (!File.Exists(snapshot)) Fail("The committed model snapshot is missing.", "migrations/" + ModelSnapshot.FileName);
        }
        // Mapped tables come from their mapping, in reference order, before any migration (design D14).
        try
        {
            using var connection = Provider.Connections.Open();
            MappedFixture.Create(Model, Provider, connection);
        }
        catch (System.Data.Common.DbException)
        {
            Fail("The mapped tables could not be created in the scenario database.", "infra/storage");
        }
        var migrated = new MigrationRunner(Provider).Migrate(scripts, DatabaseFile, "scenario", mappedOnly);
        if (migrated.Failure is { } failure)
            Fail(failure.Kind == MigrationFailureKind.Unreviewed ? failure.Message : $"SQLite migration '{failure.Script}' failed.",
                string.IsNullOrEmpty(failure.Script) ? "migrations/sqlite" : "migrations/sqlite/" + failure.Script);
        var problems = MigrationStatus.Check(Provider, DatabaseFile, scripts, snapshot, ModelSnapshot.From(Model.Entities), "scenario", Model);
        if (problems.Count > 0) Fail(string.Join(" ", problems.Select(p => p.Message)).Replace(Directory, "<private SQLite>", StringComparison.Ordinal),
            problems.Any(p => p.Kind == MigrationProblemKind.MappedSchema) ? "infra/storage" : "migrations/" + ModelSnapshot.FileName);
        var columns = SqlColumnCheck.Check(Provider, Model);
        if (columns.FirstOrDefault() is { } column)
            Fail($"SQL query '{column.Query.QualifiedName}' could not be prepared with its declared columns.", column.File, column.Line ?? 1);
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((connection, transaction) =>
            new PlatformRegistrySynchronizer(Provider).Synchronize(Model, connection, transaction, _suite.Build.Notifications.Channels.Select(c => c.Name).ToArray()));

        // Matching and assembly loading happened once; instance state belongs to this case, not another case.
        var contracts = _suite.Extensions.Contracts.Select(c => new BoundContract(c.Schema, Create(c.Implementation))).ToArray();
        var adapters = _suite.Extensions.Ports.ToDictionary(p => p.Key,
            p => p.Value with { Instance = (PortAdapter)Create(p.Value.Instance) }, StringComparer.Ordinal);
        Gateway = _suite.Connectors.Gateway(Model, _suite.Build.Connectors, adapters, call => _portCalls.Enqueue(call));
        _owned.Add(Gateway);
        var invoker = new InProcessInvoker(contracts, Gateway);
        Invoker = decorate?.Invoke(invoker) ?? invoker;
        _owned.Add(Invoker);
        Users = new PlatformUserStore(Provider, Clock);
        UserDirectory = new PlatformUserDirectory(Provider, Users);
        Identities = ScenarioIdentity.Provision(Model, _suite.Build.Identity, Scenario, Users);
        Approvals = new ApprovalRuntimeContext(Users, UserDirectory, _suite.ModelCommit,
            name => Identities.FirstOrDefault(i => i.Name == name)?.Subject ?? ScenarioIdentity.DevSubject(name), _suite.Build.Notifications);
        Records = new RecordService(Provider, Model, Invoker, Approvals, Clock);
        Commands = new CommandService(Provider, Model, Clock, Invoker, Approvals);
        Decisions = new ApprovalDecisionService(Provider, Model, Approvals, Invoker, Clock);
    }

    object Create(object prototype)
    {
        if (_instances.TryGetValue(prototype, out var existing)) return existing;
        var value = Activator.CreateInstance(prototype.GetType()) ?? throw new InvalidOperationException("The matched extension could not be instantiated.");
        _owned.Add(value);
        _instances.Add(prototype, value);
        return value;
    }

    void Fail(string actual, string? file = null, int line = 1) => throw new ScenarioFailure(ScenarioPhase.Setup,
        new(file == null ? Location : new ScenarioLocation(file, line, 1), "successful scenario setup", _suite.Connectors.Redactor.Redact(actual)));

    public Caller CallerFor(Karu.Model.Scenarios.ScenarioIdentity identity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var subject = identity.User is { } user ? ScenarioIdentity.DevSubject(user.Text) : ScenarioIdentity.RoleSubject(identity.Role!.Text);
        return Identities.FirstOrDefault(i => i.Subject == subject)?.Caller
            ?? throw new ScenarioFailure(ScenarioPhase.Action, new(ScenarioLocation.At(identity.Source), "a provisioned scenario actor", "Scenario actor was not provisioned."));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var clean = ScenarioResources.Dispose(_owned);
        _owned.Clear();
        _instances.Clear();
        try { if (Directory.Length > 0 && System.IO.Directory.Exists(Directory)) System.IO.Directory.Delete(Directory, recursive: true); }
        catch { clean = false; }
        _suite.Release(this);
        if (!clean) throw new ScenarioFailure(ScenarioPhase.Cleanup, new(Location, "released scenario resources and private database", "Scenario resource cleanup failed."));
    }
}
