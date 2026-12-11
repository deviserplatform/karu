-- key_write_insert_string_assigned
INSERT INTO "territories" ("TerritoryCode", "name") VALUES (@p0, @p1) RETURNING "TerritoryCode"

-- parameters
@p0 = EU/WEST,2 (String)
@p1 = Western Europe 2 (String)
