-- data
SELECT "id", "sku", "name", "brand", "category", "price", "warranty_months" AS "warrantyMonths" FROM "catalogue_product" ORDER BY "id" LIMIT @p0
  -- params: @p0=20

-- count
SELECT COUNT(*) AS "count" FROM "catalogue_product"
  -- params: 
