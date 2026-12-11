-- data
SELECT "t0"."order_id" AS "c0", "t0"."product_id" AS "c1" FROM "order_lines" AS "t0" WHERE (("t0"."order_id" = @p0 AND "t0"."product_id" = @p1) OR ("t0"."order_id" = @p2 AND "t0"."product_id" = @p3) OR ("t0"."order_id" = @p4 AND "t0"."product_id" = @p5)) ORDER BY "t0"."order_id" NULLS FIRST, "t0"."product_id" NULLS FIRST

-- count
SELECT COUNT(*) AS "count" FROM "order_lines" AS "t0" WHERE (("t0"."order_id" = @p0 AND "t0"."product_id" = @p1) OR ("t0"."order_id" = @p2 AND "t0"."product_id" = @p3) OR ("t0"."order_id" = @p4 AND "t0"."product_id" = @p5))
