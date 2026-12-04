-- insert_sequence
INSERT INTO "Sales"."Things" ("ThingID", "CompanyName", "OrderDate") VALUES (nextval(CAST(@seq AS regclass)), @p0, @p1) RETURNING "ThingID"

-- parameters
@p0 = Acme (String)
@p1 = 2026-01-02 03:04:05 (Unspecified)
@seq = Sales.things_seq (String)
