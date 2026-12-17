-- insert_uuid_assigned
DECLARE @k TABLE ("id" uniqueidentifier); INSERT INTO "logistics_carrier" ("id", "name") OUTPUT INSERTED."id" INTO @k VALUES (@p0, @p1); SELECT "id" FROM @k;

-- parameters
@p0 = 0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d (Guid)
@p1 = Speedy (String)
