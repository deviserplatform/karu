CREATE TABLE "sales_order_line" (
  "deleted_at" datetimeoffset(3),
  "order_id" bigint NOT NULL CONSTRAINT "fk_sales_order_line_order_id" REFERENCES "catalogue_brand" ("id"),
  "product" int NOT NULL,
  "quantity" int NOT NULL,
  CONSTRAINT "pk_sales_order_line" PRIMARY KEY ("order_id", "product")
);

CREATE INDEX "ix_sales_order_line_order_id" ON "sales_order_line" ("order_id");
