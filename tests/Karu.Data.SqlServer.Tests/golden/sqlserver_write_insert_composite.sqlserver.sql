-- insert_composite
DECLARE @k TABLE ("order_id" bigint, "product" bigint); INSERT INTO "sales_order_line" ("order_id", "product", "quantity") OUTPUT INSERTED."order_id", INSERTED."product" INTO @k VALUES (@p0, @p1, @p2); SELECT "order_id", "product" FROM @k;

-- parameters
@p0 = 10248 (Int64)
@p1 = 11 (Int32)
@p2 = 5 (Int32)
