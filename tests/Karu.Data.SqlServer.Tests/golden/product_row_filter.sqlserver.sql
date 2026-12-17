=== entity list, status ne Draft ===
-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [t0].[brand_id] AS [c3], [j_brand].[name] AS [c4], [t0].[category_id] AS [c5], [j_category].[name] AS [c6], [t0].[price] AS [c7], [t0].[status] AS [c8] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL AND [t0].[status] <> @p0 ORDER BY [t0].[name], [t0].[id] OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY
  -- params: @p0=Draft, @p1=0, @p2=20

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL AND [t0].[status] <> @p0
  -- params: @p0=Draft

=== named query with view and user filter ===
-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [j_brand].[name] AS [c3], [j_category].[name] AS [c4], [t0].[price] AS [c5], [t0].[status] AS [c6] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL AND ([t0].[status] = @p0 AND [t0].[status] IN (@p1, @p2) AND translate([t0].[sku], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p3 ESCAPE '\') AND [t0].[status] <> @p4 ORDER BY [t0].[name], [t0].[id] OFFSET @p5 ROWS FETCH NEXT @p6 ROWS ONLY
  -- params: @p0=Active, @p1=Draft, @p2=Active, @p3=tv%, @p4=Draft, @p5=0, @p6=20

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL AND ([t0].[status] = @p0 AND [t0].[status] IN (@p1, @p2) AND translate([t0].[sku], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p3 ESCAPE '\') AND [t0].[status] <> @p4
  -- params: @p0=Active, @p1=Draft, @p2=Active, @p3=tv%, @p4=Draft

=== lookup ===
-- data
SELECT [t0].[id] AS [c0], [t0].[name] AS [c1] FROM [catalogue_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' AND [t0].[status] <> @p1 ORDER BY [t0].[name], [t0].[id] OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY
  -- params: @p0=%tv%, @p1=Draft, @p2=0, @p3=20

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' AND [t0].[status] <> @p1
  -- params: @p0=%tv%, @p1=Draft

=== by id ===
-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [t0].[brand_id] AS [c3], [j_brand].[name] AS [c4], [t0].[category_id] AS [c5], [j_category].[name] AS [c6], [t0].[price] AS [c7], [t0].[status] AS [c8] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL AND [t0].[id] = @p0 AND [t0].[status] <> @p1 ORDER BY (SELECT 0) OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY
  -- params: @p0=7, @p1=Draft, @p2=0, @p3=1

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL AND [t0].[id] = @p0 AND [t0].[status] <> @p1
  -- params: @p0=7, @p1=Draft

=== lookup, reference path in the filter ===
-- data
SELECT [t0].[id] AS [c0], [t0].[name] AS [c1] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id] WHERE [t0].[deleted_at] IS NULL AND ([t0].[status] <> @p0 AND translate([j_brand].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p1 ESCAPE '\') ORDER BY [t0].[name], [t0].[id] OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY
  -- params: @p0=Draft, @p1=lu%, @p2=0, @p3=5

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id] WHERE [t0].[deleted_at] IS NULL AND ([t0].[status] <> @p0 AND translate([j_brand].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p1 ESCAPE '\')
  -- params: @p0=Draft, @p1=lu%

