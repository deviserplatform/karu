-- data
SELECT [t0].[id] AS [c0], [t0].[name] AS [c1], [t0].[billing_city] AS [c2], [t0].[shipping_city] AS [c3] FROM [customers_customer] AS [t0] WHERE [t0].[deleted_at] IS NULL AND ([t0].[billing_country] = @p0 AND ([t0].[billing_country] IN (@p1, @p2) AND [t0].[shipping_city] IS NOT NULL) AND translate([t0].[billing_city], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p3 ESCAPE '\' AND translate([t0].[shipping_city], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p4 ESCAPE '\') ORDER BY [t0].[billing_city], [t0].[shipping_city] DESC, [t0].[id] OFFSET @p5 ROWS FETCH NEXT @p6 ROWS ONLY
  -- params: @p0=DE, @p1=DE, @p2=AT, @p3=ber%, @p4=%'; drop table x; --%, @p5=0, @p6=20

-- count
SELECT COUNT(*) AS [count] FROM [customers_customer] AS [t0] WHERE [t0].[deleted_at] IS NULL AND ([t0].[billing_country] = @p0 AND ([t0].[billing_country] IN (@p1, @p2) AND [t0].[shipping_city] IS NOT NULL) AND translate([t0].[billing_city], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p3 ESCAPE '\' AND translate([t0].[shipping_city], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p4 ESCAPE '\')
  -- params: @p0=DE, @p1=DE, @p2=AT, @p3=ber%, @p4=%'; drop table x; --%
