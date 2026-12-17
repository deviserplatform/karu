CREATE TABLE "catalogue_product" (
  "id" bigint IDENTITY(1,1) CONSTRAINT "pk_catalogue_product" PRIMARY KEY,
  "deleted_at" datetimeoffset(3),
  "sku" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "name" nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "brand_id" bigint NOT NULL CONSTRAINT "fk_catalogue_product_brand_id" REFERENCES "catalogue_brand" ("id"),
  "price" decimal(12,2) NOT NULL
);

CREATE UNIQUE INDEX "ux_catalogue_product_sku" ON "catalogue_product" ("sku") WHERE "deleted_at" IS NULL;

CREATE INDEX "ix_catalogue_product_brand_id" ON "catalogue_product" ("brand_id");
