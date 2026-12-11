-- data
SELECT "t0"."shipper_id" AS "c0", "t0"."name" AS "c1" FROM "shippers" AS "t0" WHERE (translate("t0"."name", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' OR "t0"."shipper_id" = @p1) ORDER BY "t0"."name" NULLS FIRST, "t0"."shipper_id" LIMIT @p2

-- count
SELECT COUNT(*) AS "count" FROM "shippers" AS "t0" WHERE (translate("t0"."name", 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' OR "t0"."shipper_id" = @p1)
