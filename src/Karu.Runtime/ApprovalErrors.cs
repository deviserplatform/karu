using Karu.Data.Approvals;
using Karu.Data.Query;
using Karu.Data.Records;

namespace Karu.Runtime;

/// <summary>One error contract for approval work reached through any root record/command path. Services have already
/// unwound their root transaction before this is called. Internal storage diagnostics never enter response bodies.</summary>
internal static class ApprovalErrors
{
    public static IResult? Map(Exception error) => error switch
    {
        ApprovalDecisionException decision => ApiEndpoints.Errors(decision.Error switch
        {
            ApprovalDecisionError.Unauthenticated => StatusCodes.Status401Unauthorized,
            ApprovalDecisionError.NotFound => StatusCodes.Status404NotFound,
            ApprovalDecisionError.Forbidden => StatusCodes.Status403Forbidden,
            ApprovalDecisionError.Conflict or ApprovalDecisionError.ModelChanged => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity,
        }, [new FieldError(decision.Field, decision.Code, decision.Message)]),
        ApprovalUnavailableException unavailable => ApiEndpoints.Errors(StatusCodes.Status422UnprocessableEntity,
            [new FieldError(null, "approvalUnavailable", unavailable.Message)]),
        ApprovalBusyException busy => ApiEndpoints.Errors(StatusCodes.Status503ServiceUnavailable,
            [new FieldError(null, busy.Code, busy.Message)]),
        ApprovalFailedException failed => ApiEndpoints.Errors(StatusCodes.Status500InternalServerError,
            [new FieldError(null, "approvalFailed", failed.Message)]),
        ApprovalCompletionException refused => ApiEndpoints.Errors(refused.Status switch
        {
            ApprovalCompletionStatus.Invalid => StatusCodes.Status422UnprocessableEntity,
            ApprovalCompletionStatus.NotFound => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status409Conflict,
        }, refused.Errors),
        TooManyValuesException tooMany => ApiEndpoints.Errors(StatusCodes.Status422UnprocessableEntity,
            [new FieldError(null, "tooManyValues", tooMany.Message)]),
        PortFailedException failed => ApiEndpoints.PortFailed(failed),
        _ => null
    };
}
