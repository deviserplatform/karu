-- Extra legacy objects for the SQL Server schema reader, check and write tests (add-sqlserver-existing-databases design D3).
-- No schema prefix: the login's default schema decides where they land. GO lines separate the batches.

CREATE TABLE stock (
    stock_id    int IDENTITY(1,1) PRIMARY KEY,
    code        nchar(4),
    qty         tinyint NOT NULL,
    price       money,
    small_price smallmoney,
    note        nvarchar(max),
    ratio       float,
    stamp       datetime,
    minute      smalldatetime,
    at          datetimeoffset(3),
    Version     rowversion,
    Total       AS (qty * price)
);

CREATE TABLE stock_audit (
    audit_id int IDENTITY(1,1) PRIMARY KEY,
    stock_id int NOT NULL,
    action   varchar(10) NOT NULL
);
GO
-- No SET NOCOUNT ON: every statement on stock reports three extra row counts.
CREATE TRIGGER stock_touch ON stock AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    INSERT INTO stock_audit (stock_id, action) VALUES (0, 'a');
    INSERT INTO stock_audit (stock_id, action) VALUES (0, 'b');
    INSERT INTO stock_audit (stock_id, action) VALUES (0, 'c');
END
GO

CREATE TABLE cities (
    code varchar(10) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL PRIMARY KEY,
    name varchar(40) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL UNIQUE
);

CREATE SEQUENCE stock_seq START WITH 100;

CREATE TABLE seq_items (
    item_id int NOT NULL PRIMARY KEY,
    label   varchar(20) NOT NULL
);
