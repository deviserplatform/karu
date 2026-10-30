-- data
SELECT "t0"."id" AS "c0", "t0"."name" AS "c1" FROM "catalogue_brand" AS "t0" WHERE "t0"."deleted_at" IS NULL AND translate("t0"."name", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' ORDER BY "t0"."name" NULLS FIRST, "t0"."id" LIMIT @p1
  -- params: @p0=%lu\_m\%%, @p1=10

-- count
SELECT COUNT(*) AS "count" FROM "catalogue_brand" AS "t0" WHERE "t0"."deleted_at" IS NULL AND translate("t0"."name", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\'
  -- params: @p0=%lu\_m\%%
