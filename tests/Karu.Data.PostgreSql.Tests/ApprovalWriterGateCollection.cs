namespace Karu.Data.PostgreSql.Tests;

// The production advisory key is database-wide, not scoped by these tests' per-test schemas.
// A test holding it for the five-second timeout must not race another gate-owning test class.
[CollectionDefinition("Approval writer gate", DisableParallelization = true)]
public sealed class ApprovalWriterGateCollection;
