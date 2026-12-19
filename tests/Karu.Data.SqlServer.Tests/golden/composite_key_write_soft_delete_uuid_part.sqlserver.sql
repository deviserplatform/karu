-- composite_key_write_soft_delete_uuid_part
UPDATE "slots" SET "deleted_at" = @p0 WHERE "bay_id" = @id0 AND "code" = @id1 AND "deleted_at" IS NULL

-- parameters
@p0 = 01/02/2026 03:04:05 +00:00 (DateTimeOffset)
@id0 = 0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d (Guid)
@id1 = A-1 (String)
