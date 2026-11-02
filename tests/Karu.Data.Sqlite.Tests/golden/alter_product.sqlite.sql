-- Catalogue.Product: add ean; rename warrantyMonths to warrantyPeriod; change price (decimal 12,2 to 15,2); change status (enum to string); unique name
CREATE TABLE "karu_new_catalogue_product" (
  "id" INTEGER PRIMARY KEY,
  "deleted_at" TEXT,
  "sku" TEXT NOT NULL,
  "name" TEXT NOT NULL,
  "brand_id" INTEGER NOT NULL REFERENCES "catalogue_brand" ("id"),
  "category_id" INTEGER NOT NULL REFERENCES "catalogue_category" ("id"),
  "price" REAL NOT NULL,
  "warranty_period" INTEGER NOT NULL,
  "status" TEXT NOT NULL,
  "ean" TEXT
);

INSERT INTO "karu_new_catalogue_product" ("id", "deleted_at", "sku", "name", "brand_id", "category_id", "price", "warranty_period", "status", "ean") SELECT "id", "deleted_at", "sku", "name", "brand_id", "category_id", "price", "warranty_months", "status", NULL FROM "catalogue_product";

DROP TABLE "catalogue_product";

ALTER TABLE "karu_new_catalogue_product" RENAME TO "catalogue_product";

CREATE UNIQUE INDEX "ux_catalogue_product_sku" ON "catalogue_product" ("sku") WHERE "deleted_at" IS NULL;

CREATE UNIQUE INDEX "ux_catalogue_product_name" ON "catalogue_product" ("name") WHERE "deleted_at" IS NULL;

CREATE INDEX "ix_catalogue_product_brand_id" ON "catalogue_product" ("brand_id");

CREATE INDEX "ix_catalogue_product_category_id" ON "catalogue_product" ("category_id");
