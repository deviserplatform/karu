-- insert_default_values
DECLARE @k TABLE ("id" bigint); INSERT INTO "catalogue_marker" OUTPUT INSERTED."id" INTO @k DEFAULT VALUES; SELECT "id" FROM @k;

-- parameters
