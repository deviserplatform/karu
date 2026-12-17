CREATE TABLE "catalogue_product" (
  "id" bigint IDENTITY(1,1) CONSTRAINT "pk_catalogue_product" PRIMARY KEY,
  "deleted_at" datetimeoffset(3),
  "sku" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "name" nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "price" decimal(12,2) NOT NULL,
  "premium" bit
);

CREATE UNIQUE INDEX "ux_catalogue_product_sku" ON "catalogue_product" ("sku") WHERE "deleted_at" IS NULL;
