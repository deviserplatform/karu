-- data
SELECT "t0"."ZoneCode" AS "c0", "t0"."capacity" AS "c1" FROM "zones" AS "t0" WHERE "t0"."ZoneCode" = @p0 LIMIT @p1

-- count
SELECT COUNT(*) AS "count" FROM "zones" AS "t0" WHERE "t0"."ZoneCode" = @p0
