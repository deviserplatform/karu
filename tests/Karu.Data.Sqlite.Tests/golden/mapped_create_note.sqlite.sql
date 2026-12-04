CREATE TABLE "sales_note" (
  "id" INTEGER PRIMARY KEY,
  "deleted_at" TEXT,
  "order_id" INTEGER NOT NULL REFERENCES "Orders" ("OrderID"),
  "text" TEXT
);

CREATE INDEX "ix_sales_note_order_id" ON "sales_note" ("order_id");
