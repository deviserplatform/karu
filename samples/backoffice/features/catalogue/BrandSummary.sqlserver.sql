-- Products and average price per brand, counting products priced at least the minPrice parameter.
-- Developer SQL is not filtered by the platform: soft-deleted rows are excluded here (ADR-0022).
SELECT b."name" AS "brand",
       COUNT(p."id") AS "products",
       AVG(p."price") AS "averagePrice"
FROM "catalogue_brand" AS b
JOIN "catalogue_product" AS p ON p."brand_id" = b."id"
WHERE b."deleted_at" IS NULL
  AND p."deleted_at" IS NULL
  AND p."price" >= @minPrice
GROUP BY b."id", b."name"
ORDER BY b."name", b."id"
