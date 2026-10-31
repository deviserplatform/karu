-- Hand-written SQLite schema for the pilot slice (migration generation is out of scope).
CREATE TABLE products (
  id          INTEGER PRIMARY KEY,
  sku         TEXT    NOT NULL UNIQUE,
  name        TEXT    NOT NULL,
  price       NUMERIC NOT NULL,           -- decimal: NUMERIC affinity, stored as INTEGER/REAL
  active      INTEGER NOT NULL CHECK (active IN (0, 1)),
  launched_on TEXT    NULL                -- date: 'yyyy-MM-dd'
);
CREATE TABLE customers (
  id     INTEGER PRIMARY KEY,
  name   TEXT    NOT NULL,
  email  TEXT    NOT NULL,
  region TEXT    NOT NULL,
  vip    INTEGER NOT NULL CHECK (vip IN (0, 1))
);
CREATE TABLE orders (
  id            INTEGER PRIMARY KEY,
  number        TEXT    NOT NULL UNIQUE,
  customer_id   INTEGER NOT NULL REFERENCES customers(id),
  status        TEXT    NOT NULL CHECK (status IN ('Draft','Submitted','Approved','Rejected')),
  total         NUMERIC NOT NULL,
  ordered_at    TEXT    NOT NULL,         -- datetime: 'yyyy-MM-dd HH:mm:ss.fff' UTC
  delivery_date TEXT    NULL,
  priority      INTEGER NOT NULL,
  note          TEXT    NULL
);
CREATE TABLE order_lines (
  id         INTEGER PRIMARY KEY,
  order_id   INTEGER NOT NULL REFERENCES orders(id),
  product_id INTEGER NOT NULL REFERENCES products(id),
  quantity   INTEGER NOT NULL CHECK (quantity >= 1),
  unit_price NUMERIC NOT NULL
);
CREATE INDEX ix_orders_customer ON orders(customer_id);
CREATE INDEX ix_lines_order ON order_lines(order_id);
