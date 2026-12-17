-- insert_identity
DECLARE @k TABLE ("id" bigint); INSERT INTO "catalogue_product" ("sku", "name", "brand_id", "price") OUTPUT INSERTED."id" INTO @k VALUES (@p0, @p1, @p2, @p3); SELECT "id" FROM @k;

-- parameters
@p0 = TV-55-OLED (String)
@p1 = OLED TV (String)
@p2 = 7 (Int64)
@p3 = 1499.90 (Decimal)
