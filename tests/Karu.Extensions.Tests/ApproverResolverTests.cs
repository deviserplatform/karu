using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

public sealed class ApproverResolverTests
{
    const string Contract = "Catalogue.AccountManagerOf";
    static ContractSchema Schema => new(Contract, ContractKind.ApproverResolver, TestSchemas.Product, null);

    [Fact]
    public async Task ResolverReadsLiveComputedFieldsThroughTheExistingChannel()
    {
        IExtensionInvoker invoker = new InProcessInvoker([new(Schema, new SelectApprovers())]);
        var result = await invoker.InvokeAsync(Contract, TestSchemas.Json("""{"id":7,"premium":true}"""));
        Assert.Null(result.Failure);
        Assert.Equal("""{"contract":"Catalogue.AccountManagerOf","kind":"approverResolver","approvers":["dev:manager.dev","dev:finance.dev"]}""", result.ToJson());
        Assert.Equal(result.ToJson(), InvocationResult.FromJson(result.ToJson()).ToJson());
        Assert.Null(result.Value);
        Assert.Null(result.Valid);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Changes);
        Assert.Empty(result.Writes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public async Task BlankSubjectsBecomeContractFailures(string? subject)
    {
        IExtensionInvoker invoker = new InProcessInvoker([new(Schema, new ReturnsSubjects([subject!]))]);
        var result = await invoker.InvokeAsync(Contract, TestSchemas.Json("{}"));
        Assert.NotNull(result.Failure);
        Assert.StartsWith($"Contract '{Contract}' failed: ", result.Failure);
        Assert.Equal(ContractKind.ApproverResolver, result.Kind);
        Assert.Empty(result.Approvers);
        Assert.Equal(result.ToJson(), InvocationResult.FromJson(result.ToJson()).ToJson());
        Assert.Throws<ArgumentException>(() => InvocationResult.ForApprovers(Contract, [subject!]));
        Assert.Throws<WireFormatException>(() => InvocationResult.FromJson(
            "{\"contract\":\"Catalogue.AccountManagerOf\",\"kind\":\"approverResolver\",\"approvers\":[" +
            System.Text.Json.JsonSerializer.Serialize(subject) + "]}"));
    }

    [Fact]
    public async Task EmptyResultsAreValidAndOrderCaseAndDuplicatesArePreservedWithoutProvisioning()
    {
        foreach (string[] subjects in new[] { Array.Empty<string>(), new[] { "dev:Unknown", "dev:unknown", "dev:Unknown", " dev: exact " } })
        {
            var result = await new InProcessInvoker([new(Schema, new ReturnsSubjects(subjects))])
                .InvokeAsync(Contract, TestSchemas.Json("{}"));
            Assert.Null(result.Failure);
            Assert.Equal(subjects, result.Approvers);
            Assert.Equal(subjects, InvocationResult.FromJson(result.ToJson()).Approvers);
        }
    }

    [Fact]
    public void ApproversAreADefensiveReadOnlySnapshot()
    {
        var subjects = new List<string> { "dev:manager.dev" };
        var result = InvocationResult.ForApprovers(Contract, subjects);
        subjects[0] = "dev:changed";
        Assert.Equal("dev:manager.dev", Assert.Single(result.Approvers));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)result.Approvers)[0] = "dev:changed");
    }

    [Theory]
    [InlineData("{}", "boom")]
    [InlineData("{\"prise\":3}", "prise")]
    [InlineData("{\"premium\":3}", "premium")]
    [InlineData("[]", "object")]
    public async Task ExceptionsAndBadInputsUseTheExistingFailureChannel(string input, string message)
    {
        var result = await new InProcessInvoker([new(Schema, new ThrowsResolver())])
            .InvokeAsync(Contract, TestSchemas.Json(input));
        Assert.StartsWith($"Contract '{Contract}' failed: ", result.Failure);
        Assert.Contains(message, result.Failure);
        Assert.Equal(ContractKind.ApproverResolver, result.Kind);
        Assert.Equal(result.ToJson(), InvocationResult.FromJson(result.ToJson()).ToJson());
    }

    [Fact]
    public async Task NullListsFailAndCancellationRemainsCancellation()
    {
        Assert.Throws<ArgumentNullException>(() => InvocationResult.ForApprovers(Contract, null!));
        var invoker = new InProcessInvoker([new(Schema, new ReturnsSubjects(null!))]);
        var result = await invoker.InvokeAsync(Contract, TestSchemas.Json("{}"));
        Assert.StartsWith($"Contract '{Contract}' failed: ", result.Failure);
        using var ct = new CancellationTokenSource();
        ct.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invoker.InvokeAsync(Contract, TestSchemas.Json("{}"), ct.Token));
    }

    [Fact]
    public void SchemaAndBindingRejectOtherKindsAndPayloads()
    {
        Assert.Throws<ArgumentException>(() => new ContractSchema(Contract, ContractKind.ApproverResolver, TestSchemas.Product, FieldKind.String));
        Assert.Throws<ArgumentException>(() => new ContractSchema(Contract, ContractKind.ApproverResolver, TestSchemas.Product, null,
            commands: new Dictionary<string, EntitySchema>()));
        Assert.Throws<ArgumentException>(() => new ContractSchema(Contract, ContractKind.ApproverResolver, TestSchemas.Product, null,
            targets: TestSchemas.CatalogueTargets));
        Assert.Contains(nameof(IApproverResolver), Assert.Throws<ArgumentException>(() => new BoundContract(Schema, new object())).Message);
    }

    sealed class ReturnsSubjects(IReadOnlyList<string> subjects) : ApproverResolver
    {
        public override IReadOnlyList<string> Resolve(EntityRecord record) => subjects;
    }

    sealed class ThrowsResolver : ApproverResolver
    {
        public override IReadOnlyList<string> Resolve(EntityRecord record) => throw new InvalidOperationException("boom");
    }

    sealed class SelectApprovers : ApproverResolver
    {
        public override IReadOnlyList<string> Resolve(EntityRecord record) =>
            record.Id == 7 && record.Get<bool>("premium") ? ["dev:manager.dev", "dev:finance.dev"] : [];
    }
}
