-- data
SELECT "t0"."order_id" AS "c0", "j_order"."customer" AS "c1", "t0"."product_id" AS "c2", "t0"."quantity" AS "c3" FROM "order_lines" AS "t0" 
LEFT JOIN "orders" AS "j_order" ON "t0"."order_id" = "j_order"."order_id" ORDER BY "j_order"."customer" NULLS FIRST, "t0"."order_id" NULLS FIRST, "t0"."product_id" NULLS FIRST LIMIT @p0

-- count
SELECT COUNT(*) AS "count" FROM "order_lines" AS "t0" 
LEFT JOIN "orders" AS "j_order" ON "t0"."order_id" = "j_order"."order_id"
