CREATE TABLE "logistics_code" (
  "id" INTEGER PRIMARY KEY CHECK ("id" > 0),
  "deleted_at" TEXT,
  "name" TEXT NOT NULL
);
