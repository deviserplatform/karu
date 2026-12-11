-- data
SELECT "t0"."shipper_id" AS "c0", "t0"."name" AS "c1" FROM "shippers" AS "t0" WHERE "t0"."shipper_id" = @p0 LIMIT @p1

-- count
SELECT COUNT(*) AS "count" FROM "shippers" AS "t0" WHERE "t0"."shipper_id" = @p0
