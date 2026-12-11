-- composite_key_write_update
UPDATE "soft_lines" SET "quantity" = @p0 WHERE "order_id" = @id0 AND "product_id" = @id1 AND "deleted_at" IS NULL

-- parameters
@p0 = 6 (Int64)
@id0 = 10248 (Int64)
@id1 = 11 (Int64)
