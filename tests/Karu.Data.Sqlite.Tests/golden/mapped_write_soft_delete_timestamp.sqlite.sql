-- soft_delete_timestamp
UPDATE "Things" SET "CancelledAt" = @p0 WHERE "ThingID" = @id AND "CancelledAt" IS NULL

-- parameters
@p0 = 2026-01-02 03:04:05.000 (String)
@id = 7 (Int64)
