-- data
SELECT "t0"."id" AS "c0" FROM "catalogue_product" AS "t0" 
LEFT JOIN "catalogue_brand" AS "j_brand" ON "t0"."brand_id" = "j_brand"."id" WHERE "t0"."deleted_at" IS NULL AND ("t0"."id" IN (@p0, @p1, @p2) AND ("t0"."status" IN (@p3, @p4) AND "j_brand"."name" like @p5 ESCAPE '\')) ORDER BY "t0"."id"
  -- params: @p0=7, @p1=8, @p2=9, @p3=Draft, @p4=Active, @p5=Lum%

-- count
SELECT COUNT(*) AS "count" FROM "catalogue_product" AS "t0" 
LEFT JOIN "catalogue_brand" AS "j_brand" ON "t0"."brand_id" = "j_brand"."id" WHERE "t0"."deleted_at" IS NULL AND ("t0"."id" IN (@p0, @p1, @p2) AND ("t0"."status" IN (@p3, @p4) AND "j_brand"."name" like @p5 ESCAPE '\'))
  -- params: @p0=7, @p1=8, @p2=9, @p3=Draft, @p4=Active, @p5=Lum%
