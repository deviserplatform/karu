# Connectors and jobs

Most applications talk to other systems and do some work on a timer. Karu splits both into a part the business owns and a part operations owns. A **port** in the application model says *what* the application needs from an outside service, such as "verify a tax number". A **binding** in `infra/connectors.yaml` says *which* C# adapter does it and where its URL and key come from. A **scheduled job** in `infra/jobs.yaml` says when a C# class runs and which queries and commands it may use. This page shows both, with the `samples/backoffice` tax registry and nightly premium refresh. It assumes you have set up an extension project as described in [Extensions](extensions.md).

## Ports: declare what you need

A feature declares a port under `ports:`. Each operation has typed `input` and `output` fields. From `customers.app.yaml`:

```yaml
ports:
  TaxRegistry:
    kind: connector
    operations:
      Verify: { input: { taxNumber: string, country: string }, output: { valid: bool, taxNumber: string } }

contracts:
  CheckTaxNumber: { kind: commandHandler, input: Customer, uses: [TaxRegistry] }

commands:
  VerifyTaxNumber:
    on: Customer
    availableWhen: { segment: Business }
    handler: CheckTaxNumber
```

- `kind` is always `connector`, and a port needs at least one operation.
- Field types are `string`, `int`, `decimal`, `bool`, `date`, `datetime`, or a value object (`Address`, or `Customers.Address` from another feature). Entities, enums and references are not allowed (KARU929).
- Only a `commandHandler` contract may list ports, in `uses:`. A port of another feature is written `Feature.Port`. A wrong name is KARU930.

The feature file never names an adapter, a URL or a key. It shows which outside services the feature depends on, and nothing else. [ADR 0026](../../adr/0026-connector-ports-in-application-model.md) explains why.

## Call the port from a handler

A handler that uses ports overrides the `Handle` method that takes a `HandlerContext`, and asks it for the port by name:

```csharp
public sealed class CheckTaxNumber : CheckTaxNumberCommandHandler
{
    public override HandlerResult Handle(Customer record, VerifyTaxNumberInput input, HandlerContext context)
    {
        if (string.IsNullOrWhiteSpace(record.TaxNumber)) return HandlerResult.Fail("taxNumber", "Enter a tax number first.");
        try
        {
            var answer = context.Port("TaxRegistry").Call("Verify", new Dictionary<string, object?>
            {
                ["taxNumber"] = record.TaxNumber,
                ["country"] = record.Billing.Country,
            });
            return answer.Get<bool>("valid")
                ? HandlerResult.Ok.Set("taxNumber", answer.Get<string?>("taxNumber"))
                : HandlerResult.Fail("taxNumber", "The tax registry does not know this tax number.");
        }
        catch (PortException)
        {
            return HandlerResult.Fail(null, "The tax registry is not reachable; try again later.");
        }
    }
}
```

The call runs inside the command's database transaction and blocks until it returns. Keep this in mind:

- **A failed call** (a timeout or an exception in the adapter) throws `PortException`. Catch it to refuse with your own message (422). If you do not catch it, nothing is saved and the answer is 502 `portFailed`.
- **The outside effect is not rolled back.** If the command fails after a successful call, the database rolls back but the other system does not. Prefer calls that only read or check, send the idempotency key, and make an irreversible call last.
- **Karu never retries a call.**
- Only command handlers call ports. A command that an event subscriber runs may not call a port.

## Adapters: say how it is done

An adapter is a class that derives from `PortAdapter` and has one public method per operation. The method takes an input type and a `PortCallContext` and returns a task of the output type. The input and output types have one property per declared field, in PascalCase:

```csharp
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Karu.Extensions.Sdk;

public sealed record TaxNumberQuery(string? TaxNumber, string? Country);
public sealed record TaxNumberCheck(bool? Valid, string? TaxNumber);

[PortSetting("baseUrl")]
[PortSetting("apiKey")]
public sealed class HttpTaxRegistry : PortAdapter
{
    public async Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
    {
        var url = context.Settings["baseUrl"].TrimEnd('/') + "/verify";
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(input) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.Settings["apiKey"]);
        request.Headers.Add("Idempotency-Key", context.IdempotencyKey);
        using var response = await context.Http.SendAsync(request, context.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TaxNumberCheck>(context.CancellationToken))!;
    }
}
```

- Declare every setting the adapter reads with `[PortSetting("key")]`. It cannot read any other.
- Use `context.Http`: it already has the binding's timeout. Pass `context.CancellationToken` on.
- Send `context.IdempotencyKey` to the service. It is unique for every call.
- The sample also has `FakeTaxRegistry`, an adapter with the same operation that needs no network and no settings. Use a fake like it in development and scenario tests.

`karu validate` checks the adapter against the port: a missing operation or a property of the wrong type is KARU932 at the class.

## Bind the port

`infra/connectors.yaml` binds each used port, by its qualified name, to one adapter:

```yaml
bindings:
  Customers.TaxRegistry:
    adapter: FakeTaxRegistry           # development; HttpTaxRegistry calls a real registry
    timeout: PT5S
    settings:
      baseUrl: { setting: "TaxRegistry:BaseUrl" }
      apiKey:  { secret: TAX_REGISTRY_API_KEY }
```

| Key | Meaning |
| --- | --- |
| `Feature.Port` | The binding key: the qualified port name. An unknown or unqualified name is KARU708. |
| `adapter` | The simple class name of a `PortAdapter` in an extension project. A missing or duplicate class is KARU931. |
| `timeout` | ISO 8601 seconds from `PT1S` to `PT30S`. Default `PT5S`. The call holds the transaction, so it stays short. |
| `settings` | One entry per `[PortSetting]` the adapter declares. A missing one is KARU931. |

