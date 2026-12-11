-- composite_key_write_key_exists
SELECT 1 FROM "order_lines" WHERE "order_id" = @id0 AND "product_id" = @id1

-- parameters
@id0 = 10248 (Int64)
@id1 = 11 (Int64)
