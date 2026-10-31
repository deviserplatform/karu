CREATE TABLE "catalogue_product" (
  "id" INTEGER PRIMARY KEY,
  "deleted_at" TEXT,
  "sku" TEXT NOT NULL,
  "name" TEXT NOT NULL,
  "brand_id" INTEGER NOT NULL REFERENCES "catalogue_brand" ("id"),
  "price" REAL NOT NULL
);

CREATE UNIQUE INDEX "ux_catalogue_product_sku" ON "catalogue_product" ("sku") WHERE "deleted_at" IS NULL;

CREATE INDEX "ix_catalogue_product_brand_id" ON "catalogue_product" ("brand_id");
