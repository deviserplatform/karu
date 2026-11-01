using Karu.Data.Query;
using Karu.Data.Records;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>Port of the SQLite DeleteTests. RecordService.Delete (design D6; data-api "Delete a record", "Referenced records cannot be deleted";
/// soft-delete "Delete keeps the row").</summary>
public class DeleteTests : LifecycleTestBase
{
    [PostgresFact]
    public void Delete_a_product()
    {
        var id = Product("TV-55-OLED", Brand("Lumina"));
        var r = Service.Delete(ProductEntity, id);
        Assert.Equal(DeleteStatus.Deleted, r.Status);
        Assert.True(r.IsDeleted);
        Assert.Empty(r.Errors);
        Assert.Null(Service.Get(ProductEntity, id));
    }

    [PostgresFact]
    public void Delete_twice()
    {
        var id = Product("TV-55-OLED", Brand("Lumina"));
        Assert.Equal(DeleteStatus.Deleted, Service.Delete(ProductEntity, id).Status);
        var r = Service.Delete(ProductEntity, id);
        Assert.Equal(DeleteStatus.Missing, r.Status);
        Assert.Empty(r.Errors);
    }

    [PostgresFact]
    public void Delete_a_missing_record()
    {
        Assert.Equal(DeleteStatus.Missing, Service.Delete(ProductEntity, 999).Status);
    }

    [PostgresFact]
    public void Delete_refused_by_condition()
    {
        var id = Order();
        SetState("orders_order", id, "Submitted");
        var r = Service.Delete(OrderEntity, id);
        Assert.Equal(DeleteStatus.NotAvailable, r.Status);
        Assert.Equal(new FieldError(null, "notAvailable", $"Delete is not available for Order {id}."), Assert.Single(r.Errors));
        Assert.NotNull(Service.Get(OrderEntity, id));
        Assert.IsType<DBNull>(Scalar($"SELECT \"deleted_at\" FROM \"orders_order\" WHERE \"id\" = {id}"));
    }

    [PostgresFact]
    public void Delete_allowed_by_condition()
    {
        var id = Order();
        Assert.Equal(DeleteStatus.Deleted, Service.Delete(OrderEntity, id).Status);
    }

    [PostgresFact]
    public void Delete_is_not_affected_by_readonlyWhen()
    {
        var id = Product("TV-55-OLED", Brand("Lumina"));
        SetState("catalogue_product", id, "Discontinued");
        Assert.Equal(DeleteStatus.Deleted, Service.Delete(ProductEntity, id).Status);
    }

    [PostgresFact]
    public void Brand_in_use()
    {
        var lumina = Brand("Lumina");
        Product("TV-55-OLED", lumina);
        Product("TV-65-OLED", lumina);
        var r = Service.Delete(BrandEntity, lumina);
        Assert.Equal(DeleteStatus.Referenced, r.Status);
        Assert.Equal(new FieldError(null, "referenced", "Brand Lumina is used by 2 Products."), Assert.Single(r.Errors));
        Assert.NotNull(Service.Get(BrandEntity, lumina));
    }

    [PostgresFact]
    public void References_from_deleted_records_do_not_count()
    {
        var lumina = Brand("Lumina");
        var product = Product("TV-55-OLED", lumina);
        Assert.Equal(DeleteStatus.Deleted, Service.Delete(ProductEntity, product).Status);
        Assert.Equal(DeleteStatus.Deleted, Service.Delete(BrandEntity, lumina).Status);
        Assert.Null(Service.Get(BrandEntity, lumina));
    }

    [PostgresFact]
    public void Category_used_as_a_parent()
    {
        var audio = Category("Audio");
        Category("Headphones", audio);
        var r = Service.Delete(CategoryEntity, audio);
        Assert.Equal(DeleteStatus.Referenced, r.Status);
        Assert.Equal(new FieldError(null, "referenced", "Category Audio is used by 1 Categories."), Assert.Single(r.Errors));
        Assert.NotNull(Service.Get(CategoryEntity, audio));
    }

    [PostgresFact]
    public void A_record_that_references_itself_can_be_deleted()
    {
        var audio = Category("Audio");
        Exec($"UPDATE \"catalogue_category\" SET \"parent_id\" = {audio} WHERE \"id\" = {audio}");
        Assert.Equal(DeleteStatus.Deleted, Service.Delete(CategoryEntity, audio).Status);
    }

    [PostgresFact]
    public void One_error_per_referencing_entity_in_model_order()
    {
        var audio = Category("Audio");
        Category("Headphones", audio);
        Category("Speakers", audio);
        Product("HP-1", Brand("Lumina"), audio);
        var r = Service.Delete(CategoryEntity, audio);
        Assert.Equal(DeleteStatus.Referenced, r.Status);
        Assert.Equal(["Category Audio is used by 2 Categories.", "Category Audio is used by 1 Products."], r.Errors.Select(e => e.Message));
        Assert.All(r.Errors, e => Assert.Null(e.Field));
    }

    [PostgresFact]
    public void Row_kept_after_delete()
    {
        var id = Product("TV-55-OLED", Brand("Lumina"));
        var before = DateTime.UtcNow.AddMilliseconds(-1);
        Assert.Equal(DeleteStatus.Deleted, Service.Delete(ProductEntity, id).Status);
        var after = DateTime.UtcNow;

        Assert.Equal("TV-55-OLED", Scalar($"SELECT \"sku\" FROM \"catalogue_product\" WHERE \"id\" = {id}"));
        var stored = Scalar($"SELECT \"deleted_at\" FROM \"catalogue_product\" WHERE \"id\" = {id}");
        var deletedAt = Assert.IsType<DateTime>(Ws.Provider.Values.FromDb(ProductEntity.DeletedAt, stored));
        Assert.Equal(DateTimeKind.Utc, deletedAt.Kind);
        Assert.Equal(0, deletedAt.Ticks % TimeSpan.TicksPerMillisecond);
        Assert.InRange(deletedAt, before, after);
        Assert.Equal(1, Count("catalogue_product"));
        Assert.Empty(Service.List(ProductEntity, new ListRequest()).Items);
    }

    [PostgresFact]
    public void Deleted_SKU_free_again()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        Assert.Equal(DeleteStatus.Deleted, Service.Delete(ProductEntity, id).Status);
        var r = Service.Create(ProductEntity, Json(ProductBody("TV-55-OLED", lumina)));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.NotEqual(id, r.Record!["id"]);
        Assert.Equal("Draft", r.Record["status"]);
        Assert.Equal(2, Count("catalogue_product"));
    }
}
