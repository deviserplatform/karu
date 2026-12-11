CREATE TABLE "logistics_carrier" (
  "id" uuid PRIMARY KEY,
  "deleted_at" timestamptz,
  "name" text COLLATE "C" NOT NULL
);
