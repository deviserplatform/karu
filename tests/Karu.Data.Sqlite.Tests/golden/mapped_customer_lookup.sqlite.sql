-- data
SELECT "t0"."CustomerID" AS "c0", "t0"."CompanyName" AS "c1" FROM "Customers" AS "t0" WHERE "t0"."CompanyName" like @p0 ESCAPE '\' ORDER BY "t0"."CompanyName", "t0"."CustomerID" LIMIT @p1

-- count
SELECT COUNT(*) AS "count" FROM "Customers" AS "t0" WHERE "t0"."CompanyName" like @p0 ESCAPE '\'
