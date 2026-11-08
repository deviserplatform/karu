using Karu.Extensions.Sdk;
using Karu.Generated.Catalogue;

namespace Catalogue.Extensions;

/// <summary>The onRejected completion of ProductApproval (RejectPublication, permission [System]). It changes nothing:
/// the product stays Draft and the platform approval audit is the record of the rejection and its reason.</summary>
public sealed class RecordRejection : RecordRejectionCommandHandler
{
    public override HandlerResult Handle(Product record, RejectPublicationInput input) => HandlerResult.Ok;
}
