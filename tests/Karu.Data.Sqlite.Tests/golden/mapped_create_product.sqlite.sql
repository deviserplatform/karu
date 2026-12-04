CREATE TABLE "products" (
  "product_id" INTEGER PRIMARY KEY,
  "product_name" TEXT NOT NULL,
  "category_id" INTEGER REFERENCES "categories" ("category_id"),
  "unit_price" REAL NOT NULL,
  "discontinued" INTEGER NOT NULL,
  "is_deleted" INTEGER NOT NULL DEFAULT 0
);
