-- data
SELECT [t0].[id] AS [c0], [t0].[reference] AS [c1], [j_customer].[billing_city] AS [c2] FROM [customers_order] AS [t0] 
LEFT JOIN [customers_customer] AS [j_customer] ON [t0].[customer_id] = [j_customer].[id] WHERE [t0].[deleted_at] IS NULL ORDER BY [j_customer].[billing_city] DESC, [t0].[id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY
  -- params: @p0=0, @p1=20

-- count
SELECT COUNT(*) AS [count] FROM [customers_order] AS [t0] 
LEFT JOIN [customers_customer] AS [j_customer] ON [t0].[customer_id] = [j_customer].[id] WHERE [t0].[deleted_at] IS NULL
  -- params: 
