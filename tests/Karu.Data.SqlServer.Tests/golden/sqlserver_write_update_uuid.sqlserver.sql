-- update_uuid
UPDATE "logistics_shipper" SET "name" = @p0 WHERE "id" = @id AND "deleted_at" IS NULL

-- parameters
@p0 = Speedy 2 (String)
@id = 0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d (Guid)
