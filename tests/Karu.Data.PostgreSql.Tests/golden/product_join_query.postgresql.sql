-- data
SELECT "t0"."id" AS "c0", "t0"."name" AS "c1", "j_brand"."name" AS "c2", "j_category_parent"."name" AS "c3", "t0"."price" AS "c4" FROM "catalogue_product" AS "t0" 
LEFT JOIN "catalogue_brand" AS "j_brand" ON "t0"."brand_id" = "j_brand"."id"
LEFT JOIN "catalogue_category" AS "j_category" ON "t0"."category_id" = "j_category"."id"
LEFT JOIN "catalogue_category" AS "j_category_parent" ON "j_category"."parent_id" = "j_category_parent"."id" WHERE "t0"."deleted_at" IS NULL AND (translate("j_brand"."name", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' AND "t0"."price" >= @p1) ORDER BY "t0"."price" DESC NULLS LAST, "j_brand"."name" NULLS FIRST, "t0"."id" LIMIT @p2 OFFSET @p3
  -- params: @p0=lum%, @p1=100, @p2=10, @p3=10

-- count
SELECT COUNT(*) AS "count" FROM "catalogue_product" AS "t0" 
LEFT JOIN "catalogue_brand" AS "j_brand" ON "t0"."brand_id" = "j_brand"."id"
LEFT JOIN "catalogue_category" AS "j_category" ON "t0"."category_id" = "j_category"."id"
LEFT JOIN "catalogue_category" AS "j_category_parent" ON "j_category"."parent_id" = "j_category_parent"."id" WHERE "t0"."deleted_at" IS NULL AND (translate("j_brand"."name", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' AND "t0"."price" >= @p1)
  -- params: @p0=lum%, @p1=100
