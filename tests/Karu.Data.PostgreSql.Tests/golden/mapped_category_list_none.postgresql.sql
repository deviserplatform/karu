-- data
SELECT "t0"."category_id" AS "c0", "t0"."name" AS "c1" FROM "categories" AS "t0" ORDER BY "t0"."category_id" LIMIT @p0

-- count
SELECT COUNT(*) AS "count" FROM "categories" AS "t0"
