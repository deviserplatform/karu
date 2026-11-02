-- Catalogue.Product: add ean; rename warrantyMonths to warrantyPeriod; change price (decimal 12,2 to 15,2); change status (enum to string); unique name
ALTER TABLE "catalogue_product" RENAME COLUMN "warranty_months" TO "warranty_period";

ALTER TABLE "catalogue_product" ALTER COLUMN "price" TYPE numeric(15,2) USING "price"::numeric(15,2);

ALTER TABLE "catalogue_product" ADD COLUMN "ean" text COLLATE "C";

CREATE UNIQUE INDEX "ux_catalogue_product_name" ON "catalogue_product" ("name") WHERE "deleted_at" IS NULL;
