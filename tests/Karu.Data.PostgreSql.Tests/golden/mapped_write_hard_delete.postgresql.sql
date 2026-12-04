-- hard_delete
DELETE FROM "Sales"."Things" WHERE "ThingID" = @id

-- parameters
@id = 7 (Int64)
