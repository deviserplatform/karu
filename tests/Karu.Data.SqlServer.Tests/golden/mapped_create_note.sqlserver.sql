CREATE TABLE "sales_note" (
  "id" bigint IDENTITY(1,1) CONSTRAINT "pk_sales_note" PRIMARY KEY,
  "deleted_at" datetimeoffset(3),
  "order_id" bigint NOT NULL CONSTRAINT "fk_sales_note_order_id" REFERENCES "shop"."Orders" ("OrderID"),
  "text" nvarchar(100) COLLATE Latin1_General_100_BIN2
);

CREATE INDEX "ix_sales_note_order_id" ON "sales_note" ("order_id");
