-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [j_brand].[name] AS [c3], [j_category].[name] AS [c4], [t0].[price] AS [c5], [t0].[status] AS [c6] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL AND ([t0].[status] = @p0 AND translate([t0].[sku], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p1 ESCAPE '\' AND [t0].[brand_id] = @p2 AND [t0].[category_id] IS NULL AND [t0].[price] >= @p3 AND translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p4 ESCAPE '\') ORDER BY [t0].[name], [t0].[id] OFFSET @p5 ROWS FETCH NEXT @p6 ROWS ONLY
  -- params: @p0=Active, @p1=tv%, @p2=3, @p3=1299.00, @p4=%'; drop table x; --%, @p5=10, @p6=10

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL AND ([t0].[status] = @p0 AND translate([t0].[sku], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p1 ESCAPE '\' AND [t0].[brand_id] = @p2 AND [t0].[category_id] IS NULL AND [t0].[price] >= @p3 AND translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p4 ESCAPE '\')
  -- params: @p0=Active, @p1=tv%, @p2=3, @p3=1299.00, @p4=%'; drop table x; --%
