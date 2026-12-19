-- data
SELECT [t0].[product_id] AS [c0], [t0].[product_name] AS [c1], [t0].[total_sold] AS [c2] FROM [product_sales] AS [t0] ORDER BY [t0].[product_id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [product_sales] AS [t0]
