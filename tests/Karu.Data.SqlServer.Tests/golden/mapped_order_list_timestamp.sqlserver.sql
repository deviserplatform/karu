-- data
SELECT [t0].[OrderID] AS [c0], [t0].[CustomerID] AS [c1], [j_customer].[CompanyName] AS [c2], [t0].[OrderDate] AS [c3], [t0].[ShipCity] AS [c4] FROM [Orders] AS [t0] 
LEFT JOIN [Customers] AS [j_customer] ON [t0].[CustomerID] = [j_customer].[CustomerID] WHERE [t0].[CancelledAt] IS NULL ORDER BY [j_customer].[CompanyName] DESC, [t0].[OrderID] OFFSET @p0 ROWS FETCH NEXT @p1 ROWS ONLY

-- count
SELECT COUNT(*) AS [count] FROM [Orders] AS [t0] 
LEFT JOIN [Customers] AS [j_customer] ON [t0].[CustomerID] = [j_customer].[CustomerID] WHERE [t0].[CancelledAt] IS NULL
