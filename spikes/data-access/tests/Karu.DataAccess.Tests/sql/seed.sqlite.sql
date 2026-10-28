INSERT INTO customers (id, name, email, region, vip) VALUES
  (1, 'Acme GmbH',        'buy@acme.example',   'EU', 1),
  (2, 'Beta Ltd',         'ops@beta.example',   'US', 0),
  (3, 'Ålesund AS',       'post@alesund.example','EU', 0),
  (4, 'O''Brien & Sons',  'hi@obrien.example',  'US', 1);

INSERT INTO products (id, sku, name, price, active, launched_on) VALUES
  (1, 'TV-55',  'TV 55"',          899.99, 1, '2026-03-01'),
  (2, 'HP-01',  'Headphones',       79.90, 1, '2025-11-15'),
  (3, 'CB-USB', 'USB-C cable',       9.99, 1, NULL),
  (4, 'OLD-1',  'Discontinued radio',19.00, 0, '2019-01-01');

INSERT INTO orders (id, number, customer_id, status, total, ordered_at, delivery_date, priority, note) VALUES
  (1, 'SO-0001',   1, 'Submitted',  150.00, '2026-10-01 09:00:00.000', '2026-10-05', 1, NULL),
  (2, 'SO-0002',   2, 'Submitted',   80.50, '2026-10-02 10:30:00.000', '2026-10-06', 2, 'rush'),
  (3, 'SO-0003',   3, 'Approved',  1200.00, '2026-10-03 11:15:00.000', NULL,         1, NULL),
  (4, 'SO-0004',   1, 'Draft',       20.00, '2026-10-04 08:00:00.000', NULL,         3, NULL),
  (5, 'SO-0005',   4, 'Submitted',   99.99, '2026-10-05 16:45:00.250', '2026-10-09', 2, 'gift wrap'),
  (6, 'SO-TEST-6', 1, 'Submitted',  500.00, '2026-10-06 12:00:00.000', NULL,         1, 'test order'),
  (7, 'SO-0007',   2, 'Rejected',   300.00, '2026-10-07 13:00:00.000', NULL,         2, NULL),
  (8, 'SO-50%_8',  4, 'Approved',    45.10, '2026-10-08 14:00:00.000', NULL,         3, NULL);

INSERT INTO order_lines (id, order_id, product_id, quantity, unit_price) VALUES
  (1, 1, 2, 1, 79.90), (2, 1, 3, 7, 9.99),  -- 79.90 + 69.93 = 149.83 (order total is a stored figure)
  (3, 2, 2, 1, 79.90),
  (4, 3, 1, 1, 899.99), (5, 3, 2, 3, 79.90),
  (6, 5, 3, 10, 9.99),
  (7, 8, 3, 1, 9.99);
