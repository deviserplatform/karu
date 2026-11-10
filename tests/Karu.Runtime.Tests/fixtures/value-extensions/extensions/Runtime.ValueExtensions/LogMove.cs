using Karu.Extensions.Sdk;
using Karu.Generated.Customers;

namespace Runtime.ValueExtensions;

/// <summary>Creates a MoveLog whose place is a nested value (only the city is known).</summary>
public sealed class LogMove : LogMoveEventSubscriber
{
    public override SubscriberResult Handle(CustomerMovedEvent e) =>
        SubscriberResult.Ok.Create(MoveLog.EntityName, new Dictionary<string, object?>
        {
            [MoveLog.Fields.Customer] = e.SourceId,
            [MoveLog.Fields.Place] = new AddressValue(null, e.City, null).ToParts(),
        });
}

/// <summary>Creates a MoveLog whose place has an invalid country (three letters).</summary>
public sealed class LogBadMove : LogBadMoveEventSubscriber
{
    public override SubscriberResult Handle(CustomerMovedBadlyEvent e) =>
        SubscriberResult.Ok.Create(MoveLog.EntityName, new Dictionary<string, object?>
        {
            [MoveLog.Fields.Customer] = e.SourceId,
            [MoveLog.Fields.Place] = new AddressValue("Main 1", "Berlin", "Germany").ToParts(),
        });
}
