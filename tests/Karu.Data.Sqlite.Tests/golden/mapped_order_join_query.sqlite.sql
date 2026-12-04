-- data
SELECT "t0"."OrderID" AS "c0", "j_customer"."CompanyName" AS "c1", "t0"."OrderDate" AS "c2", "t0"."ShipCity" AS "c3" FROM "Orders" AS "t0" 
LEFT JOIN "Customers" AS "j_customer" ON "t0"."CustomerID" = "j_customer"."CustomerID" WHERE "t0"."CancelledAt" IS NULL AND "t0"."ShipCity" like @p0 ESCAPE '\' ORDER BY "j_customer"."CompanyName", "t0"."OrderID" LIMIT @p1

-- count
SELECT COUNT(*) AS "count" FROM "Orders" AS "t0" 
LEFT JOIN "Customers" AS "j_customer" ON "t0"."CustomerID" = "j_customer"."CustomerID" WHERE "t0"."CancelledAt" IS NULL AND "t0"."ShipCity" like @p0 ESCAPE '\'
