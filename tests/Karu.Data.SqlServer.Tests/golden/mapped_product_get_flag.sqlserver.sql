-- data
SELECT [t0].[product_id] AS [c0], [t0].[product_name] AS [c1], [t0].[category_id] AS [c2], [j_category].[name] AS [c3], [t0].[unit_price] AS [c4] FROM [products] AS [t0] 
LEFT JOIN [categories] AS [j_category] ON [t0].[category_id] = [j_category].[category_id] WHERE ([t0].[is_deleted] IS NULL OR [t0].[is_deleted] <> 1) AND [t0].[product_id] = @p0 ORDER BY (SELECT 0) OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [products] AS [t0] 
LEFT JOIN [categories] AS [j_category] ON [t0].[category_id] = [j_category].[category_id] WHERE ([t0].[is_deleted] IS NULL OR [t0].[is_deleted] <> 1) AND [t0].[product_id] = @p0
