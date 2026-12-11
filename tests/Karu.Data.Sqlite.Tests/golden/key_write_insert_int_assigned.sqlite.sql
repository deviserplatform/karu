-- key_write_insert_int_assigned
INSERT INTO "regions" ("region_id", "name") VALUES (@p0, @p1) RETURNING "region_id"

-- parameters
@p0 = 4 (Int64)
@p1 = Quarter (String)
