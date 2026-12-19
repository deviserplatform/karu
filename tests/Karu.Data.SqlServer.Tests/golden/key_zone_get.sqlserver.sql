-- data
SELECT [t0].[ZoneCode] AS [c0], [t0].[capacity] AS [c1] FROM [zones] AS [t0] WHERE [t0].[ZoneCode] = @p0 ORDER BY (SELECT 0) OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [zones] AS [t0] WHERE [t0].[ZoneCode] = @p0
