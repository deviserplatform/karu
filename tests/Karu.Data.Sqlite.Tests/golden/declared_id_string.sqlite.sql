CREATE TABLE "logistics_territory" (
  "id" TEXT NOT NULL PRIMARY KEY CHECK (length("id") BETWEEN 1 AND 20),
  "deleted_at" TEXT,
  "name" TEXT NOT NULL
);
