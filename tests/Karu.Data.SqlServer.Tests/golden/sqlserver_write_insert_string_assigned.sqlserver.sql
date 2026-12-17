-- insert_string_assigned
DECLARE @k TABLE ("id" nvarchar(max)); INSERT INTO "logistics_territory" ("id", "name") OUTPUT INSERTED."id" INTO @k VALUES (@p0, @p1); SELECT "id" FROM @k;

-- parameters
@p0 = EU/WEST,2 (String)
@p1 = West (String)
