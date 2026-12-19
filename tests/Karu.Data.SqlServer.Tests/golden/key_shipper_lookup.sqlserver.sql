-- data
SELECT [t0].[shipper_id] AS [c0], [t0].[name] AS [c1] FROM [shippers] AS [t0] WHERE (translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' OR [t0].[shipper_id] = @p1) ORDER BY [t0].[name], [t0].[shipper_id] OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [shippers] AS [t0] WHERE (translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' OR [t0].[shipper_id] = @p1)
