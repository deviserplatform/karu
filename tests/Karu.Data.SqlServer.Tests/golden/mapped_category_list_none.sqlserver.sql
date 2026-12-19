-- data
SELECT [t0].[category_id] AS [c0], [t0].[name] AS [c1] FROM [categories] AS [t0] ORDER BY [t0].[category_id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [categories] AS [t0]
