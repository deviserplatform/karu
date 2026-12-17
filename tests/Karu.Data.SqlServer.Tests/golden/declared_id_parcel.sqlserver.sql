CREATE TABLE "logistics_parcel" (
  "id" bigint IDENTITY(1,1) CONSTRAINT "pk_logistics_parcel" PRIMARY KEY,
  "deleted_at" datetimeoffset(3),
  "name" nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "shipper_id" uniqueidentifier NOT NULL CONSTRAINT "fk_logistics_parcel_shipper_id" REFERENCES "logistics_shipper" ("id"),
  "territory_id" nvarchar(20) COLLATE Latin1_General_100_BIN2 CONSTRAINT "fk_logistics_parcel_territory_id" REFERENCES "logistics_territory" ("id")
);

CREATE INDEX "ix_logistics_parcel_shipper_id" ON "logistics_parcel" ("shipper_id");

CREATE INDEX "ix_logistics_parcel_territory_id" ON "logistics_parcel" ("territory_id");
