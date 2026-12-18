-- Catalogue.Product: add ean; rename warrantyMonths to warrantyPeriod; change price (decimal 12,2 to 15,2); change status (enum to string); unique name
EXEC sp_rename N'[catalogue_product].[warranty_months]', N'warranty_period', N'COLUMN';
GO

ALTER TABLE "catalogue_product" ALTER COLUMN "price" decimal(15,2) NOT NULL;
GO

ALTER TABLE "catalogue_product" ALTER COLUMN "status" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL;
GO

ALTER TABLE "catalogue_product" ALTER COLUMN "name" nvarchar(850) COLLATE Latin1_General_100_BIN2 NOT NULL;
GO

ALTER TABLE "catalogue_product" ADD "ean" nvarchar(13) COLLATE Latin1_General_100_BIN2 NULL;
GO

CREATE UNIQUE INDEX "ux_catalogue_product_name" ON "catalogue_product" ("name") WHERE "deleted_at" IS NULL;
GO
