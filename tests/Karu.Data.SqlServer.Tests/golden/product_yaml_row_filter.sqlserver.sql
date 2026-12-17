=== entity list, YAML filter status eq Active ===
-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [t0].[status] AS [c3] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND [t0].[status] = @p0 ORDER BY [t0].[sku], [t0].[id] OFFSET @p1 ROWS FETCH NEXT @p2 ROWS ONLY
  -- params: @p0=Active, @p1=0, @p2=20

-- count
SELECT COUNT(*) AS [count] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND [t0].[status] = @p0
  -- params: @p0=Active

=== named query with user filter ===
-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [t0].[status] AS [c3] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND translate([t0].[sku], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' AND [t0].[status] = @p1 ORDER BY [t0].[sku], [t0].[id] OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY
  -- params: @p0=act%, @p1=Active, @p2=0, @p3=20

-- count
SELECT COUNT(*) AS [count] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND translate([t0].[sku], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' AND [t0].[status] = @p1
  -- params: @p0=act%, @p1=Active

=== lookup ===
-- data
SELECT [t0].[id] AS [c0], [t0].[name] AS [c1] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' AND [t0].[status] = @p1 ORDER BY [t0].[name], [t0].[id] OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY
  -- params: @p0=%act%, @p1=Active, @p2=0, @p3=20

-- count
SELECT COUNT(*) AS [count] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND translate([t0].[name], 'ABCDEFGHIJKLMNOPQRSTUVWXYZ', 'abcdefghijklmnopqrstuvwxyz') LIKE @p0 ESCAPE '\' AND [t0].[status] = @p1
  -- params: @p0=%act%, @p1=Active

=== by id ===
-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [t0].[status] AS [c3] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND [t0].[id] = @p0 AND [t0].[status] = @p1 ORDER BY (SELECT 0) OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY
  -- params: @p0=7, @p1=Active, @p2=0, @p3=1

-- count
SELECT COUNT(*) AS [count] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL AND [t0].[id] = @p0 AND [t0].[status] = @p1
  -- params: @p0=7, @p1=Active

=== entity list, staff caller (no filter) ===
-- data
SELECT [t0].[id] AS [c0], [t0].[sku] AS [c1], [t0].[name] AS [c2], [t0].[status] AS [c3] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL ORDER BY [t0].[sku], [t0].[id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY
  -- params: @p0=0, @p1=20

-- count
SELECT COUNT(*) AS [count] FROM [yrf_product] AS [t0] WHERE [t0].[deleted_at] IS NULL
  -- params: 

=== entity list, ownership and YAML filter ===
-- data
SELECT [t0].[id] AS [c0], [t0].[title] AS [c1], [t0].[owner] AS [c2], [t0].[status] AS [c3] FROM [yrf_ticket] AS [t0] WHERE [t0].[deleted_at] IS NULL AND ([t0].[owner] = @p0 AND [t0].[status] = @p1) ORDER BY [t0].[title], [t0].[id] OFFSET @p2 ROWS FETCH NEXT @p3 ROWS ONLY
  -- params: @p0=ann, @p1=Active, @p2=0, @p3=20

-- count
SELECT COUNT(*) AS [count] FROM [yrf_ticket] AS [t0] WHERE [t0].[deleted_at] IS NULL AND ([t0].[owner] = @p0 AND [t0].[status] = @p1)
  -- params: @p0=ann, @p1=Active

