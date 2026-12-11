CREATE TABLE "logistics_parcel" (
  "id" INTEGER PRIMARY KEY,
  "deleted_at" TEXT,
  "name" TEXT NOT NULL,
  "shipper_id" TEXT NOT NULL REFERENCES "logistics_shipper" ("id"),
  "territory_id" TEXT REFERENCES "logistics_territory" ("id")
);

CREATE INDEX "ix_logistics_parcel_shipper_id" ON "logistics_parcel" ("shipper_id");

CREATE INDEX "ix_logistics_parcel_territory_id" ON "logistics_parcel" ("territory_id");
