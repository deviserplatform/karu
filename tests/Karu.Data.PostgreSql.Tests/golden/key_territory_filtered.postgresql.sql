-- data
SELECT "t0"."TerritoryCode" AS "c0", "t0"."name" AS "c1", "t0"."shipper_id" AS "c2", "j_shipper"."name" AS "c3", "t0"."ParentCode" AS "c4", "j_parent"."name" AS "c5" FROM "territories" AS "t0" 
LEFT JOIN "shippers" AS "j_shipper" ON "t0"."shipper_id" = "j_shipper"."shipper_id"
LEFT JOIN "territories" AS "j_parent" ON "t0"."ParentCode" = "j_parent"."TerritoryCode" WHERE "t0"."ParentCode" = @p0 ORDER BY "t0"."name" NULLS FIRST, "t0"."TerritoryCode" COLLATE "C" LIMIT @p1

-- count
SELECT COUNT(*) AS "count" FROM "territories" AS "t0" 
LEFT JOIN "shippers" AS "j_shipper" ON "t0"."shipper_id" = "j_shipper"."shipper_id"
LEFT JOIN "territories" AS "j_parent" ON "t0"."ParentCode" = "j_parent"."TerritoryCode" WHERE "t0"."ParentCode" = @p0
