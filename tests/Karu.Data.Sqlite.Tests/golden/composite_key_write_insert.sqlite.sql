-- composite_key_write_insert
INSERT INTO "order_lines" ("order_id", "product_id", "quantity") VALUES (@p0, @p1, @p2) RETURNING "order_id"

-- parameters
@p0 = 10248 (Int64)
@p1 = 11 (Int64)
@p2 = 5 (Int64)
