-- update_timestamp
UPDATE "Sales"."Things" SET "CompanyName" = @p0, "OrderDate" = @p1 WHERE "ThingID" = @id AND "CancelledAt" IS NULL

-- parameters
@p0 = Acme (String)
@p1 = 2026-01-02 03:04:05 (Unspecified)
@id = 7 (Int64)
