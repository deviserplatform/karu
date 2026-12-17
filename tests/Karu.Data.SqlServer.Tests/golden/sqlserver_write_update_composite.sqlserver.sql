-- update_composite
UPDATE "sales_order_line" SET "quantity" = @p0 WHERE "order_id" = @id0 AND "product" = @id1 AND "deleted_at" IS NULL

-- parameters
@p0 = 6 (Int32)
@id0 = 10248 (Int64)
@id1 = 11 (Int64)
