-- data
SELECT [id], [sku], [name], [brand], [category], [price], [warranty_months] AS [warrantyMonths] FROM [catalogue_product] ORDER BY [name] DESC, [id] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY
  -- params: @p0=20, @p1=20

-- count
SELECT COUNT(*) AS [count] FROM [catalogue_product]
  -- params: 
