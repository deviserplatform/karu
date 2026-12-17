-- soft_delete
UPDATE "catalogue_product" SET "deleted_at" = @p0 WHERE "id" = @id AND "deleted_at" IS NULL

-- parameters
@p0 = 2026-01-02 03:04:05 +00:00 (DateTimeOffset)
@id = 7 (Int64)
