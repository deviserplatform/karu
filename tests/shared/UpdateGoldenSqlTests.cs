using System.Globalization;
using System.Text.Json;
using Karu.Data.Dialect;
using Karu.Data.Records;
using static Karu.Tests.TestSupport;

namespace Karu.Tests;

/// <summary>Golden SQL of <c>IWriteBuilder.Update</c> (design D6): identifiers from the metamodel, every value a parameter.</summary>
public class UpdateGoldenSqlTests
{
    private const string Body =
        """{"sku":"TV-55-OLED","name":"Lumina 55\" OLED'; DROP TABLE x; --","brand":3,"price":"1199.00","status":"Active"}""";

    [Fact]
    public void Update_product_matches_golden()
    {
        var product = Catalogue().FindEntity("Catalogue.Product")!;
        var validation = FieldRules.Validate(product, JsonDocument.Parse(Body).RootElement);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        var provider = Dialect.OfflineProvider();
        using var _ = provider as IDisposable;
        var values = provider.Values;
        var stored = validation.Values.ToDictionary(kv => kv.Key, kv => values.ToDb(product.Field(kv.Key)!, kv.Value));

        var update = provider.Writes.Update(product, 7, stored);

        Assert.DoesNotContain("DROP", update.Sql);
        Assert.DoesNotContain("1199", update.Sql);
        Assert.DoesNotContain("TV-55", update.Sql);
        var actual = $"-- update\n{update.Sql}\n\n-- parameters\n" +
            string.Concat(update.Parameters.Select(p => $"@{p.Key} = {Render(p.Value)}\n"));
        AssertGolden(Dialect.GoldenFile("update_product"), actual);
    }

    [Fact]
    public void Update_rejects_the_id_and_deletedAt_and_unknown_fields()
    {
        var product = Catalogue().FindEntity("Catalogue.Product")!;
        var builder = Dialect.OfflineProvider().Writes;
        Assert.Throws<ArgumentException>(() => builder.Update(product, 7, new Dictionary<string, object?> { ["id"] = 8L }));
        Assert.Throws<ArgumentException>(() => builder.Update(product, 7, new Dictionary<string, object?> { ["deletedAt"] = null }));
        Assert.Throws<ArgumentException>(() => builder.Update(product, 7, new Dictionary<string, object?> { ["nope"] = 1 }));
    }

    private static string Render(object? value) => value switch
    {
        null => "NULL",
        string s => $"{s} ({value.GetType().Name})",
        _ => $"{Convert.ToString(value, CultureInfo.InvariantCulture)} ({value.GetType().Name})",
    };
}
