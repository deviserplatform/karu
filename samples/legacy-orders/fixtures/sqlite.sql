-- legacy-orders fixture for SQLite (add-storage-mapping design D15).
-- Same logical schema as postgresql.sql. Booleans are 0/1, datetimes and dates are text in Karu's storage form.

CREATE TABLE categories (
    category_id INTEGER PRIMARY KEY,
    name        VARCHAR(60) NOT NULL UNIQUE,
    description TEXT
);

CREATE TABLE "Customers" (
    "CustomerID"  INTEGER PRIMARY KEY,
    "CompanyName" VARCHAR(40) NOT NULL,
    "ContactName" VARCHAR(30),
    "City"        VARCHAR(30),
    "Country"     VARCHAR(15),
    "RowVersion"  INTEGER NOT NULL DEFAULT 1,
    "CustomerCode" CHAR(8)
);

CREATE TABLE employees (
    employee_id INTEGER PRIMARY KEY,
    first_name  VARCHAR(30) NOT NULL,
    last_name   VARCHAR(30) NOT NULL,
    hired_on    DATE
);

CREATE TABLE products (
    product_id   INTEGER PRIMARY KEY,
    product_name VARCHAR(40) NOT NULL,
    category_id  SMALLINT REFERENCES categories (category_id),
    unit_price   REAL NOT NULL DEFAULT 0,
    discontinued BOOLEAN NOT NULL DEFAULT 0,
    is_deleted   BOOLEAN NOT NULL DEFAULT 0
);

CREATE TABLE "Orders" (
    "OrderID"     INTEGER PRIMARY KEY,
    "CustomerID"  INTEGER NOT NULL REFERENCES "Customers" ("CustomerID"),
    "EmployeeID"  INTEGER REFERENCES employees (employee_id),
    "OrderDate"   TIMESTAMP NOT NULL,
    "ShipCity"    VARCHAR(30),
    "CancelledAt" TIMESTAMP
);

CREATE TABLE order_items (
    order_item_id INTEGER PRIMARY KEY,
    order_id      INTEGER NOT NULL REFERENCES "Orders" ("OrderID"),
    product_id    BIGINT NOT NULL REFERENCES products (product_id),
    quantity      SMALLINT NOT NULL
);

CREATE TABLE order_details (
    order_id   INTEGER NOT NULL REFERENCES "Orders" ("OrderID"),
    product_id BIGINT NOT NULL REFERENCES products (product_id),
    quantity   SMALLINT NOT NULL,
    removed_at TIMESTAMP,
    PRIMARY KEY (order_id, product_id)
);

CREATE TABLE shippers (
    shipper_id   TEXT NOT NULL PRIMARY KEY DEFAULT (lower(hex(randomblob(4))) || '-' || lower(hex(randomblob(2))) || '-4' || substr(lower(hex(randomblob(2))), 2) || '-' || substr('89ab', 1 + (abs(random()) % 4), 1) || substr(lower(hex(randomblob(2))), 2) || '-' || lower(hex(randomblob(6)))),
    company_name VARCHAR(40) NOT NULL,
    phone        VARCHAR(24)
);

CREATE TABLE territories (
    "TerritoryCode" VARCHAR(20) NOT NULL PRIMARY KEY,
    description     VARCHAR(60) NOT NULL,
    shipper_id      TEXT REFERENCES shippers (shipper_id)
);

CREATE VIEW product_sales AS
SELECT p.product_id AS product_id,
       p.product_name AS product_name,
       COALESCE(SUM(oi.quantity), 0) AS units_sold
FROM products p
LEFT JOIN (order_items oi JOIN "Orders" o ON o."OrderID" = oi.order_id AND o."CancelledAt" IS NULL)
       ON oi.product_id = p.product_id
GROUP BY p.product_id, p.product_name;

-- Identity keys are generated in insert order: ids start at 1 and the rows below refer to them.
INSERT INTO categories (name, description) VALUES
    ('Beverages', 'Soft drinks, coffees, teas'),
    ('Condiments', 'Sweet and savory sauces, relishes, spreads'),
    ('Produce', NULL);

INSERT INTO "Customers" ("CompanyName", "ContactName", "City", "Country", "CustomerCode") VALUES
    ('Alfreds Futterkiste', 'Maria Anders', 'Berlin', 'Germany', 'ALFKI'),
    ('Ana Trujillo Emparedados', 'Ana Trujillo', 'Mexico City', 'Mexico', 'ANATR'),
    ('Around the Horn', 'Thomas Hardy', 'London', 'UK', 'AROUT'),
    ('Berglunds snabbkop', 'Christina Berglund', 'Lulea', 'Sweden', 'BERGS');

INSERT INTO employees (first_name, last_name, hired_on) VALUES
    ('Nancy', 'Davolio', '2020-05-01'),
    ('Andrew', 'Fuller', '2018-08-14'),
    ('Janet', 'Leverling', '2021-04-01');

INSERT INTO products (product_name, category_id, unit_price, discontinued, is_deleted) VALUES
    ('Chai', 1, 18.00, 0, 0),
    ('Chang', 1, 19.50, 0, 0),
    ('Aniseed Syrup', 2, 10.00, 0, 0),
    ('Gumbo Mix', 2, 21.35, 1, 0),
    ('Dried Pears', 3, 30.00, 0, 0),
    ('Old Stock Tea', 1, 5.00, 1, 1);

INSERT INTO "Orders" ("CustomerID", "EmployeeID", "OrderDate", "ShipCity", "CancelledAt") VALUES
    (1, 1, '2024-03-01 09:30:00.000', 'Berlin', NULL),
    (2, 2, '2024-03-05 14:00:00.000', 'Mexico City', NULL),
    (3, 1, '2024-03-12 11:15:00.000', 'London', NULL),
    (1, NULL, '2024-03-15 16:45:00.000', 'Berlin', '2024-03-16 08:00:00.000');

INSERT INTO order_items (order_id, product_id, quantity) VALUES
    (1, 1, 2),
    (1, 2, 1),
    (2, 3, 5),
    (2, 1, 3),
    (3, 4, 1),
    (3, 5, 2),
    (4, 2, 4),
    (4, 6, 1);

INSERT INTO order_details (order_id, product_id, quantity) VALUES
    (1, 1, 2),
    (1, 2, 1),
    (2, 3, 5),
    (2, 1, 3),
    (3, 4, 1),
    (3, 5, 2),
    (4, 2, 4),
    (4, 6, 1);

INSERT INTO shippers (shipper_id, company_name, phone) VALUES
    ('0b9d2f4e-3c1a-4e7b-9a55-6c1f0d2a7b01', 'Speedy Express', '+49 30 1234567'),
    ('5e8c7a12-94d3-4b6f-8f20-a3b1c4d5e602', 'United Package', NULL),
    ('c4a1e9d0-7b2f-4c38-b6e4-12f8a9d0c303', 'Federal Shipping', '+1 503 555 0199');

INSERT INTO territories ("TerritoryCode", description, shipper_id) VALUES
    ('EU/WEST,2', 'Western Europe', '0b9d2f4e-3c1a-4e7b-9a55-6c1f0d2a7b01'),
    ('NA-EAST', 'North America East', '5e8c7a12-94d3-4b6f-8f20-a3b1c4d5e602'),
    ('A+B %', 'Test territory with a plus and a percent sign', 'c4a1e9d0-7b2f-4c38-b6e4-12f8a9d0c303');
