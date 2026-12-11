-- data
SELECT "t0"."tag_id" AS "c0" FROM "tags" AS "t0" WHERE "t0"."tag_id" = @p0 ORDER BY "t0"."tag_id" LIMIT @p1

-- count
SELECT COUNT(*) AS "count" FROM "tags" AS "t0" WHERE "t0"."tag_id" = @p0
