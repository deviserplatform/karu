using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

public sealed class ApproverResolverWireTests
{
    [Theory]
    [InlineData("[]")]
    [InlineData("[\"dev:manager.dev\",\"dev:finance.dev\"]")]
    [InlineData("[\"dev:Manager\",\"dev:manager\",\"dev:Manager\"]")]
    public void ExactRoundTrip(string approvers)
    {
        var json = "{\"contract\":\"Catalogue.AccountManagerOf\",\"kind\":\"approverResolver\",\"approvers\":" + approvers + "}";
        var result = InvocationResult.FromJson(json);
        Assert.Equal(ContractKind.ApproverResolver, result.Kind);
        Assert.Equal(json, result.ToJson());
        Assert.Equal(json, InvocationResult.ForApprovers(result.Contract, result.Approvers).ToJson());
        Assert.Null(result.Refusal);
    }

    public static IEnumerable<object[]> MalformedResults()
    {
        const string prefix = "{\"contract\":\"Catalogue.AccountManagerOf\",\"kind\":\"approverResolver\"";
        foreach (var array in new[] { "null", "{}", "\"dev:manager.dev\"", "1", "true", "[null]", "[1]", "[true]", "[{}]", "[[]]", "[\"\"]", "[\" \"]", "[\"dev:ok\",null]" })
            yield return [prefix + ",\"approvers\":" + array + "}"];
        yield return [prefix + "}"];
        foreach (var other in new[] { "\"value\":null", "\"valid\":true,\"errors\":[]", "\"valid\":false,\"errors\":[{\"field\":null,\"message\":\"no\"}]", "\"changes\":{}", "\"writes\":[]", "\"errors\":[]", "\"failure\":\"boom\"", "\"approvers\":[]", "\"unknown\":1" })
            yield return [prefix + ",\"approvers\":[]," + other + "}"];
        foreach (var other in new[] { "\"value\":null", "\"valid\":true,\"errors\":[]", "\"valid\":false,\"errors\":[{\"field\":null,\"message\":\"no\"}]", "\"changes\":{}", "\"writes\":[]" })
            yield return [prefix + "," + other + "}"];
        foreach (var kind in new[] { "calculation", "rule", "commandHandler", "eventHandler" })
            yield return ["{\"contract\":\"Catalogue.AccountManagerOf\",\"kind\":\"" + kind + "\",\"approvers\":[]}"];
        yield return ["{\"contract\":\"Catalogue.AccountManagerOf\",\"approvers\":[]}"];
        yield return ["{\"kind\":\"approverResolver\",\"approvers\":[]}"];
    }

    [Theory]
    [MemberData(nameof(MalformedResults))]
    public void MalformedVariantsAreWireErrors(string json) =>
        Assert.Throws<WireFormatException>(() => InvocationResult.FromJson(json));
}
