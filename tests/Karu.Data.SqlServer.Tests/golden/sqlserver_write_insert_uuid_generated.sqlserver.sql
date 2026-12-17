-- insert_uuid_generated
DECLARE @k TABLE ("id" uniqueidentifier); INSERT INTO "logistics_shipper" ("name") OUTPUT INSERTED."id" INTO @k VALUES (@p0); SELECT "id" FROM @k;

-- parameters
@p0 = Speedy (String)
