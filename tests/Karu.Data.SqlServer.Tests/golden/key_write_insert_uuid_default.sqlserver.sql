-- key_write_insert_uuid_default
DECLARE @k TABLE ("shipper_id" uniqueidentifier); INSERT INTO "shippers" ("name") OUTPUT INSERTED."shipper_id" INTO @k VALUES (@p0); SELECT "shipper_id" FROM @k;

-- parameters
@p0 = Speedy Express (String)
