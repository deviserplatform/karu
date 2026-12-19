-- key_write_insert_int_assigned
DECLARE @k TABLE ("region_id" bigint); INSERT INTO "regions" ("region_id", "name") OUTPUT INSERTED."region_id" INTO @k VALUES (@p0, @p1); SELECT "region_id" FROM @k;

-- parameters
@p0 = 4 (Int64)
@p1 = Quarter (String)
