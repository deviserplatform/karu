CREATE TABLE "logistics_territory" (
  "id" text COLLATE "C" PRIMARY KEY CHECK (length("id") BETWEEN 1 AND 20),
  "deleted_at" timestamptz,
  "name" text COLLATE "C" NOT NULL
);
