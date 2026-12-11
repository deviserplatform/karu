-- key_write_update_uuid
UPDATE "shippers" SET "name" = @p0 WHERE "shipper_id" = @id

-- parameters
@p0 = Speedy (String)
@id = 0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d (String)
