IF SCHEMA_ID(N'shop') IS NULL EXEC(N'CREATE SCHEMA [shop]');

CREATE TABLE "shop"."categories" (
  "category_id" smallint IDENTITY(1,1) PRIMARY KEY,
  "name" nvarchar(50) NOT NULL
);
