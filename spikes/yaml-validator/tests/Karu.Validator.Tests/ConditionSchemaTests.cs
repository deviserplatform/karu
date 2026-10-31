using Karu.Validator;

namespace Karu.Validator.Tests;

/// <summary>Q3: the D2 condition grammar as JSON Schema: valid shapes pass, invalid shapes give one readable error.</summary>
public class ConditionSchemaTests
{
    static readonly SchemaCheck Schemas = new(SchemaCheck.DefaultSchemaDir());

    static List<Diagnostic> Check(string where)
    {
        var yaml = "queries:\n  Q:\n    from: Order\n    where: " + where + "\n";
        var path = Path.Combine(Path.GetTempPath(), $"cond-{Guid.NewGuid():N}.app.yaml");
        File.WriteAllText(path, yaml);
        try
        {
            var diags = new List<Diagnostic>();
            var f = YamlTreeLoader.Load(path, "q.app.yaml", diags);
            diags.AddRange(Schemas.Validate(f, "app"));
            return diags;
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("{ status: Draft }")]
    [InlineData("{ status: [Draft, Submitted] }")]
    [InlineData("{ status: Draft, customer.vip: true }")]
    [InlineData("{ total: { param: minTotal } }")]
    [InlineData("{ field: status, op: in, value: [Draft] }")]
    [InlineData("{ field: total, op: ge, value: { param: minTotal } }")]
    [InlineData("{ field: customer.name, op: startsWith, value: \"O'\" }")]
    [InlineData("{ not: { field: note, op: isNull } }")]
    [InlineData("{ any: [ { status: Draft }, { all: [ { field: total, op: gt, value: 5 }, { field: number, op: contains, value: A } ] } ] }")]
    public void Valid_conditions_pass(string where)
    {
        var d = Check(where);
        Assert.True(d.Count == 0, string.Join("\n", d));
    }

    [Theory]
    [InlineData("{ field: status, op: like, value: Draft }", "KARU204")]       // unknown operator
    [InlineData("{ field: status, op: EQ, value: Draft }", "KARU204")]         // operators are case-sensitive
    [InlineData("{ field: status, op: in, value: Draft }", "KARU203")]         // in needs a list
    [InlineData("{ field: status, op: eq, value: [Draft] }", "KARU203")]       // eq needs one value
    [InlineData("{ field: note, op: isNull, value: true }", "KARU201")]        // isNull takes no value
    [InlineData("{ field: status, op: eq, value: null }", "KARU203")]          // null is not a value
    [InlineData("{ status: null }", "KARU203")]                                // ... also in the shorthand
    [InlineData("{ field: status, value: Draft }", "KARU202")]                 // missing op
    [InlineData("{ all: [] }", "KARU206")]                                     // empty all
    [InlineData("{ Status: Draft }", "KARU205")]                               // field names are camelCase
    [InlineData("{ field: status, op: eq, value: Draft, and: { total: 5 } }", "KARU201")]   // no hidden DSL keywords
    public void Invalid_conditions_give_one_error(string where, string code)
    {
        var d = Check(where);
        Assert.True(d.Count == 1 && d[0].Code == code, $"{where}\n" + string.Join("\n", d));
    }
}
