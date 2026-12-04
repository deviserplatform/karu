CREATE SCHEMA IF NOT EXISTS "shop";

CREATE SEQUENCE IF NOT EXISTS "shop"."tag_seq";

CREATE TABLE "shop"."tags" (
  "tag_id" bigint PRIMARY KEY DEFAULT nextval('"shop"."tag_seq"'),
  "name" text COLLATE "C" NOT NULL
);
