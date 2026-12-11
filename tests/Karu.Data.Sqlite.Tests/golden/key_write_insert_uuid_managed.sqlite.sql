-- key_write_insert_uuid_managed
INSERT INTO "sales_carrier" ("name") VALUES (@p0) RETURNING "id"

-- parameters
@p0 = Speedy Express (String)
