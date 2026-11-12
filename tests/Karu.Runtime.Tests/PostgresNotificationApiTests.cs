namespace Karu.Runtime.Tests;

public sealed class PostgresNotificationApiTests
{
    [PostgresFact] public Task Private_list() => NotificationApiCases.PrivateList(true);
    [PostgresFact] public Task Not_signed_in_is_401_before_everything() => NotificationApiCases.NotSignedIn(true);
    [PostgresFact] public Task Parameters_are_checked() => NotificationApiCases.Parameters(true);
    [PostgresFact] public Task Unread_count_and_record_links() => NotificationApiCases.UnreadAndLinks(true);
    [PostgresFact] public Task Marking_one_and_all() => NotificationApiCases.Marking(true);
    [PostgresFact] public Task Template_changed_later_keeps_the_stored_text() => NotificationApiCases.TemplateChangedLater(true);
    [PostgresFact] public Task Metadata_carries_the_block_and_page() => NotificationApiCases.Metadata(true);
    [PostgresFact] public Task Metadata_without_rules_has_neither() => NotificationApiCases.WithoutRules(true);
}
