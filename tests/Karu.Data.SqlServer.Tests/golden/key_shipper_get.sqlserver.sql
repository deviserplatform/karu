-- data
SELECT [t0].[shipper_id] AS [c0], [t0].[name] AS [c1] FROM [shippers] AS [t0] WHERE [t0].[shipper_id] = @p0 ORDER BY (SELECT 0) OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [shippers] AS [t0] WHERE [t0].[shipper_id] = @p0
