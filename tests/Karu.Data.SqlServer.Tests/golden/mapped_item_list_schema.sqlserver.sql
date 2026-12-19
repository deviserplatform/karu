-- data
SELECT [t0].[item_id] AS [c0], [t0].[label] AS [c1], [t0].[slot_id] AS [c2], [j_slot].[code] AS [c3] FROM [stock].[items] AS [t0] 
LEFT JOIN [stock].[slots] AS [j_slot] ON [t0].[slot_id] = [j_slot].[slot_id] WHERE ([t0].[removed] IS NULL OR [t0].[removed] <> 1) ORDER BY [j_slot].[code], [t0].[item_id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [stock].[items] AS [t0] 
LEFT JOIN [stock].[slots] AS [j_slot] ON [t0].[slot_id] = [j_slot].[slot_id] WHERE ([t0].[removed] IS NULL OR [t0].[removed] <> 1)
