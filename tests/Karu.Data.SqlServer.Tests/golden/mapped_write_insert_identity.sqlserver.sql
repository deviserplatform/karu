-- insert_identity
DECLARE @k TABLE ("ThingID" bigint); INSERT INTO "Sales"."Things" ("CompanyName", "OrderDate") OUTPUT INSERTED."ThingID" INTO @k VALUES (@p0, @p1); SELECT "ThingID" FROM @k;

-- parameters
@p0 = Acme (String)
@p1 = 2026-01-02 03:04:05 (Unspecified)
