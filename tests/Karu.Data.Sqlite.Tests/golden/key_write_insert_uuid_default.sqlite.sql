-- key_write_insert_uuid_default
INSERT INTO "shippers" ("name") VALUES (@p0) RETURNING "shipper_id"

-- parameters
@p0 = Speedy Express (String)
