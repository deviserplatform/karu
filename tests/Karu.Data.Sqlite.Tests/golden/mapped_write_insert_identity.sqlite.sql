-- insert_identity
INSERT INTO "Things" ("CompanyName", "OrderDate") VALUES (@p0, @p1) RETURNING "ThingID"

-- parameters
@p0 = Acme (String)
@p1 = 2026-01-02 03:04:05.000 (String)
