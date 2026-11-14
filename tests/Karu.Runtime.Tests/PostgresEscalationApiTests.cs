namespace Karu.Runtime.Tests;

public sealed class PostgresEscalationApiTests
{
    [PostgresFact] public Task Overdue_product_escalates_and_the_escalation_approver_decides_it() => EscalationApiCases.EscalatesAndDecides(true);
    [PostgresFact] public Task Quiet_escalation_runs_leave_no_row() => EscalationApiCases.QuietRuns(true);
    [PostgresFact] public Task Failing_escalation_records_Failed_with_the_step_id_then_succeeds() => EscalationApiCases.FailingThenSucceeding(true);
}
