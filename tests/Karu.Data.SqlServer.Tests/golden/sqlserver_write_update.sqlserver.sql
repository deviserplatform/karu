-- update
UPDATE "catalogue_product" SET "name" = @p0, "price" = @p1 WHERE "id" = @id AND "deleted_at" IS NULL

-- parameters
@p0 = New name (String)
@p1 = 10.00 (Decimal)
@id = 7 (Int64)
