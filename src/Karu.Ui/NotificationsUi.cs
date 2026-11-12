using Karu.Metamodel;

namespace Karu.Ui;

/// <summary>The platform page My notifications and the metadata block of the bell (design D12). Present for every caller
/// of a model with at least one notification rule; the bell hides itself on a 401.</summary>
internal static class NotificationsUi
{
    internal const string PageName = "karu.MyNotifications";

    internal static UiNotifications? Block(AppModel model) => !model.Notifications.Any() ? null
        : new UiNotifications(PageName, "/api/notifications/unread", "/api/notifications/read-all");

    internal static UiPage MyNotifications() => new()
    {
        Name = PageName, Template = "notifications", Route = "notifications",
        Title = new UiLabel("karu.pages.MyNotifications", "My notifications"),
        IsDefault = true, DataEndpoint = "/api/notifications",
    };
}
