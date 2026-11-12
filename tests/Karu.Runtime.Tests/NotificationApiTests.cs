namespace Karu.Runtime.Tests;

public sealed class NotificationApiTests
{
    [Fact] public Task Private_list() => NotificationApiCases.PrivateList(false);
    [Fact] public Task Not_signed_in_is_401_before_everything() => NotificationApiCases.NotSignedIn(false);
    [Fact] public Task Parameters_are_checked() => NotificationApiCases.Parameters(false);
    [Fact] public Task Unread_count_and_record_links() => NotificationApiCases.UnreadAndLinks(false);
    [Fact] public Task Marking_one_and_all() => NotificationApiCases.Marking(false);
    [Fact] public Task Template_changed_later_keeps_the_stored_text() => NotificationApiCases.TemplateChangedLater(false);
    [Fact] public Task Metadata_carries_the_block_and_page() => NotificationApiCases.Metadata(false);
    [Fact] public Task Metadata_without_rules_has_neither() => NotificationApiCases.WithoutRules(false);
}
