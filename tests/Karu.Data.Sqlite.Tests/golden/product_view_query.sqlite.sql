-- data
SELECT "t0"."id" AS "c0", "t0"."sku" AS "c1", "t0"."name" AS "c2", "j_brand"."name" AS "c3", "j_category"."name" AS "c4", "t0"."price" AS "c5", "t0"."status" AS "c6" FROM "catalogue_product" AS "t0" 
LEFT JOIN "catalogue_brand" AS "j_brand" ON "t0"."brand_id" = "j_brand"."id"
LEFT JOIN "catalogue_category" AS "j_category" ON "t0"."category_id" = "j_category"."id" WHERE "t0"."deleted_at" IS NULL AND ("t0"."status" = @p0 AND ("t0"."status" IN (@p1, @p2) AND NOT ("t0"."name" like @p3 ESCAPE '\') AND "j_brand"."name" like @p4 ESCAPE '\') AND "t0"."sku" like @p5 ESCAPE '\') ORDER BY "t0"."name", "t0"."id" LIMIT @p6
  -- params: @p0=Active, @p1=Draft, @p2=Active, @p3=%x%, @p4=Lu%, @p5=tv%, @p6=20

-- count
SELECT COUNT(*) AS "count" FROM "catalogue_product" AS "t0" 
LEFT JOIN "catalogue_brand" AS "j_brand" ON "t0"."brand_id" = "j_brand"."id"
LEFT JOIN "catalogue_category" AS "j_category" ON "t0"."category_id" = "j_category"."id" WHERE "t0"."deleted_at" IS NULL AND ("t0"."status" = @p0 AND ("t0"."status" IN (@p1, @p2) AND NOT ("t0"."name" like @p3 ESCAPE '\') AND "j_brand"."name" like @p4 ESCAPE '\') AND "t0"."sku" like @p5 ESCAPE '\')
  -- params: @p0=Active, @p1=Draft, @p2=Active, @p3=%x%, @p4=Lu%, @p5=tv%
