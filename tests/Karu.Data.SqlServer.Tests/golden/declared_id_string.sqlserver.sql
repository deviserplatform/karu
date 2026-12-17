CREATE TABLE "logistics_territory" (
  "id" nvarchar(20) COLLATE Latin1_General_100_BIN2 CONSTRAINT "pk_logistics_territory" PRIMARY KEY CONSTRAINT "ck_logistics_territory_id" CHECK (DATALENGTH("id") > 0),
  "deleted_at" datetimeoffset(3),
  "name" nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL
);
