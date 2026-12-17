using System.Text.Json;
using Karu.Data.Query;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>add-sqlserver-provider 9.3 (design D9): <c>ApprovalErrors.Map</c> answers a <see cref="TooManyValuesException"/>
/// with 422 and the code <c>tooManyValues</c>. No list endpoint can bind more values than the SQL Server limit (a page holds
/// at most 100 rows), so this unit test covers the mapping.</summary>
public sealed class ApprovalErrorsTests
{
    [Fact]
    public async Task Too_many_values_is_422_with_the_code_and_the_message_naming_the_limit()
    {
        var result = ApprovalErrors.Map(new TooManyValuesException(2500, 2098));
        Assert.NotNull(result);

        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();
        await result.ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        var error = JsonDocument.Parse(context.Response.Body).RootElement.GetProperty("errors").EnumerateArray().Single();
        Assert.Equal(JsonValueKind.Null, error.GetProperty("field").ValueKind);
        Assert.Equal("tooManyValues", error.GetProperty("code").GetString());
        Assert.Equal("This request needs 2500 values in one database statement, but SQL Server accepts at most 2098; send fewer records or values at once.",
            error.GetProperty("message").GetString());
    }

    [Fact]
    public void Other_exceptions_are_not_mapped()
    {
        Assert.Null(ApprovalErrors.Map(new InvalidOperationException("x")));
    }
}
