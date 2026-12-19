-- key_write_insert_string_assigned
DECLARE @k TABLE ("TerritoryCode" nvarchar(max)); INSERT INTO "territories" ("TerritoryCode", "name") OUTPUT INSERTED."TerritoryCode" INTO @k VALUES (@p0, @p1); SELECT "TerritoryCode" FROM @k;

-- parameters
@p0 = EU/WEST,2 (String)
@p1 = Western Europe 2 (String)
