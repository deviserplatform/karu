CREATE TABLE "catalogue_category" (
  "id" bigint IDENTITY(1,1) CONSTRAINT "pk_catalogue_category" PRIMARY KEY,
  "deleted_at" datetimeoffset(3),
  "name" nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "parent_id" bigint CONSTRAINT "fk_catalogue_category_parent_id" REFERENCES "catalogue_category" ("id")
);

CREATE UNIQUE INDEX "ux_catalogue_category_name" ON "catalogue_category" ("name") WHERE "deleted_at" IS NULL;

CREATE INDEX "ix_catalogue_category_parent_id" ON "catalogue_category" ("parent_id");