Every port that a contract `uses` must be bound (KARU708). To switch from the fake to the real registry, change `adapter:` to `HttpTaxRegistry`. The binding already lists both settings.

## Settings and secrets

A settings value is never written in YAML. It is a reference, in one of two forms:

| Form | Example | Read from |
| --- | --- | --- |
| `{ setting: <Key> }` | `{ setting: "TaxRegistry:BaseUrl" }` | the runtime's .NET configuration: command line, environment variables (`TaxRegistry__BaseUrl`), app settings and, in Development, user secrets |
| `{ secret: <NAME> }` | `{ secret: TAX_REGISTRY_API_KEY }` | the environment variable and, in Development only, the user secrets store `karu-<app name>` |

Use `setting` for things like URLs, and `secret` for keys and passwords. In development, store a secret with:

```bash
dotnet user-secrets set TAX_REGISTRY_API_KEY <value> --id karu-backoffice
```

`backoffice` is the `name` in `app.yaml`. On a server, set the environment variable (see [Configuration](../host/configuration.md)).

When values are checked:

- `karu validate` checks only the syntax. It never reads a value, so a model validates without them.
- The runtime reads, at startup, only the settings the bound adapter declares. A fake adapter with no settings needs no value.
- A missing or empty value stops the start with exit 2 and one KARU709 per missing value, for example:

  ```text
  infra/connectors.yaml:9:25: error KARU709: Customers.TaxRegistry needs 'apiKey' from the environment variable TAX_REGISTRY_API_KEY, which is not set; set it in the environment, or in Development run dotnet user-secrets set TAX_REGISTRY_API_KEY <value> --id karu-backoffice.
  ```

Karu never prints a resolved value: not in logs, error answers, diagnostics or the audit trail. Do not log values in your adapter either.

## Scheduled jobs

A job is a C# class that derives from `ScheduledJob`. `infra/jobs.yaml` gives it a schedule and lists what it may use:

```yaml
jobs:
  NightlyPremiumRefresh:
    schedule: { cron: '0 0 2 * * ?' }   # 02:00 UTC daily
    contract: RefreshPremiumFlags
contracts:
  RefreshPremiumFlags:
    kind: job
    queries: [Catalogue.ActiveProducts]
    commands: [Catalogue.RefreshPremium]
```

| Key | Meaning |
| --- | --- |
| `jobs.<Name>.schedule.cron` | A Quartz cron expression. It starts with a **seconds** field and is read in **UTC**. `0 0 2 * * ?` is 02:00:00 UTC every day. An invalid expression is KARU711. |
| `jobs.<Name>.contract` | The job contract to run. |
| `contracts.<Name>.kind` | Always `job`. The contract name is also the class name. A missing class is KARU933. |
| `contracts.<Name>.queries` | Named YAML queries the job may read, written `Feature.Name`. They cannot have required parameters, and SQL queries are not allowed. |
| `contracts.<Name>.commands` | Custom commands the job may run, written `Feature.Name`. Each must have exactly `[System]` permission and must not complete an approval. |

Problems with the lists are KARU710. In the feature, the command is a normal custom command with `[System]` permission:

```yaml
commands:
  RefreshPremium:
    on: Product
    handler: RecalculatePremium

permissions:
  RefreshPremium: [System]
```

The class reads pages of a query and runs commands through its `JobContext`:

```csharp
public sealed class RefreshPremiumFlags : ScheduledJob
{
    public override Task Run(JobContext context)
    {
        for (var page = 1; ; page++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var rows = context.Query("Catalogue.ActiveProducts", page, 100).Rows;
            foreach (var row in rows)
                context.Run("Catalogue.RefreshPremium", row.Id);
            if (rows.Count < 100) break;
        }
        return Task.CompletedTask;
    }
}
```

How jobs run:

- **As System.** Each command runs in its own transaction, with availability, rules, handlers, audit, events and notifications as for any command. A refused command is a result (`Ok` is false), not an exception.
- **Listed names only.** Reading a query or running a command the contract does not list fails the run.
- **A new instance per run.** A job keeps no state between runs.
- **No overlap and no catch-up.** A job never runs while its previous run is still going. A run missed while the runtime was down is not made up.
- **History.** Every run is a row in `karu_job_run` with its start, finish, status and, for a failed run, a short error summary. A failed run does not stop later runs.

The runtime starts the scheduler only when the model has a job (or an approval step that escalates). `karu test` never runs jobs; test a job with `ExtensionTestHost.JobContext` (see [Extensions](extensions.md#unit-tests)). [ADR 0013](../../adr/0013-job-scheduler-quartz.md) explains the choice of Quartz.

## Testing

- Unit-test a handler with a fake port: `host.Fake("Customers.TaxRegistry").On("Verify", _ => new() { ["valid"] = true, ["taxNumber"] = "DE123456789" })`, then pass it to `host.Handle(...)`. `Fails("Verify", PortFailureKind.TimedOut)` simulates a failure.
- Unit-test a real adapter against a local stub server with `host.Adapter(port, new HttpTaxRegistry(), settings, timeout)`. Use made-up keys, never real secrets.
- [Scenario tests](scenario-tests.md) call whatever adapter `infra/connectors.yaml` binds. Bind a fake while you run them: a real adapter's effects are not rolled back.

The [extension SDK reference](../../../src/Karu.Extensions.Sdk/README.md#ports) has the full port, adapter and job API.
