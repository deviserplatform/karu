-- composite_key_write_insert
DECLARE @k TABLE ("order_id" bigint, "product_id" bigint); INSERT INTO "order_lines" ("order_id", "product_id", "quantity") OUTPUT INSERTED."order_id", INSERTED."product_id" INTO @k VALUES (@p0, @p1, @p2); SELECT "order_id", "product_id" FROM @k;

-- parameters
@p0 = 10248 (Int64)
@p1 = 11 (Int64)
@p2 = 5 (Int64)
