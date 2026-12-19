-- insert_sequence
DECLARE @seq_key bigint = NEXT VALUE FOR [Sales].[things_seq]; DECLARE @k TABLE ("ThingID" bigint); INSERT INTO "Sales"."Things" ("ThingID", "CompanyName", "OrderDate") OUTPUT INSERTED."ThingID" INTO @k VALUES (@seq_key, @p0, @p1); SELECT "ThingID" FROM @k;

-- parameters
@p0 = Acme (String)
@p1 = 2026-01-02 03:04:05 (DateTime2)
