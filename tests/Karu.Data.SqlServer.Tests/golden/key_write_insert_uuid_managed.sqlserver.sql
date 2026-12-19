-- key_write_insert_uuid_managed
DECLARE @k TABLE ("id" uniqueidentifier); INSERT INTO "sales_carrier" ("name") OUTPUT INSERTED."id" INTO @k VALUES (@p0); SELECT "id" FROM @k;

-- parameters
@p0 = Speedy Express (String)
