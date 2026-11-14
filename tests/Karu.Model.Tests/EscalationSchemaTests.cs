using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>Schema part of add-jobs-and-escalation group 1: the approval step's <c>escalate</c> (design D2).</summary>
public class EscalationSchemaTests
{
    const string Approval = """
        approvals:
          ProductApproval:
            on: Product
            trigger: { enters: Draft }
            steps:
              - name: ManagerReview
                approvers: { role: Manager }
                rule: any
                escalate: { after: P2D, to: { role: Admin } }
            onApproved: PublishProduct
            onRejected: RejectProduct
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, "approval.app.yaml", diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, SchemaCheck.App));
        return diagnostics;
    }

    static (int Line, int Col) At(string text, string token)
    {
        var offset = text.IndexOf(token, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    [Fact]
    public void Escalate_with_after_and_role_passes_the_schema() => Assert.Empty(Check(Approval));

    [Theory]
    [InlineData("P1M")]          // a month is KARU821's business, not the schema's
    [InlineData("soon")]
    [InlineData("PT4H")]
    public void The_duration_form_is_not_checked_by_the_schema(string after) =>
        Assert.Empty(Check(Approval.Replace("P2D", after)));

    [Fact]
    public void Unsupported_escalation_rejects_resolver_and_lists_role()
    {
        var yaml = Approval.Replace("escalate: { after: P2D, to: { role: Admin } }", "escalate: { after: P3D, to: { resolver: AccountManagerOf } }");
        var errors = Check(yaml);
        var unknown = Assert.Single(errors, e => e.Code == Codes.UnknownKey);
        Assert.Equal(At(yaml, "resolver"), (unknown.Line, unknown.Col));
        Assert.Contains("unknown key 'resolver'", unknown.Message);
        Assert.EndsWith("Allowed keys: role", unknown.Message);
        Assert.Contains(errors, e => e.Code == Codes.MissingRequired && e.Message.Contains("missing required key 'role'"));
    }

    [Fact]
    public void Escalate_without_after_is_refused()
    {
        var yaml = Approval.Replace("{ after: P2D, to: { role: Admin } }", "{ to: { role: Admin } }");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.MissingRequired, d.Code);
        Assert.Contains("missing required key 'after'", d.Message);
        Assert.Equal(At(yaml, "escalate"), (d.Line, d.Col));
    }

    [Theory]
    [InlineData("{ after: P2D }", "to")]
    [InlineData("{ after: '', to: { role: Admin } }", "after")]
    [InlineData("{ after: P2D, to: {} }", "role")]
    [InlineData("{ after: P2D, to: { role: admin } }", "role")]
    [InlineData("{ after: P2D, to: { role: Admin }, extra: 1 }", "extra")]
    [InlineData("{ after: 2, to: { role: Admin } }", "after")]
    [InlineData("P2D", "escalate")]
    public void Other_invalid_shapes_have_positioned_errors(string escalate, string mentions)
    {
        var errors = Check(Approval.Replace("{ after: P2D, to: { role: Admin } }", escalate));
        Assert.NotEmpty(errors);
        Assert.All(errors, d => { Assert.True(d.Line > 0 && d.Col > 0); });
        Assert.Contains(errors, d => d.Message.Contains(mentions));
    }
}
