-- data
SELECT "t0"."ZoneCode" AS "c0", "t0"."capacity" AS "c1" FROM "zones" AS "t0" ORDER BY "t0"."ZoneCode" COLLATE "C" DESC LIMIT @p0

-- count
SELECT COUNT(*) AS "count" FROM "zones" AS "t0"
