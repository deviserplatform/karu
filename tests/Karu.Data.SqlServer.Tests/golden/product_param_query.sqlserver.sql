-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [j_brand].[name] AS [c3], [t0].[price] AS [c4] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id] WHERE [t0].[deleted_at] IS NULL AND [t0].[price] <= @p0 ORDER BY [t0].[name], [t0].[id] OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY
  -- params: @p0=250.50, @p1=10, @p2=10

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product] AS [t0] 
LEFT JOIN [catalogue_brand] AS [j_brand] ON [t0].[brand_id] = [j_brand].[id] WHERE [t0].[deleted_at] IS NULL AND [t0].[price] <= @p0
  -- params: @p0=250.50
