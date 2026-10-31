-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [t0].[brand_id] AS [c3], [j_brand].[name] AS [c4], [t0].[category_id] AS [c5], [j_category].[name] AS [c6], [t0].[price] AS [c7], [t0].[status] AS [c8] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL ORDER BY [j_brand].[name] DESC, [t0].[id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY
  -- params: @p0=0, @p1=20

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id]
LEFT JOIN [catalogue_category] AS [j_category] ON [t0].[category_id] = [j_category].[id] WHERE [t0].[deleted_at] IS NULL
  -- params: 
