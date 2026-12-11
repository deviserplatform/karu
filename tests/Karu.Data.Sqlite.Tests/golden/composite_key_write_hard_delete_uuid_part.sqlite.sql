-- composite_key_write_hard_delete_uuid_part
DELETE FROM "slots" WHERE "bay_id" = @id0 AND "code" = @id1

-- parameters
@id0 = 0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d (String)
@id1 = A-1 (String)
