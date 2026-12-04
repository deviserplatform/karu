-- soft_delete_flag
UPDATE "Things" SET "IsDeleted" = 1 WHERE "ThingID" = @id AND "IsDeleted" IS NOT 1

-- parameters
@id = 7 (Int64)
