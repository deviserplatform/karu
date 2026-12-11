CREATE TABLE "logistics_code" (
  "id" bigint PRIMARY KEY CHECK ("id" > 0),
  "deleted_at" timestamptz,
  "name" text COLLATE "C" NOT NULL
);
