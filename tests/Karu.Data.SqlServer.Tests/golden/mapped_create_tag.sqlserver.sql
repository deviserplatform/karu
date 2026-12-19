IF SCHEMA_ID(N'shop') IS NULL EXEC(N'CREATE SCHEMA [shop]');

IF OBJECT_ID(N'[shop].[tag_seq]', N'SO') IS NULL CREATE SEQUENCE [shop].[tag_seq] AS bigint START WITH 1;

CREATE TABLE "shop"."tags" (
  "tag_id" bigint PRIMARY KEY DEFAULT (NEXT VALUE FOR [shop].[tag_seq]),
  "name" nvarchar(50) NOT NULL
);
