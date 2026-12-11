-- key_write_insert_uuid_assigned
INSERT INTO "sales_badge" ("id", "name") VALUES (@p0, @p1) RETURNING "id"

-- parameters
@p0 = 0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d (String)
@p1 = Front door (String)
