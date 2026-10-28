-- data
SELECT "id", "sku", "name", "brand", "category", "price", "warranty_months" AS "warrantyMonths" FROM "catalogue_product" ORDER BY "name" DESC, "id" LIMIT @p0 OFFSET @p1
  -- params: @p0=20, @p1=20

-- count
SELECT COUNT(*) AS "count" FROM "catalogue_product"
  -- params: 
