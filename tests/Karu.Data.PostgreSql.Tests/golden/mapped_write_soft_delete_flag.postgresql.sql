-- soft_delete_flag
UPDATE "Sales"."Things" SET "IsDeleted" = TRUE WHERE "ThingID" = @id AND "IsDeleted" IS NOT TRUE

-- parameters
@id = 7 (Int64)
