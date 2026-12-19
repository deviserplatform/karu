-- key_write_update_string
UPDATE "territories" SET "name" = @p0 WHERE "TerritoryCode" = @id

-- parameters
@p0 = West (String)
@id = EU/WEST,2 (String)
