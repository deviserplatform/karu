IF SCHEMA_ID(N'shop') IS NULL EXEC(N'CREATE SCHEMA [shop]');

CREATE TABLE "shop"."products" (
  "product_id" bigint IDENTITY(1,1) PRIMARY KEY,
  "product_name" nvarchar(100) NOT NULL,
  "category_id" smallint REFERENCES "shop"."categories" ("category_id"),
  "unit_price" decimal(10,2) NOT NULL,
  "discontinued" bit NOT NULL,
  "is_deleted" bit NOT NULL DEFAULT 0
);
