CREATE TABLE "catalogue_brand" (
  "id" bigint IDENTITY(1,1) CONSTRAINT "pk_catalogue_brand" PRIMARY KEY,
  "deleted_at" datetimeoffset(3),
  "name" nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL
);

CREATE UNIQUE INDEX "ux_catalogue_brand_name" ON "catalogue_brand" ("name") WHERE "deleted_at" IS NULL;
