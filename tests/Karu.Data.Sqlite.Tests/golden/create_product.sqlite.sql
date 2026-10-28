CREATE TABLE "catalogue_product" (
  "id" INTEGER PRIMARY KEY,
  "sku" TEXT NOT NULL,
  "name" TEXT NOT NULL,
  "brand" TEXT NOT NULL,
  "category" TEXT NOT NULL,
  "price" REAL NOT NULL,
  "warranty_months" INTEGER NOT NULL
);

CREATE UNIQUE INDEX "ux_catalogue_product_sku" ON "catalogue_product" ("sku");
