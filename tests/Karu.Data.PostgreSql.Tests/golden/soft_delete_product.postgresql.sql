-- soft delete
UPDATE "catalogue_product" SET "deleted_at" = @p0 WHERE "id" = @id AND "deleted_at" IS NULL

-- parameters
@p0 = 2026-10-31T09:15:30.1230000+00:00 (DateTimeOffset)
@id = 7 (Int64)
