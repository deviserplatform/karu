using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

public class NamingTests
{
    [Theory]
    [InlineData("warrantyMonths", "warranty_months")]
    [InlineData("sku", "sku")]
    [InlineData("OrderLine", "order_line")]
    public void SnakeCase(string input, string expected) => Assert.Equal(expected, Naming.SnakeCase(input));

    [Fact]
    public void TableAndColumn()
    {
        Assert.Equal("catalogue_product", Naming.Table("catalogue", "Product"));
        Assert.Equal("warranty_months", Naming.Column("warrantyMonths"));
    }

    [Fact]
    public void KebabAndPascal()
    {
        Assert.Equal("order-line", Naming.KebabCase("OrderLine"));
        Assert.Equal("Catalogue", Naming.PascalCase("catalogue"));
        Assert.Equal("OrderManagement", Naming.PascalCase("order-management"));
    }

    [Theory]
    [InlineData("warrantyMonths", "Warranty months")]
    [InlineData("Product", "Product")]
    [InlineData("OrderLine", "Order line")]
    public void LabelText(string input, string expected) => Assert.Equal(expected, Naming.LabelText(input));

    [Theory]
    [InlineData("Product", "Products")]
    [InlineData("Category", "Categories")]
    [InlineData("Box", "Boxes")]
    [InlineData("Bus", "Buses")]
    [InlineData("Match", "Matches")]
    [InlineData("Dish", "Dishes")]
    [InlineData("Day", "Days")]
    public void Plural(string input, string expected) => Assert.Equal(expected, Naming.Plural(input));

    [Fact]
    public void KaruPrefixRejected()
    {
        var ex = Assert.Throws<ArgumentException>(() => Naming.Table("karu", "Migrations"));
        Assert.Contains("reserved", ex.Message);
        Assert.Throws<ArgumentException>(() => Naming.Column("karuFlag"));
    }
}
