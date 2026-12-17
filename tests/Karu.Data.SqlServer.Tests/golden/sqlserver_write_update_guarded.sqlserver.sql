-- update_guarded
UPDATE "catalogue_product" SET "name" = @p0 WHERE "id" = @id AND "deleted_at" IS NULL AND "name" IN (@g0, @g1)

-- parameters
@p0 = New name (String)
@id = 7 (Int64)
@g0 = Old (String)
@g1 = Older (String)
