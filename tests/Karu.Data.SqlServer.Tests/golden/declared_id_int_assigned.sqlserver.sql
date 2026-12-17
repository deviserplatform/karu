CREATE TABLE "logistics_code" (
  "id" bigint CONSTRAINT "pk_logistics_code" PRIMARY KEY CONSTRAINT "ck_logistics_code_id" CHECK ("id" > 0),
  "deleted_at" datetimeoffset(3),
  "name" nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL
);
