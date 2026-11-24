using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

public sealed class RelatedGridRuleTests
{
    static IReadOnlyList<Diagnostic> Check(string parameter = "{ ref: Order, required: true }", string where = "{ order: { param: orderId } }", string column = "name", string template = "detail")
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-related-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "features/sales"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        try
        {
            File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nfeatures: [sales]\n");
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
            File.WriteAllText(Path.Combine(root, "features/sales/sales.app.yaml"), $$"""
                entities:
                  Order:
                    fields:
                      name: { type: string }
                  Line:
                    fields:
                      order: { ref: Order }
                      name: { type: string }
                queries:
                  Lines:
                    from: Line
                    select: [id, name]
                    params: { orderId: {{parameter}} }
                    where: {{where}}
                """);
            File.WriteAllText(Path.Combine(root, "features/sales/sales.ui.yaml"), $$"""
                pages:
                  OrderDetail:
                    template: {{template}}
                    form: { entity: Order }
                    related:
                      - title: Lines
                        query: Lines
                        parameter: orderId
                        columns: [{{column}}]
                """);
            return ModelLoader.Load(root).Diagnostics;
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact] public void Bound_related_query_is_valid() => Assert.DoesNotContain(Check(), d => d.Severity == Severity.Error);
    [Fact] public void Optional_binding_is_rejected() => Assert.Contains(Check(parameter: "{ ref: Order }"), d => d.Message.Contains("required reference"));
    [Fact] public void Unselected_column_is_rejected() => Assert.Contains(Check(column: "missing"), d => d.Code == Codes.UiFieldUnresolved);
    [Fact] public void Uncorrelated_query_is_rejected() => Assert.Contains(Check(where: "{ name: X }"), d => d.Severity == Severity.Error);
    [Fact] public void Or_cannot_widen_the_parent_binding() => Assert.Contains(Check(where: "{ any: [{ order: { param: orderId } }, { name: X }] }"), d => d.Message.Contains("constrain its parent reference"));
}
