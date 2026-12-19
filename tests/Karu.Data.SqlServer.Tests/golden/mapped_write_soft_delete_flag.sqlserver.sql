-- soft_delete_flag
UPDATE "Sales"."Things" SET "IsDeleted" = 1 WHERE "ThingID" = @id AND ("IsDeleted" IS NULL OR "IsDeleted" <> 1)

-- parameters
@id = 7 (Int64)
