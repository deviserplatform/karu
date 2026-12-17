CREATE TABLE "logistics_carrier" (
  "id" uniqueidentifier CONSTRAINT "pk_logistics_carrier" PRIMARY KEY,
  "deleted_at" datetimeoffset(3),
  "name" nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL
);
