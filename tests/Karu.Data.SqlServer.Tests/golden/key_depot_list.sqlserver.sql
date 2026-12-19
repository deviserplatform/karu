-- data
SELECT [t0].[depot_id] AS [c0], [t0].[name] AS [c1], [t0].[territory_code] AS [c2], [j_territory].[name] AS [c3], [t0].[shipper_id] AS [c4], [j_shipper].[name] AS [c5], [t0].[shipper_name] AS [c6] FROM [depots] AS [t0] 
LEFT JOIN [territories] AS [j_territory] ON [t0].[territory_code] = [j_territory].[TerritoryCode]
LEFT JOIN [shippers] AS [j_shipper] ON [t0].[shipper_id] = [j_shipper].[shipper_id] ORDER BY [j_territory].[name], [t0].[depot_id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [depots] AS [t0] 
LEFT JOIN [territories] AS [j_territory] ON [t0].[territory_code] = [j_territory].[TerritoryCode]
LEFT JOIN [shippers] AS [j_shipper] ON [t0].[shipper_id] = [j_shipper].[shipper_id]
