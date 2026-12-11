CREATE TABLE "logistics_shipper" (
  "id" uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  "deleted_at" timestamptz,
  "name" text COLLATE "C" NOT NULL
);
