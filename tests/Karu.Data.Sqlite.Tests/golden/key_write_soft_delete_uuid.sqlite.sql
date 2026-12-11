-- key_write_soft_delete_uuid
UPDATE "sales_carrier" SET "deleted_at" = @p0 WHERE "id" = @id AND "deleted_at" IS NULL

-- parameters
@p0 = 2026-01-02 03:04:05.000 (String)
@id = 0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d (String)
