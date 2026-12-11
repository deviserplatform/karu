-- data
SELECT "t0"."order_id" AS "c0" FROM "order_lines" AS "t0" WHERE ("t0"."order_id" = @p0 AND "t0"."product_id" = @p1)

-- count
SELECT COUNT(*) AS "count" FROM "order_lines" AS "t0" WHERE ("t0"."order_id" = @p0 AND "t0"."product_id" = @p1)
