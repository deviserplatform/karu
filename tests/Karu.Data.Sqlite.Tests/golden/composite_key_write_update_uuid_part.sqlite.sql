-- composite_key_write_update_uuid_part
UPDATE "slots" SET "size" = @p0 WHERE "bay_id" = @id0 AND "code" = @id1 AND "deleted_at" IS NULL

-- parameters
@p0 = 3 (Int64)
@id0 = 0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d (String)
@id1 = A-1 (String)
