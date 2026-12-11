-- data
SELECT "t0"."order_id" AS "c0", "t0"."product_id" AS "c1" FROM "order_lines" AS "t0" WHERE "t0"."order_id" = @p0 ORDER BY "t0"."order_id" NULLS FIRST, "t0"."product_id" NULLS FIRST

-- count
SELECT COUNT(*) AS "count" FROM "order_lines" AS "t0" WHERE "t0"."order_id" = @p0
