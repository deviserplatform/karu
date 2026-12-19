-- data
SELECT [t0].[tag_id] AS [c0] FROM [tags] AS [t0] WHERE [t0].[tag_id] = @p0 ORDER BY [t0].[tag_id] OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [tags] AS [t0] WHERE [t0].[tag_id] = @p0
