-- hard_delete
DELETE FROM "Things" WHERE "ThingID" = @id

-- parameters
@id = 7 (Int64)
