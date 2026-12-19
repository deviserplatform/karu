-- key_write_hard_delete_string
DELETE FROM "territories" WHERE "TerritoryCode" = @id

-- parameters
@id = EU/WEST,2 (String)
