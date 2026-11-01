-- soft delete
UPDATE "catalogue_product" SET "deleted_at" = @p0 WHERE "id" = @id AND "deleted_at" IS NULL

-- parameters
@p0 = 2026-10-31 09:15:30.123 (String)
@id = 7 (Int64)
