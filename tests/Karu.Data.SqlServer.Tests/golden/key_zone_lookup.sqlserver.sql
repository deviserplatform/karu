-- data
SELECT [t0].[ZoneCode] AS [c0] FROM [zones] AS [t0] WHERE [t0].[ZoneCode] = @p0 ORDER BY [t0].[ZoneCode] OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [zones] AS [t0] WHERE [t0].[ZoneCode] = @p0
