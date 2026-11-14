namespace Karu.Metamodel.Infra;

/// <summary>The scheduled jobs and their contracts, built from <c>infra/jobs.yaml</c>. Part of the infrastructure model and
/// kept apart from <see cref="AppModel"/> like <see cref="ConnectorBindingDef"/>: the application model never names jobs.</summary>
public sealed record JobBindingDef
{
    /// <summary>The name of the built-in job that escalates overdue approval steps (a dotted platform name, never a
    /// PascalCase job name of the model).</summary>
    public const string EscalationJob = "karu.ApprovalEscalation";

    /// <summary>The Quartz cron of the built-in escalation job: once a minute.</summary>
    public const string EscalationCron = "0 * * * * ?";

    readonly IReadOnlyList<JobDef> _jobs;
    readonly IReadOnlyList<JobContractDef> _contracts;

    /// <summary>Refuses a null list. Semantic errors (an unknown contract, a bad cron, an unqualified name) are not refused
    /// here: the model rules report them (KARU710, KARU711).</summary>
    public JobBindingDef(IReadOnlyList<JobDef> jobs, IReadOnlyList<JobContractDef> contracts)
    {
        _jobs = Array.AsReadOnly((jobs ?? throw new ArgumentNullException(nameof(jobs))).ToArray());
        _contracts = Array.AsReadOnly((contracts ?? throw new ArgumentNullException(nameof(contracts))).ToArray());
    }

    /// <summary>Jobs in file order.</summary>
    public IReadOnlyList<JobDef> Jobs => _jobs;

    /// <summary>Contracts in file order.</summary>
    public IReadOnlyList<JobContractDef> Contracts => _contracts;

    /// <summary>The job of that name, or null.</summary>
    public JobDef? FindJob(string name) => _jobs.FirstOrDefault(j => j.Name == name);

    /// <summary>The contract of that name, or null.</summary>
    public JobContractDef? FindContract(string name) => _contracts.FirstOrDefault(c => c.Name == name);

    /// <summary>The binding of a model without <c>infra/jobs.yaml</c>: no jobs, no contracts.</summary>
    public static JobBindingDef Empty { get; } = new([], []);
}

/// <summary>A scheduled job: its name, Quartz cron and the name of its contract (and of the job class).</summary>
public sealed record JobDef
{
    /// <summary>Refuses an empty name, cron or contract. A cron Quartz cannot parse or a contract the file does not declare
    /// is not refused here (KARU711, KARU710).</summary>
    public JobDef(string name, string cron, string contract)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A job has a name", nameof(name));
        if (string.IsNullOrEmpty(cron)) throw new ArgumentException($"Job '{name}' has a cron schedule", nameof(cron));
        if (string.IsNullOrEmpty(contract)) throw new ArgumentException($"Job '{name}' names its contract", nameof(contract));
        Name = name; Cron = cron; Contract = contract;
    }

    public string Name { get; }
    public string Cron { get; }
    public string Contract { get; }
}

/// <summary>What a job class may use: queries and commands, written <c>Feature.Name</c> as in the file, in declaration order.</summary>
public sealed record JobContractDef
{
    readonly IReadOnlyList<string> _queries;
    readonly IReadOnlyList<string> _commands;

    public JobContractDef(string name, IReadOnlyList<string> queries, IReadOnlyList<string> commands)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A job contract has a name", nameof(name));
        Name = name;
        _queries = Array.AsReadOnly((queries ?? throw new ArgumentNullException(nameof(queries))).ToArray());
        _commands = Array.AsReadOnly((commands ?? throw new ArgumentNullException(nameof(commands))).ToArray());
    }

    public string Name { get; }
    public IReadOnlyList<string> Queries => _queries;
    public IReadOnlyList<string> Commands => _commands;
}
