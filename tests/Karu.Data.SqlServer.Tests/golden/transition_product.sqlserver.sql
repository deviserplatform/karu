-- transition
UPDATE "catalogue_product" SET "status" = @p0 WHERE "id" = @id AND "deleted_at" IS NULL AND "status" IN (@g0)

-- parameters
@p0 = Active (String)
@id = 7 (Int64)
@g0 = Draft (String)
