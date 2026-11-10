-- data
SELECT "t0"."id" AS "c0", "t0"."name" AS "c1", "t0"."billing_city" AS "c2", "t0"."shipping_city" AS "c3" FROM "customers_customer" AS "t0" WHERE "t0"."deleted_at" IS NULL AND ("t0"."billing_country" = @p0 AND ("t0"."billing_country" IN (@p1, @p2) AND "t0"."shipping_city" IS NOT NULL) AND "t0"."billing_city" like @p3 ESCAPE '\' AND "t0"."shipping_city" like @p4 ESCAPE '\') ORDER BY "t0"."billing_city", "t0"."shipping_city" DESC, "t0"."id" LIMIT @p5
  -- params: @p0=DE, @p1=DE, @p2=AT, @p3=Ber%, @p4=%'; DROP TABLE x; --%, @p5=20

-- count
SELECT COUNT(*) AS "count" FROM "customers_customer" AS "t0" WHERE "t0"."deleted_at" IS NULL AND ("t0"."billing_country" = @p0 AND ("t0"."billing_country" IN (@p1, @p2) AND "t0"."shipping_city" IS NOT NULL) AND "t0"."billing_city" like @p3 ESCAPE '\' AND "t0"."shipping_city" like @p4 ESCAPE '\')
  -- params: @p0=DE, @p1=DE, @p2=AT, @p3=Ber%, @p4=%'; DROP TABLE x; --%
