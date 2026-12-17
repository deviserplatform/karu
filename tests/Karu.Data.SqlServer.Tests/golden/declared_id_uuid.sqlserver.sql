CREATE TABLE "logistics_shipper" (
  "id" uniqueidentifier CONSTRAINT "pk_logistics_shipper" PRIMARY KEY CONSTRAINT "df_logistics_shipper_id" DEFAULT NEWID(),
  "deleted_at" datetimeoffset(3),
  "name" nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL
);
