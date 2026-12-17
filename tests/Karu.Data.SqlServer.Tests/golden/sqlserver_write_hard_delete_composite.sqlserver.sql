-- hard_delete_composite
DELETE FROM "sales_order_line" WHERE "order_id" = @id0 AND "product" = @id1

-- parameters
@id0 = 10248 (Int64)
@id1 = 11 (Int64)
