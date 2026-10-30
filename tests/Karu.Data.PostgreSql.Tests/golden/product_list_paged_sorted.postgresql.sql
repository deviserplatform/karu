-- data
SELECT "t0"."id" AS "c0", "t0"."sku" AS "c1", "t0"."name" AS "c2", "t0"."brand" AS "c3", "t0"."category" AS "c4", "t0"."price" AS "c5", "t0"."warranty_months" AS "c6" FROM "catalogue_product" AS "t0" WHERE "t0"."deleted_at" IS NULL ORDER BY "t0"."name" DESC NULLS LAST, "t0"."id" LIMIT @p0 OFFSET @p1
  -- params: @p0=20, @p1=20

-- count
SELECT COUNT(*) AS "count" FROM "catalogue_product" AS "t0" WHERE "t0"."deleted_at" IS NULL
  -- params: 
