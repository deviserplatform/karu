using Karu.Data.Import;

namespace Karu.Data.Tests.Import;

public class ImportNamesTests
{
    [Theory]
    [InlineData("order_items", "OrderItems")]
    [InlineData("Customers", "Customers")]
    [InlineData("ORDERS", "Orders")]
    [InlineData("HTTPStatus", "HttpStatus")]
    [InlineData("orderDate", "OrderDate")]
    [InlineData("address2", "Address2")]
    [InlineData("order-items x", "OrderItemsX")]
    public void Entity_names_are_pascal_case(string table, string expected)
    {
        var name = ImportNames.Entity(table);
        Assert.Equal(expected, name.Name);
        Assert.Null(name.Warning);
    }

    [Theory]
    [InlineData("CompanyName", "companyName")]
    [InlineData("unit_price", "unitPrice")]
    [InlineData("CustomerID", "customerId")]
    [InlineData("address2", "address2")]
    [InlineData("ORDER_ID", "orderId")]
    [InlineData("HTTPStatus", "httpStatus")]
    [InlineData("id", "id")]
    public void Field_names_are_camel_case(string column, string expected)
    {
        var name = ImportNames.Field(column);
        Assert.Equal(expected, name.Name);
        Assert.Null(name.Warning);
    }

    [Fact]
    public void A_leading_digit_gets_a_prefix_and_a_warning()
    {
        var entity = ImportNames.Entity("2020_sales");
        Assert.Equal("Table2020Sales", entity.Name);
        Assert.Equal("name '2020_sales' starts with a digit; named 'Table2020Sales'", entity.Warning);
        var field = ImportNames.Field("2020_sales");
        Assert.Equal("column2020Sales", field.Name);
        Assert.NotNull(field.Warning);
    }

    [Fact]
    public void A_name_without_letters_or_digits_falls_back_with_a_warning()
    {
        var entity = ImportNames.Entity("$$");
        Assert.Equal("Table", entity.Name);
        Assert.Equal("name '$$' has no letters or digits; named 'Table'", entity.Warning);
        Assert.Equal("column", ImportNames.Field("$$").Name);
        Assert.NotNull(ImportNames.Field("é").Warning);
    }

    [Theory]
    [InlineData("CustomerID", "customer")]
    [InlineData("customerId", "customer")]
    [InlineData("category_id", "category")]
    [InlineData("ORDER_ID", "order")]
    [InlineData("Category_Id", "category")]
    [InlineData("address2Id", "address2")]
    [InlineData("paid", "paid")]
    [InlineData("id", "id")]
    [InlineData("ID", "id")]
    [InlineData("_id", "id")]
    [InlineData("Id", "id")]
    public void References_lose_their_id_suffix(string column, string expected) =>
        Assert.Equal(expected, ImportNames.Reference(column).Name);

    [Fact]
    public void Words_split_on_case_changes_and_separators() =>
        Assert.Equal(["HTTP", "Status", "code2"], ImportNames.Words("HTTPStatus_code2"));

    [Fact]
    public void Entities_get_the_smallest_free_suffix()
    {
        var scope = new ImportNameScope();
        var first = scope.Claim("OrderItems", "order_items");
        var second = scope.Claim("OrderItems", "OrderItems");
        var third = scope.Claim("OrderItems", "ORDER_ITEMS");
        Assert.Equal(("OrderItems", null), (first.Name, first.ClashedWith));
        Assert.Equal(("OrderItems2", "order_items"), (second.Name, second.ClashedWith));
        Assert.Equal(("OrderItems3", "order_items"), (third.Name, third.ClashedWith));
        Assert.Null(first.Warning("OrderItems"));
        Assert.Equal("name 'OrderItems' is already used by 'order_items'; named 'OrderItems2'", second.Warning("OrderItems"));
    }

    [Fact]
    public void A_suffixed_name_that_is_taken_gets_another_suffix()
    {
        var scope = new ImportNameScope();
        scope.Claim("Item2", "item_2");
        scope.Claim("Item", "item");
        Assert.Equal("Item3", scope.Claim("Item", "ITEM").Name);
    }

    [Fact]
    public void Id_and_deletedAt_are_reserved_for_fields()
    {
        var scope = ImportNameScope.ForFields();
        var id = scope.Claim("id", "ID_");
        var deleted = scope.Claim("deletedAt", "deleted_at");
        Assert.Equal("id2", id.Name);
        Assert.Equal("deletedAt2", deleted.Name);
        Assert.True(id.Reserved);
        Assert.Null(id.ClashedWith);
        Assert.Equal("name 'id' is reserved; named 'id2'", id.Warning("id"));
        Assert.Equal("id3", scope.Claim("id", "x").Name);
    }

    [Fact]
    public void Mapped_name_problems_come_from_the_model_rule()
    {
        Assert.Null(ImportNames.MappedNameProblem("order_items"));
        Assert.NotNull(ImportNames.MappedNameProblem("my column"));
        Assert.NotNull(ImportNames.MappedNameProblem("karu_x"));
    }
}
