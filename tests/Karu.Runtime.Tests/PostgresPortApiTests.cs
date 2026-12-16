namespace Karu.Runtime.Tests;

/// <summary>
/// add-connector-ports "Rollback on PostgreSQL" and the cases of <see cref="PortApiTests"/> on a fresh PostgreSQL schema
/// (<c>--datasource postgres</c>). Every test runs alone (the assembly disables parallelism), and a port call holds the
/// write transaction for at most the binding's one second.
/// </summary>
public sealed class PostgresPortApiTests
{
    [PostgresFact]
    public Task Handler_calls_its_port_and_the_stored_tax_number_is_the_registrys_form() => PortApiCases.Handler_calls_its_port_and_the_stored_tax_number_is_the_registrys_form(true);

    [PostgresFact]
    public Task Handler_answer_the_registry_refuses_is_422_and_nothing_is_stored() => PortApiCases.Handler_answer_the_registry_refuses_is_422_and_nothing_is_stored(true);

    [PostgresFact]
    public Task Throwing_adapter_is_502_portFailed_with_the_secret_redacted_in_the_log_line() => PortApiCases.Throwing_adapter_is_502_portFailed_with_the_secret_redacted_in_the_log_line(true);

    [PostgresFact]
    public Task Slow_adapter_is_502_within_about_the_one_second_timeout_and_nothing_is_saved() => PortApiCases.Slow_adapter_is_502_within_about_the_one_second_timeout_and_nothing_is_saved(true);

    [PostgresFact]
    public Task Handler_turns_a_port_failure_into_a_422_refusal() => PortApiCases.Handler_turns_a_port_failure_into_a_422_refusal(true);

    [PostgresFact]
    public Task Port_the_contract_does_not_use_is_500_extensionFailed_naming_the_handler_and_the_port_in_the_log() => PortApiCases.Port_the_contract_does_not_use_is_500_extensionFailed_naming_the_handler_and_the_port_in_the_log(true);

    [PostgresFact]
    public Task Port_call_in_a_write_made_by_an_event_subscriber_is_500_extensionFailed_and_the_lead_is_not_saved() => PortApiCases.Port_call_in_a_write_made_by_an_event_subscriber_is_500_extensionFailed_and_the_lead_is_not_saved(true);

    [PostgresFact]
    public Task Model_without_port_calls_in_the_request_has_no_port_log_line() => PortApiCases.Model_without_port_calls_in_the_request_has_no_port_log_line(true);

    [PostgresFact]
    public Task Approval_decision_whose_completion_command_calls_a_failing_port_is_502_and_the_decision_is_not_stored() => ApprovalPortCases.PortFails(true);

    [PostgresFact]
    public Task Approval_decision_whose_completion_command_calls_its_port_completes_the_record() => ApprovalPortCases.PortSucceeds(true);
}
