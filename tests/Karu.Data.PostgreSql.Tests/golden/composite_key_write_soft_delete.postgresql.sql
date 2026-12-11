-- composite_key_write_soft_delete
UPDATE "soft_lines" SET "deleted_at" = @p0 WHERE "order_id" = @id0 AND "product_id" = @id1 AND "deleted_at" IS NULL

-- parameters
@p0 = 01/02/2026 03:04:05 +00:00 (DateTimeOffset)
@id0 = 10248 (Int64)
@id1 = 11 (Int64)
