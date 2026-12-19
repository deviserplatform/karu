CREATE TABLE "Orders" (
  "OrderID" bigint IDENTITY(1,1) PRIMARY KEY,
  "OrderDate" datetime2(3) NOT NULL,
  "ShipCity" nvarchar(30),
  "CancelledAt" datetime2(3) NULL
);
