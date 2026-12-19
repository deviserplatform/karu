-- data
SELECT [t0].[TerritoryCode] AS [c0], [t0].[name] AS [c1], [t0].[shipper_id] AS [c2], [j_shipper].[name] AS [c3] FROM [territories] AS [t0] 
LEFT JOIN [shippers] AS [j_shipper] ON [t0].[shipper_id] = [j_shipper].[shipper_id] WHERE [t0].[shipper_id] = @p0 ORDER BY [t0].[name], [t0].[TerritoryCode] OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [territories] AS [t0] 
LEFT JOIN [shippers] AS [j_shipper] ON [t0].[shipper_id] = [j_shipper].[shipper_id] WHERE [t0].[shipper_id] = @p0
