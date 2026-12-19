-- data
SELECT [t0].[order_id] AS [c0], [j_order].[customer] AS [c1], [t0].[product_id] AS [c2], [t0].[quantity] AS [c3] FROM [order_lines] AS [t0] 
LEFT JOIN [orders] AS [j_order] ON [t0].[order_id] = [j_order].[order_id] ORDER BY [j_order].[customer], [t0].[order_id], [t0].[product_id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [order_lines] AS [t0] 
LEFT JOIN [orders] AS [j_order] ON [t0].[order_id] = [j_order].[order_id]
