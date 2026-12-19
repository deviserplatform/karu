-- data
SELECT [t0].[order_id] AS [c0], [j_order].[customer] AS [c1], [t0].[product_id] AS [c2], [t0].[quantity] AS [c3] FROM [order_lines] AS [t0] 
LEFT JOIN [orders] AS [j_order] ON [t0].[order_id] = [j_order].[order_id] WHERE ([t0].[order_id] = @p0 AND [t0].[product_id] = @p1) ORDER BY (SELECT 0) OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [order_lines] AS [t0] 
LEFT JOIN [orders] AS [j_order] ON [t0].[order_id] = [j_order].[order_id] WHERE ([t0].[order_id] = @p0 AND [t0].[product_id] = @p1)
