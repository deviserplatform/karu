namespace Karu.Runtime.Tests;

/// <summary>add-oidc-sign-in 9.2 and 9.3 on PostgreSQL: the cases of <see cref="OidcSessionCases"/> through the test provider
/// scheme over a fresh schema.</summary>
public class PostgresOidcSessionTests
{
    [PostgresFact]
    public Task Sign_in_stores_the_user_and_the_filtered_roles() => OidcSessionCases.Sign_in_stores_the_user_and_the_filtered_roles(true);

    [PostgresFact]
    public Task Same_person_twice_is_one_user_with_the_new_roles() => OidcSessionCases.Same_person_twice_is_one_user_with_the_new_roles(true);

    [PostgresFact]
    public Task Persistence_failure_issues_no_session_and_sends_the_browser_to_the_error_page() => OidcSessionCases.Persistence_failure_issues_no_session_and_sends_the_browser_to_the_error_page(true);

    [PostgresFact]
    public Task No_role_signs_in_and_data_is_forbidden() => OidcSessionCases.No_role_signs_in_and_data_is_forbidden(true);

    [PostgresFact]
    public Task Session_shows_identity_name_and_roles_and_no_dev_users() => OidcSessionCases.Session_shows_identity_name_and_roles_and_no_dev_users(true);

    [PostgresFact]
    public Task Session_cookie_is_http_only_lax_and_holds_a_key_only() => OidcSessionCases.Session_cookie_is_http_only_lax_and_holds_a_key_only(true);
}
