-- data
SELECT [t0].[shipper_id] AS [c0], [t0].[name] AS [c1] FROM [shippers] AS [t0] ORDER BY [t0].[shipper_id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [shippers] AS [t0]
